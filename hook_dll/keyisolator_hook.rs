#![no_std]
#![allow(non_snake_case, non_camel_case_types)]

use core::ffi::c_void;
use core::panic::PanicInfo;
use core::ptr;
use core::sync::atomic::{AtomicU64, Ordering};

#[panic_handler]
fn panic(_info: &PanicInfo) -> ! {
    loop {}
}

type BOOL = i32;
type DWORD = u32;
type UINT = u32;
type WPARAM = usize;
type LPARAM = isize;
type LRESULT = isize;
type HANDLE = *mut c_void;
type HHOOK = *mut c_void;
type HINSTANCE = *mut c_void;
type HWND = *mut c_void;

const DLL_PROCESS_ATTACH: DWORD = 1;
const DLL_PROCESS_DETACH: DWORD = 0;

const FILE_MAP_READ: DWORD = 0x0004;
const WH_KEYBOARD: i32 = 2;
const WH_GETMESSAGE: i32 = 3;

const WM_NULL: UINT = 0x0000;
const WM_KEYDOWN: UINT = 0x0100;
const WM_KEYUP: UINT = 0x0101;
const WM_CHAR: UINT = 0x0102;
const WM_DEADCHAR: UINT = 0x0103;
const WM_SYSKEYDOWN: UINT = 0x0104;
const WM_SYSKEYUP: UINT = 0x0105;
const WM_SYSCHAR: UINT = 0x0106;
const WM_SYSDEADCHAR: UINT = 0x0107;

const PM_REMOVE: WPARAM = 0x0001;

const SHARED_MAGIC: u32 = 0x4B49534F; // "KISO"
const RING_SIZE: usize = 64;

const FLAG_EXTENDED: u32 = 1 << 0;
const FLAG_UP: u32 = 1 << 1;
const FLAG_BLOCK: u32 = 1 << 2;

#[repr(C)]
struct POINT {
    x: i32,
    y: i32,
}

#[repr(C)]
struct MSG {
    hwnd: HWND,
    message: UINT,
    wParam: WPARAM,
    lParam: LPARAM,
    time: DWORD,
    pt: POINT,
}

#[repr(C)]
#[derive(Copy, Clone)]
struct RawEventSlot {
    seq: u64,
    tick_ms: u64,
    vk: u32,
    scan_code: u32,
    flags: u32,
    reserved: u32,
}

#[repr(C)]
struct SharedBlockState {
    magic: u32,
    active: u32,
    latest_seq: u64,
    suppress_char_until_ms: u64,
    last_blocked_vk: u32,
    last_blocked_scan: u32,
    slots: [RawEventSlot; RING_SIZE],
}

#[link(name = "kernel32")]
extern "system" {
    fn OpenFileMappingW(dwDesiredAccess: DWORD, bInheritHandle: BOOL, lpName: *const u16) -> HANDLE;
    fn MapViewOfFile(hFileMappingObject: HANDLE, dwDesiredAccess: DWORD, dwFileOffsetHigh: DWORD, dwFileOffsetLow: DWORD, dwNumberOfBytesToMap: usize) -> *mut c_void;
    fn UnmapViewOfFile(lpBaseAddress: *const c_void) -> BOOL;
    fn CloseHandle(hObject: HANDLE) -> BOOL;
    fn GetTickCount64() -> u64;
    fn SwitchToThread() -> BOOL;
    fn DisableThreadLibraryCalls(hLibModule: HINSTANCE) -> BOOL;
}

#[link(name = "user32")]
extern "system" {
    fn CallNextHookEx(hhk: HHOOK, nCode: i32, wParam: WPARAM, lParam: LPARAM) -> LRESULT;
    fn SetWindowsHookExW(idHook: i32, lpfn: *const c_void, hMod: HINSTANCE, dwThreadId: DWORD) -> HHOOK;
    fn UnhookWindowsHookEx(hhk: HHOOK) -> BOOL;
}

static mut G_HINST: HINSTANCE = ptr::null_mut();
static mut G_MAP_HANDLE: HANDLE = ptr::null_mut();
static mut G_SHARED_PTR: *const SharedBlockState = ptr::null();
static G_LAST_OPEN_ATTEMPT_MS: AtomicU64 = AtomicU64::new(0);

