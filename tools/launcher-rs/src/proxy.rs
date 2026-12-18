use std::net::*;
use std::sync::Arc;
use std::thread;

use anyhow::{bail, Result};
use http_body_util::BodyExt;
use hyper::body::{Bytes, Incoming};
use hyper::header::*;
use hyper::server::conn::http1;
use hyper::service::service_fn;
use hyper::{upgrade, Method, Request, Response, StatusCode};
use hyper_util::rt::TokioIo;
use reqwest::{redirect, Body, Client};
use tokio::io::{copy_bidirectional, AsyncReadExt, AsyncWriteExt};
use tokio::net::TcpStream;
use tokio::runtime;
use tokio_rustls::{TlsAcceptor, TlsConnector};

use crate::{certificate, session, SITE};

const TELEMETRY: [&str; 4] = ["client-telemetry.", "ecsv2.", "ephemeralcounters.", "tracing."];
const IMAGES: [&str; 7] = ["/thumbs/", "/group-images/", "/game-media/", "/uploaded-assets/", "/images/", "/cdn/", "/landing-assets/"];

pub fn start(pem: &str) -> Result<u16>
{
	let listener = TcpListener::bind((Ipv4Addr::LOCALHOST, 0))?;
	listener.set_nonblocking(true)?;
	let port = listener.local_addr()?.port();
	let tls = TlsAcceptor::from(Arc::new(certificate::server(pem)?));
	let http = Client::builder().redirect(redirect::Policy::none()).build()?;

	let runtime = runtime::Builder::new_current_thread().enable_all().build()?;
	thread::spawn(move || runtime.block_on(listen(listener, tls, http)));
	Ok(port)
}

async fn listen(listener: TcpListener, tls: TlsAcceptor, http: Client) -> Result<()>
{
	let listener = tokio::net::TcpListener::from_std(listener)?;
	loop {
		let Ok((client, _)) = listener.accept().await else { continue };
		let (tls, http) = (tls.clone(), http.clone());
		let serve = service_fn(move |request| connect(tls.clone(), http.clone(), request));
		tokio::spawn(http1::Builder::new().serve_connection(TokioIo::new(client), serve).with_upgrades());
	}
}

async fn connect(tls: TlsAcceptor, http: Client, request: Request<Incoming>) -> Result<Response<http_body_util::Empty<Bytes>>>
{
	let mut answer = Response::new(http_body_util::Empty::new());
	if request.method() == Method::CONNECT {
		tokio::spawn(tunnel(tls, http, request));
	} else {
		*answer.status_mut() = StatusCode::METHOD_NOT_ALLOWED;
	}
	Ok(answer)
}

fn ours(host: &str) -> bool
{
	host != "contentdelivery.roblox.com"
		&& (host == "roblox.com" || host.ends_with(".roblox.com") || host == "tr.rbxcdn.com" || host.ends_with(".tr.rbxcdn.com"))
}

async fn tunnel(tls: TlsAcceptor, http: Client, request: Request<Incoming>) -> Result<()>
{
	let target = request.uri().to_string();
	let host = target.split(':').next().unwrap_or_default().to_ascii_lowercase();
	let mut client = TokioIo::new(upgrade::on(request).await?);
	if !ours(&host) {
		copy_bidirectional(&mut client, &mut TcpStream::connect(target).await?).await?;
		return Ok(());
	}
	let client = TokioIo::new(tls.accept(client).await?);
	let serve = service_fn(move |request| forward(http.clone(), host.clone(), request));
	http1::Builder::new().serve_connection(client, serve).with_upgrades().await?;
	Ok(())
}

