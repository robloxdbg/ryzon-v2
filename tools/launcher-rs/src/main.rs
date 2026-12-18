#![windows_subsystem = "windows"]

mod certificate;
mod dress;
mod launch;
mod proxy;
mod session;
mod shell;
mod storage;

use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::PathBuf;
use std::env;

use anyhow::Result;

pub const SITE: &str = "ryzonx.xyz";

fn main()
{
	let args: Vec<String> = env::args().skip(1).collect();
	if let Err(error) = launch::run(&args) {
		log(&format!("launch failed: {error:#}"));
		std::process::exit(1);
	}
}

fn local() -> PathBuf
{
	env::var_os("LOCALAPPDATA").expect("LOCALAPPDATA is not set").into()
}

fn root() -> PathBuf
{
	local().join("Ryzon")
}

fn load_state(name: &str) -> Option<String>
{
	fs::read_to_string(root().join("state").join(name)).ok()
}

fn save_state(name: &str, text: &str) -> Result<()>
{
	fs::create_dir_all(root().join("state"))?;
	Ok(fs::write(root().join("state").join(name), text)?)
}

pub fn log(line: &str)
{
	let now = unsafe { windows::Win32::System::SystemInformation::GetLocalTime() };
	let stamp = format!("{:04}-{:02}-{:02} {:02}:{:02}:{:02}", now.wYear, now.wMonth, now.wDay, now.wHour, now.wMinute, now.wSecond);
	if let Ok(mut file) = OpenOptions::new().create(true).append(true).open(root().join("launcher.log")) {
		writeln!(file, "{stamp} {line}").ok();
	}
}