// UTF-16 "Local\KeyIsolator_SharedState_v1\0"
const SHARED_NAME_W: &[u16] = &[
    b'L' as u16, b'o' as u16, b'c' as u16, b'a' as u16, b'l' as u16, b'\\' as u16,
    b'K' as u16, b'e' as u16, b'y' as u16, b'I' as u16, b's' as u16, b'o' as u16,
    b'l' as u16, b'a' as u16, b't' as u16, b'o' as u16, b'r' as u16, b'_' as u16,
    b'S' as u16, b'h' as u16, b'a' as u16, b'r' as u16, b'e' as u16, b'd' as u16,
    b'S' as u16, b't' as u16, b'a' as u16, b't' as u16, b'e' as u16, b'_' as u16,
    b'v' as u16, b'1' as u16, 0,
];

unsafe fn get_shared() -> Option<&'static SharedBlockState> {
    if !G_SHARED_PTR.is_null() {
        let s = &*G_SHARED_PTR;
        if ptr::read_volatile(&s.magic) == SHARED_MAGIC {
            return Some(s);
        }
        return None;
    }

    let now = GetTickCount64();
    let prev = G_LAST_OPEN_ATTEMPT_MS.load(Ordering::Relaxed);
    if now.saturating_sub(prev) < 150 {
        return None;
    }
    G_LAST_OPEN_ATTEMPT_MS.store(now, Ordering::Relaxed);

    let h = OpenFileMappingW(FILE_MAP_READ, 0, SHARED_NAME_W.as_ptr());
    if h.is_null() {
        return None;
    }
    let map_ptr = MapViewOfFile(h, FILE_MAP_READ, 0, 0, core::mem::size_of::<SharedBlockState>());
    if map_ptr.is_null() {
        CloseHandle(h);
        return None;
    }
    G_MAP_HANDLE = h;
    G_SHARED_PTR = map_ptr as *const SharedBlockState;
    let s = &*G_SHARED_PTR;
    if ptr::read_volatile(&s.magic) == SHARED_MAGIC {
        Some(s)
    } else {
        None
    }
}

#[inline]
fn normalize_vk(vk: u32) -> u32 {
    match vk {
        0xA0 | 0xA1 => 0x10,
        0xA2 | 0xA3 => 0x11,
        0xA4 | 0xA5 => 0x12,
        _ => vk,
    }
}

unsafe fn lookup_decision(state: &SharedBlockState, vk: u32, scan: u32, is_ext: bool, is_up: bool, now_ms: u64) -> Option<bool> {
    let latest = ptr::read_volatile(&state.latest_seq);
    if latest == 0 {
        return None;
    }

    let norm_vk = normalize_vk(vk);
    let max_back = if latest < 24 { latest } else { 24 };

    // Pass 1: exact match on scan code + extended + up/down
    let mut back: u64 = 0;
    while back < max_back {
        let seq = latest - back;
        let idx = ((seq - 1) as usize) & (RING_SIZE - 1);
        let slot = ptr::read_volatile(&state.slots[idx]);
        if slot.seq == seq {
            if now_ms.saturating_sub(slot.tick_ms) > 180 {
                break;
            }
            let slot_ext = (slot.flags & FLAG_EXTENDED) != 0;
            let slot_up = (slot.flags & FLAG_UP) != 0;
            if slot_up == is_up && slot.scan_code == scan && slot_ext == is_ext {
                return Some((slot.flags & FLAG_BLOCK) != 0);
            }
        }
        back += 1;
    }

    // Pass 2: fallback match on normalized VK + up/down
    back = 0;
    while back < max_back {
        let seq = latest - back;
        let idx = ((seq - 1) as usize) & (RING_SIZE - 1);
        let slot = ptr::read_volatile(&state.slots[idx]);
        if slot.seq == seq {
            if now_ms.saturating_sub(slot.tick_ms) > 180 {
                break;
            }
            let slot_up = (slot.flags & FLAG_UP) != 0;
            if slot_up == is_up && normalize_vk(slot.vk) == norm_vk {
                return Some((slot.flags & FLAG_BLOCK) != 0);
            }
        }
        back += 1;
    }

    None
}

unsafe fn should_block_key(vk: u32, scan: u32, is_ext: bool, is_up: bool) -> bool {
    // Never block F13..F24 output hotkeys
    if vk >= 0x7C && vk <= 0x87 {
        return false;
    }

    let state = match get_shared() {
        Some(s) => s,
        None => return false,
    };

    if ptr::read_volatile(&state.active) == 0 {
        return false;
    }

    let start_ms = GetTickCount64();
    if let Some(block) = lookup_decision(state, vk, scan, is_ext, is_up, start_ms) {
        return block;
    }

    // Brief bounded spin-yield (max 12ms) in case WH_KEYBOARD beat KeyIsolator's WM_INPUT thread
    let initial_seq = ptr::read_volatile(&state.latest_seq);
    loop {
        SwitchToThread();
        let now_ms = GetTickCount64();
        let cur_seq = ptr::read_volatile(&state.latest_seq);
        if cur_seq != initial_seq {
            if let Some(block) = lookup_decision(state, vk, scan, is_ext, is_up, now_ms) {
                return block;
            }
        }
        if now_ms.saturating_sub(start_ms) >= 12 {
            break;
        }
    }

    false
}

