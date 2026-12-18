use windows::core::*;
use windows::Win32::Foundation::*;
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::UI::WindowsAndMessaging::*;

pub unsafe fn rename_client(pid: u32) -> bool
{
	let mut after = HWND(0);
	loop {
		let game = FindWindowExW(HWND(0), after, w!("WINDOWSCLIENT"), w!("Roblox"));
		if game == HWND(0) {
			return false;
		}
		let mut owner = 0u32;
		GetWindowThreadProcessId(game, Some(&mut owner));
		if owner == pid {
			return dress(game).is_ok();
		}
		after = game;
	}
}

pub unsafe fn roblox_open() -> bool
{
	FindWindowW(w!("WINDOWSCLIENT"), PCWSTR::null()) != HWND(0)
}

unsafe fn dress(game: HWND) -> anyhow::Result<()>
{
	let exe = GetModuleHandleW(None)?;
	if let (Ok(small), Ok(big)) = (
		LoadImageW(exe, PCWSTR(1 as _), IMAGE_ICON, 16, 16, LR_SHARED),
		LoadImageW(exe, PCWSTR(1 as _), IMAGE_ICON, 32, 32, LR_SHARED),
	) {
		PostMessageW(game, WM_SETICON, WPARAM(ICON_SMALL as usize), LPARAM(small.0)).ok();
		PostMessageW(game, WM_SETICON, WPARAM(ICON_BIG as usize), LPARAM(big.0)).ok();
	}
	SetWindowTextW(game, w!("Ryzon"))?;
	if let Err(error) = crate::shell::set_taskbar(game) {
		crate::log(&format!("taskbar: {error:#}"));
	}
	Ok(())
}
