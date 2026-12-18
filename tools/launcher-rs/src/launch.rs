use std::collections::HashMap;
use std::path::Path;
use std::process::{Command, Stdio};
use std::thread::sleep;
use std::time::Duration;
use std::{env, fs};

use anyhow::{Context, Result};
use percent_encoding::percent_decode_str;

use crate::{certificate, dress, proxy, session, storage};

pub fn run(args: &[String]) -> Result<()>
{
	let exe = env::current_exe()?;
	let dir = exe.parent().context("no folder")?.to_path_buf();
	let player = dir.join("RobloxPlayerBeta.exe");
	if args.first().map(String::as_str) == Some("--proxy-test") {
		session::load();
		let pem = certificate::load(&dir)?;
		crate::save_state("proxy-test.port", &proxy::start(&pem)?.to_string())?;
		sleep(Duration::from_secs(120));
		return Ok(());
	}
	let link = args.iter().find(|arg| arg.contains(':') && !arg.starts_with('-')).cloned().unwrap_or_default();
	let player_args = player_args(&link);
	crate::log(&format!("launch ({}): {}", if link.is_empty() { "app" } else { "link" }, describe(&player_args)));

	base_url(&dir).ok();
	session::load();
	let pem = certificate::load(&dir)?;
	let key = certificate::fingerprint(&pem)?;
	let proxy = format!("http://127.0.0.1:{}", proxy::start(&pem)?);
	env::set_var("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", format!("--proxy-server={proxy} --ignore-certificate-errors-spki-list={key}"));
	env::set_var("WEBVIEW2_USER_DATA_FOLDER", crate::root().join("WebView2"));
	env::set_var("https_proxy", &proxy);

	storage::recover().ok();
	if storage::enter(unsafe { dress::roblox_open() }).unwrap_or(false) {
		site_theme();
	}
	let mut game = match Command::new(&player).args(&player_args).current_dir(&dir).stdout(Stdio::null()).spawn() {
		Ok(game) => game,
		Err(error) => {
			storage::leave();
			return Err(error).context("could not start the player");
		}
	};
	let pid = game.id();
	while game.try_wait()?.is_none() {
		unsafe { dress::rename_client(pid) };
		sleep(Duration::from_millis(250));
	}
	storage::leave();
	crate::log("player closed");
	Ok(())
}

fn site_theme()
{
	let path = crate::local().join(r"Roblox\LocalStorage\appStorage.json");
	let Ok(text) = fs::read_to_string(&path) else { return };
	let Ok(mut value) = serde_json::from_str::<serde_json::Value>(text.trim_start_matches('\u{feff}')) else { return };
	let Some(object) = value.as_object_mut() else { return };
	let theme = object.remove("DeviceLevelTheme").is_some();
	let stamp = object.remove("DeviceLevelThemeSnapshotTimestamp").is_some();
	let account = object.get("UserId").and_then(|id| id.as_str()).and_then(account_theme);
	let seeded = match account {
		Some(chosen) if object.get("AuthenticatedTheme").and_then(|known| known.as_str()) != Some(chosen.as_str()) => {
			object.insert("AuthenticatedTheme".into(), serde_json::Value::String(chosen));
			true
		}
		_ => false,
	};
	if theme || stamp || seeded {
		fs::write(&path, value.to_string()).ok();
	}
}

fn account_theme(user: &str) -> Option<String>
{
	if user.is_empty() || !user.bytes().all(|byte| byte.is_ascii_digit()) {
		return None;
	}
	let url = format!("https://accountsettings.{}/v1/themes/User/{user}", crate::SITE);
	let runtime = tokio::runtime::Builder::new_current_thread().enable_all().build().ok()?;
	let text = runtime.block_on(async {
		let client = reqwest::Client::builder().no_proxy().timeout(Duration::from_secs(3)).build().ok()?;
		let response = client.get(&url).send().await.ok()?;
		if !response.status().is_success() {
			return None;
		}
		response.text().await.ok()
	})?;
	let value: serde_json::Value = serde_json::from_str(&text).ok()?;
	let chosen = value.get("themeType")?.as_str()?.to_ascii_lowercase();
	(chosen == "dark" || chosen == "light").then_some(chosen)
}