async fn forward(http: Client, host: String, mut request: Request<Incoming>) -> Result<Response<Body>>
{
	if TELEMETRY.iter().any(|name| host.starts_with(name)) {
		return Ok(Response::new("{}".into()));
	}
	let path = request.uri().path_and_query().map_or("/", |path| path.as_str()).to_string();
	let target = target_host(&host, &path);
	if request.headers().get(UPGRADE).is_some() {
		return websocket(&target, &path, request).await;
	}

	let headers = request.headers_mut();
	clean(headers);
	headers.remove(ACCEPT_ENCODING);
	for name in [ORIGIN, REFERER] {
		if let Some(value) = headers.get(&name).and_then(|value| value.to_str().ok()).map(site_url) {
			headers.insert(name, HeaderValue::try_from(value)?);
		}
	}
	session::attach(headers)?;
	headers.insert("x-ryzon-app", HeaderValue::from_static("pc"));

	let (head, body) = request.into_parts();
	let body = body.collect().await?.to_bytes();
	let url = format!("https://{target}{path}");
	let answer = http.request(head.method, url).headers(head.headers).body(body).send().await?;
	let (mut parts, body) = Response::from(answer).into_parts();
	clean(&mut parts.headers);
	session::keep(&mut parts.headers)?;
	for name in [LOCATION, ACCESS_CONTROL_ALLOW_ORIGIN, CONTENT_LOCATION] {
		if let Some(value) = parts.headers.get(&name).and_then(|value| value.to_str().ok()).map(rewrite) {
			parts.headers.insert(name, HeaderValue::try_from(value)?);
		}
	}
	if !textual(&parts.headers) {
		return Ok(Response::from_parts(parts, body));
	}
	let bytes = body.collect().await?.to_bytes();
	let body = match std::str::from_utf8(&bytes) {
		Ok(text) if text.contains(SITE) => {
			parts.headers.remove(CONTENT_LENGTH);
			Body::from(rewrite(text))
		}
		_ => Body::from(bytes),
	};
	Ok(Response::from_parts(parts, body))
}

async fn websocket(target: &str, path: &str, mut request: Request<Incoming>) -> Result<Response<Body>>
{
	let client_side = upgrade::on(&mut request);
	let mut head = format!("{} {path} HTTP/1.1\r\nHost: {target}\r\n", request.method());
	let headers = request.headers_mut();
	headers.remove(HOST);
	headers.insert("x-ryzon-app", HeaderValue::from_static("pc"));
	for name in [ORIGIN, REFERER] {
		if let Some(value) = headers.get(&name).and_then(|value| value.to_str().ok()).map(site_url) {
			headers.insert(name, HeaderValue::try_from(value)?);
		}
	}
	session::attach(headers)?;
	for (name, value) in headers.iter() {
		head.push_str(&format!("{}: {}\r\n", name, value.to_str().unwrap_or_default()));
	}
	head.push_str("\r\n");

	let mut roots = rustls::RootCertStore::empty();
	roots.extend(webpki_roots::TLS_SERVER_ROOTS.iter().cloned());
	let config = rustls::ClientConfig::builder_with_provider(Arc::new(rustls::crypto::ring::default_provider()))
		.with_safe_default_protocol_versions()?
		.with_root_certificates(roots)
		.with_no_client_auth();
	let name = rustls::pki_types::ServerName::try_from(target.to_string())?;
	let mut server = TlsConnector::from(Arc::new(config)).connect(name, TcpStream::connect((target, 443)).await?).await?;
	server.write_all(head.as_bytes()).await?;

	let mut read = Vec::new();
	let mut chunk = [0u8; 4096];
	let end = loop {
		let got = server.read(&mut chunk).await?;
		if got == 0 {
			bail!("the site closed the upgrade");
		}
		read.extend_from_slice(&chunk[..got]);
		if let Some(at) = read.windows(4).position(|window| window == b"\r\n\r\n") {
			break at + 4;
		}
		if read.len() > 65536 {
			bail!("the site's upgrade answer is too long");
		}
	};
	let text = String::from_utf8_lossy(&read[..end]).into_owned();
	let mut lines = text.split("\r\n");
	let status = lines.next().and_then(|line| line.split(' ').nth(1)).and_then(|code| code.parse::<u16>().ok()).unwrap_or(502);
	let mut answer = Response::new(Body::from(Vec::<u8>::new()));
	*answer.status_mut() = StatusCode::from_u16(status)?;
	for line in lines.filter(|line| !line.is_empty()) {
		if let Some((name, value)) = line.split_once(':') {
			if let (Ok(name), Ok(value)) = (HeaderName::try_from(name.trim()), HeaderValue::try_from(value.trim())) {
				if name != SET_COOKIE {
					answer.headers_mut().append(name, value);
				}
			}
		}
	}
	let early = read[end..].to_vec();
	if status == 101 {
		tokio::spawn(async move {
			let Ok(upgraded) = client_side.await else { return };
			let mut player = TokioIo::new(upgraded);
			if !early.is_empty() && player.write_all(&early).await.is_err() {
				return;
			}
			copy_bidirectional(&mut player, &mut server).await.ok();
		});
	}
	Ok(answer)
}

