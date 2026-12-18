use std::collections::BTreeMap;
use std::ffi::c_void;
use std::path::PathBuf;
use std::sync::Mutex;
use std::{fs, slice};

use anyhow::Result;
use hyper::header::*;
use windows::Win32::Foundation::*;
use windows::Win32::Security::Cryptography::{CryptProtectData, CryptUnprotectData, CRYPT_INTEGER_BLOB as Blob};

static JAR: Mutex<BTreeMap<String, String>> = Mutex::new(BTreeMap::new());

pub fn load()
{
	let saved = fs::read(file()).ok().and_then(|bytes| crypt(bytes, false).ok());
	let jar = saved.and_then(|bytes| serde_json::from_slice::<BTreeMap<String, String>>(&bytes).ok()).unwrap_or_default();
	*JAR.lock().unwrap() = jar;
}

pub fn attach(headers: &mut HeaderMap) -> Result<()>
{
	let mut cookies: BTreeMap<String, String> = BTreeMap::new();
	for value in headers.get_all(COOKIE) {
		for pair in value.to_str().unwrap_or_default().split(';') {
			if let Some((name, value)) = pair.trim().split_once('=') {
				cookies.insert(name.to_string(), value.to_string());
			}
		}
	}
	for (name, value) in JAR.lock().unwrap().iter() {
		cookies.insert(name.clone(), value.clone());
	}
	headers.remove(COOKIE);
	if !cookies.is_empty() {
		let line = cookies.iter().map(|(name, value)| format!("{name}={value}")).collect::<Vec<_>>().join("; ");
		headers.insert(COOKIE, HeaderValue::try_from(line)?);
	}
	Ok(())
}

pub fn keep(headers: &mut HeaderMap) -> Result<()>
{
	let mut changed = false;
	{
		let mut jar = JAR.lock().unwrap();
		for cookie in headers.get_all(SET_COOKIE) {
			let text = cookie.to_str().unwrap_or_default();
			let mut parts = text.split(';');
			let Some((name, value)) = parts.next().and_then(|pair| pair.trim().split_once('=')) else { continue };
			let expired = parts.any(|attribute| {
				let attribute = attribute.trim().to_ascii_lowercase();
				attribute == "max-age=0" || attribute.starts_with("max-age=-") || attribute.starts_with("expires=thu, 01 jan 1970")
			});
			if expired || value.is_empty() {
				changed |= jar.remove(name).is_some();
			} else if jar.get(name).map(String::as_str) != Some(value) {
				jar.insert(name.to_string(), value.to_string());
				changed = true;
			}
		}
	}
	headers.remove(SET_COOKIE);
	if changed {
		let text = serde_json::to_vec(&*JAR.lock().unwrap())?;
		fs::create_dir_all(crate::root().join("state"))?;
		fs::write(file(), crypt(text, true)?)?;
	}
	Ok(())
}

fn file() -> PathBuf
{
	crate::root().join(r"state\session")
}

fn crypt(mut bytes: Vec<u8>, lock: bool) -> Result<Vec<u8>>
{
	let from = Blob { cbData: bytes.len() as u32, pbData: bytes.as_mut_ptr() };
	let mut to = Blob::default();
	unsafe {
		if lock {
			CryptProtectData(&from, None, None, None, None, 0, &mut to)?;
		} else {
			CryptUnprotectData(&from, None, None, None, None, 0, &mut to)?;
		}
		let copy = slice::from_raw_parts(to.pbData, to.cbData as usize).to_vec();
		LocalFree(HLOCAL(to.pbData as *mut c_void)).ok();
		Ok(copy)
	}
}