#[no_mangle]
pub unsafe extern "system" fn KeyboardProc(nCode: i32, wParam: WPARAM, lParam: LPARAM) -> LRESULT {
    if nCode >= 0 {
        let vk = (wParam & 0xFFFF) as u32;
        let lp = lParam as usize;
        let scan = ((lp >> 16) & 0xFF) as u32;
        let is_ext = (lp & (1usize << 24)) != 0;
        let is_up = (lp & (1usize << 31)) != 0;

        if should_block_key(vk, scan, is_ext, is_up) {
            return 1;
        }
    }
    CallNextHookEx(ptr::null_mut(), nCode, wParam, lParam)
}

#[no_mangle]
pub unsafe extern "system" fn GetMsgProc(nCode: i32, wParam: WPARAM, lParam: LPARAM) -> LRESULT {
    if nCode >= 0 && wParam == PM_REMOVE && lParam != 0 {
        let msg = &mut *(lParam as *mut MSG);
        match msg.message {
            WM_KEYDOWN | WM_KEYUP | WM_SYSKEYDOWN | WM_SYSKEYUP => {
                let vk = (msg.wParam & 0xFFFF) as u32;
                let lp = msg.lParam as usize;
                let scan = ((lp >> 16) & 0xFF) as u32;
                let is_ext = (lp & (1usize << 24)) != 0;
                let is_up = msg.message == WM_KEYUP || msg.message == WM_SYSKEYUP || (lp & (1usize << 31)) != 0;

                if should_block_key(vk, scan, is_ext, is_up) {
                    msg.message = WM_NULL;
                }
            }
            WM_CHAR | WM_SYSCHAR | WM_DEADCHAR | WM_SYSDEADCHAR => {
                if let Some(state) = get_shared() {
                    if ptr::read_volatile(&state.active) != 0 {
                        let until = ptr::read_volatile(&state.suppress_char_until_ms);
                        if until > 0 && GetTickCount64() <= until {
                            msg.message = WM_NULL;
                        }
                    }
                }
            }
            _ => {}
        }
    }
    CallNextHookEx(ptr::null_mut(), nCode, wParam, lParam)
}

#[no_mangle]
pub unsafe extern "system" fn InstallGlobalHooks(outKbHook: *mut HHOOK, outMsgHook: *mut HHOOK) -> BOOL {
    if G_HINST.is_null() {
        return 0;
    }
    let kb = SetWindowsHookExW(WH_KEYBOARD, KeyboardProc as *const c_void, G_HINST, 0);
    let gm = SetWindowsHookExW(WH_GETMESSAGE, GetMsgProc as *const c_void, G_HINST, 0);
    if !outKbHook.is_null() {
        *outKbHook = kb;
    }
    if !outMsgHook.is_null() {
        *outMsgHook = gm;
    }
    if !kb.is_null() || !gm.is_null() { 1 } else { 0 }
}

#[no_mangle]
pub unsafe extern "system" fn UninstallGlobalHooks(kbHook: HHOOK, msgHook: HHOOK) {
    if !kbHook.is_null() {
        UnhookWindowsHookEx(kbHook);
    }
    if !msgHook.is_null() {
        UnhookWindowsHookEx(msgHook);
    }
}

#[no_mangle]
pub unsafe extern "system" fn _DllMainCRTStartup(hinst: HINSTANCE, reason: DWORD, _reserved: *mut c_void) -> BOOL {
    if reason == DLL_PROCESS_ATTACH {
        G_HINST = hinst;
        DisableThreadLibraryCalls(hinst);
    } else if reason == DLL_PROCESS_DETACH {
        if !G_SHARED_PTR.is_null() {
            UnmapViewOfFile(G_SHARED_PTR as *const c_void);
            G_SHARED_PTR = ptr::null();
        }
        if !G_MAP_HANDLE.is_null() {
            CloseHandle(G_MAP_HANDLE);
            G_MAP_HANDLE = ptr::null_mut();
        }
    }
    1
}
