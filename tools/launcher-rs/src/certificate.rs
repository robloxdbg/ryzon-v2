use std::fs;
use std::path::Path;
use std::sync::Arc;

use anyhow::Result;
use base64::prelude::*;
use rcgen::*;
use ring::digest::{digest, SHA256};
use rustls::crypto::ring::default_provider;
use rustls::pki_types::{pem::*, *};
use rustls::ServerConfig;

pub fn load(client: &Path) -> Result<String>
{
	if crate::load_state("leaf.pem").is_none() {
		create()?;
	}

	let root = crate::load_state("ca.pem").unwrap_or_default();
	let list = client.join(r"ssl\cacert.pem");
	let before = fs::read_to_string(&list)?;
	let mut trusted = before.clone();
	for old in ["root.pem", "own.pem"] {
		let Some(text) = crate::load_state(old) else { continue };
		if old == "root.pem" && !text.is_empty() {
			trusted = trusted.replace(&text, "");
		}
		fs::remove_file(crate::root().join("state").join(old)).ok();
	}
	if !trusted.contains(&root) {
		trusted.push_str(&root);
	}
	if trusted != before {
		fs::write(list, trusted)?;
	}
	Ok(crate::load_state("leaf.pem").unwrap_or_default())
}

pub fn fingerprint(pem: &str) -> Result<String>
{
	let key = pem.find("-----BEGIN PRIVATE").map(|at| &pem[at..]).unwrap_or_default();
	let key = KeyPair::from_pem(key)?.subject_public_key_info();
	Ok(BASE64_STANDARD.encode(digest(&SHA256, &key)))
}

pub fn server(pem: &str) -> Result<ServerConfig>
{
	let chain = vec![CertificateDer::from_pem_slice(pem.as_bytes())?];
	let key = PrivateKeyDer::from_pem_slice(pem.as_bytes())?;
	let config = ServerConfig::builder_with_provider(Arc::new(default_provider()));
	Ok(config.with_safe_default_protocol_versions()?.with_no_client_auth().with_single_cert(chain, key)?)
}

fn create() -> Result<()>
{
	let mut ca = CertificateParams::default();
	ca.is_ca = IsCa::Ca(BasicConstraints::Constrained(0));
	ca.distinguished_name.push(DnType::CommonName, "Ryzon");
	let ca = CertifiedIssuer::self_signed(ca, KeyPair::generate()?)?;

	let key = KeyPair::generate()?;
	let sites = ["roblox.com", "*.roblox.com", "*.api.roblox.com", "tr.rbxcdn.com", "*.tr.rbxcdn.com"];
	let own = CertificateParams::new(sites.map(String::from))?.signed_by(&key, &ca)?;
	crate::save_state("ca.pem", &ca.pem())?;
	crate::save_state("leaf.pem", &(own.pem() + &key.serialize_pem()))
}
