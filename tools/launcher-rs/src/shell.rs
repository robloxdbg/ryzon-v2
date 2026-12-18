use std::mem::ManuallyDrop;

use anyhow::Result;
use windows::core::{HSTRING, PWSTR};
use windows::Win32::Foundation::HWND;
use windows::Win32::Storage::EnhancedStorage::*;
use windows::Win32::System::Com::StructuredStorage::{PROPVARIANT, PROPVARIANT_0, PROPVARIANT_0_0, PROPVARIANT_0_0_0};
use windows::Win32::System::Com::{CoInitializeEx, COINIT_APARTMENTTHREADED};
use windows::Win32::System::Variant::VT_LPWSTR;
use windows::Win32::UI::Shell::PropertiesSystem::{IPropertyStore, SHGetPropertyStoreForWindow, PROPERTYKEY};

const APP_ID: &str = "Ryzon.Player";
const NAME: &str = "Ryzon";

pub fn set_taskbar(window: HWND) -> Result<()>
{
	let bootstrapper = crate::root().join("RyzonBootstrapper.exe").display().to_string();
	let launcher = std::env::current_exe()?.display().to_string();
	unsafe {
		let _ = CoInitializeEx(None, COINIT_APARTMENTTHREADED);
	}
	let store: IPropertyStore = unsafe { SHGetPropertyStoreForWindow(window)? };
	set(&store, &PKEY_AppUserModel_RelaunchCommand, &format!("\"{bootstrapper}\""))?;
	set(&store, &PKEY_AppUserModel_RelaunchIconResource, &format!("{launcher},-1"))?;
	set(&store, &PKEY_AppUserModel_RelaunchDisplayNameResource, NAME)?;
	set(&store, &PKEY_AppUserModel_ID, APP_ID)
}

fn set(store: &IPropertyStore, key: &PROPERTYKEY, text: &str) -> Result<()>
{
	let text = HSTRING::from(text);
	let mut value = PROPVARIANT_0_0 { vt: VT_LPWSTR, ..Default::default() };
	value.Anonymous = PROPVARIANT_0_0_0 { pwszVal: PWSTR(text.as_ptr() as *mut u16) };
	let value = PROPVARIANT { Anonymous: PROPVARIANT_0 { Anonymous: ManuallyDrop::new(value) } };
	unsafe {
		store.SetValue(key, &value)?;
		store.Commit()?;
	}
	Ok(())
}