fn base_url(dir: &Path) -> Result<()>
{
	let path = dir.join("AppSettings.xml");
	let text = fs::read_to_string(&path).unwrap_or_default();
	let want = "<BaseUrl>http://www.roblox.com</BaseUrl>";
	if !text.contains(want) {
		let fixed = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Settings>\r\n\t<ContentFolder>content</ContentFolder>\r\n\t"
			.to_string() + want + "\r\n</Settings>\r\n";
		fs::write(&path, fixed)?;
	}
	Ok(())
}

fn fields(link: &str) -> HashMap<String, String>
{
	let body = link.split_once(':').map_or("", |(_, body)| body);
	let pairs = body.split('+').filter_map(|part| part.split_once(':'));
	pairs.map(|(key, value)| (key.to_ascii_lowercase(), percent_decode_str(value).decode_utf8_lossy().into_owned())).collect()
}

fn player_args(link: &str) -> Vec<String>
{
	if link.is_empty() {
		return vec!["--app".into()];
	}
	let fields = fields(link);
	if !fields.contains_key("launchmode") {
		if let Some(place) = place_id(link) {
			return vec!["--app".into(), "--deeplink".into(), format!("roblox://experiences/start?placeId={place}")];
		}
		return vec!["--app".into()];
	}
	let ticket = fields.get("gameinfo").filter(|value| clean(value));
	let join = fields.get("placelauncherurl").map(|url| roblox_url(url)).filter(|url| clean(url));
	let mut args = vec!["--app".to_string()];
	if let Some(ticket) = ticket {
		args.extend(["-t".into(), ticket.clone()]);
	}
	if let (Some(_), Some(join)) = (ticket, join) {
		args.extend(["-j".into(), join]);
	}
	for (key, flag) in [("browsertrackerid", "-b"), ("robloxlocale", "--rloc"), ("gamelocale", "--gloc")] {
		if let Some(value) = fields.get(key).filter(|value| clean(value) && !value.is_empty()) {
			args.extend([flag.into(), value.clone()]);
		}
	}
	if let Some(time) = fields.get("launchtime").filter(|value| clean(value) && !value.is_empty()) {
		args.push(format!("--launchtime={time}"));
	}
	args
}

fn place_id(link: &str) -> Option<String>
{
	for key in ["placeId=", "placeId%3D"] {
		if let Some(at) = link.find(key) {
			let digits: String = link[at + key.len()..].chars().take_while(char::is_ascii_digit).take(18).collect();
			if !digits.is_empty() {
				return Some(digits);
			}
		}
	}
	None
}

fn roblox_url(url: &str) -> String
{
	let url = url.strip_prefix("http://").map_or_else(|| url.to_string(), |rest| format!("https://{rest}"));
	let Some(rest) = url.strip_prefix("https://") else { return url };
	let end = rest.find(['/', '?']).unwrap_or(rest.len());
	let host = &rest[..end];
	for domain in [crate::SITE, "ryzon.wtf"] {
		if host == domain || host.ends_with(&format!(".{domain}")) {
			return format!("https://{}roblox.com{}", &host[..host.len() - domain.len()], &rest[end..]);
		}
	}
	url
}

fn clean(text: &str) -> bool
{
	!text.starts_with('-') && !text.chars().any(|c| c == '"' || c.is_control() || c.is_whitespace())
}

fn describe(args: &[String]) -> String
{
	let mut shown = args.to_vec();
	if let Some(at) = shown.iter().position(|arg| arg == "-t") {
		if at + 1 < shown.len() {
			shown[at + 1] = "<ticket>".into();
		}
	}
	shown.join(" ")
}