fn target_host(host: &str, path: &str) -> String
{
	if let Some(name) = host.strip_suffix(".tr.rbxcdn.com") {
		return format!("{name}.{SITE}");
	}
	if host == "tr.rbxcdn.com" {
		return if IMAGES.iter().any(|image| path.starts_with(image)) { format!("imgs.{SITE}") } else { host.to_string() };
	}
	format!("{}{SITE}", host.strip_suffix("roblox.com").unwrap_or_default())
}

fn textual(headers: &HeaderMap) -> bool
{
	if headers.get(CONTENT_ENCODING).is_some_and(|value| value != "identity") {
		return false;
	}
	let kind = headers.get(CONTENT_TYPE).and_then(|value| value.to_str().ok()).unwrap_or_default().to_ascii_lowercase();
	kind.starts_with("text/") || kind.contains("json") || kind.contains("javascript") || kind.contains("xml") || kind.contains("x-www-form-urlencoded")
}

fn site_url(value: &str) -> String
{
	value.replace("roblox.com", SITE)
}

pub fn rewrite(text: &str) -> String
{
	let mut out = String::with_capacity(text.len());
	let mut rest = text;
	while let Some(at) = rest.find(SITE) {
		let before = &rest[..at];
		let after = &rest[at + SITE.len()..];
		let boundary = !after.chars().next().is_some_and(|c| c.is_ascii_alphanumeric() || c == '-');
		let previous = before.chars().last();
		if !boundary || !matches!(previous, Some('/') | Some('.') | Some('"')) {
			out.push_str(before);
			out.push_str(SITE);
			rest = after;
			continue;
		}
		let host_start = before.rfind(|c: char| !(c.is_ascii_alphanumeric() || c == '-' || c == '.')).map_or(0, |i| i + 1);
		let prefix = &before[..host_start];
		let labels = &before[host_start..];
		let (scheme_len, escaped) = [("http://", false), ("https://", false), ("http:\\/\\/", true), ("https:\\/\\/", true)]
			.iter()
			.find(|(scheme, _)| prefix.ends_with(scheme))
			.map_or((0, false), |(scheme, escaped)| (scheme.len(), *escaped));
		let slash = if escaped { "\\/" } else { "/" };
		let path_raw = after;
		let path = if escaped { path_raw.replace("\\/", "/") } else { path_raw.to_string() };
		out.push_str(&prefix[..prefix.len() - scheme_len]);
		if scheme_len > 0 && IMAGES.iter().any(|image| path.starts_with(image)) {
			out.push_str(&format!("https:{slash}{slash}tr.rbxcdn.com"));
		} else if scheme_len > 0 {
			out.push_str(&format!("https:{slash}{slash}{labels}roblox.com"));
		} else {
			out.push_str(labels);
			out.push_str("roblox.com");
		}
		rest = after;
	}
	out.push_str(rest);
	out
}

fn clean(headers: &mut HeaderMap)
{
	for name in [CONNECTION, HOST, TE, TRANSFER_ENCODING, UPGRADE] {
		headers.remove(name);
	}
}

#[cfg(test)]
mod tests
{
	use super::rewrite;

	#[test]
	fn addresses()
	{
		assert_eq!(rewrite("http://www.ryzonx.xyz/Game/Join.ashx"), "https://www.roblox.com/Game/Join.ashx");
		assert_eq!(rewrite("https://ryzonx.xyz/x"), "https://roblox.com/x");
		assert_eq!(rewrite("\"https:\\/\\/apis.ryzonx.xyz\\/a\""), "\"https:\\/\\/apis.roblox.com\\/a\"");
		assert_eq!(rewrite("https://t0.ryzonx.xyz/thumbs/x1/150/150/A/Png/noFilter"), "https://tr.rbxcdn.com/thumbs/x1/150/150/A/Png/noFilter");
		assert_eq!(rewrite("https:\\/\\/imgs.ryzonx.xyz\\/images\\/a.png"), "https:\\/\\/tr.rbxcdn.com\\/images\\/a.png");
		assert_eq!(rewrite("Welcome to ryzonx.xyz!"), "Welcome to ryzonx.xyz!");
		assert_eq!(rewrite("{\"domain\":\"ryzonx.xyz\"}"), "{\"domain\":\"roblox.com\"}");
		assert_eq!(rewrite("a.ryzonx.xyzz"), "a.ryzonx.xyzz");
	}
}
