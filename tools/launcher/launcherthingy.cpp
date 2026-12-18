#include <windows.h>
#include <iostream>
#include <fstream>
#include <iterator>
#include <string>
#include <vector>
#include <tlhelp32.h>
#include <psapi.h>
#include <comdef.h>
#include <sstream>
#include <shlobj.h>
#include <thread>
#include <algorithm>
#include <functional>
#include <chrono>
#ifdef small                                                                            
#undef small
#endif
#include "installer/core.hpp"

// Outcome of one scan: copies found, copies rewritten, and writes Windows refused.
struct PatchPass { int found = 0, written = 0, failed = 0; };

// Writes bytes into the client with a plain WriteProcessMemory, as the published launcher always has. Page protections
// are never changed here: doing that (and writing while the player ran) is what crashed clients in the 53b3 build.
bool WriteChecked(HANDLE process, BYTE* at, const std::string& bytes, DWORD) {
    SIZE_T written = 0;
    return WriteProcessMemory(process, at, bytes.data(), bytes.size(), &written) && written == bytes.size();
}

// Scans the client's own memory (heap and image pages; mapped files are skipped) for search and, when replace is
// true, overwrites every copy in place. Only writes that WriteProcessMemory confirms count as written.
PatchPass PatchMemory(DWORD pid, const char* search, const char* replacement, bool replace = true) {
    PatchPass pass;
    HANDLE hProcess = OpenProcess(PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_VM_OPERATION | PROCESS_QUERY_INFORMATION, FALSE, pid);
    if (!hProcess) return pass;
    SYSTEM_INFO sysInfo;
    GetSystemInfo(&sysInfo);
    const std::string needle(search), with(replacement);
    const std::boyer_moore_horspool_searcher<std::string::const_iterator> finder(needle.begin(), needle.end());
    MEMORY_BASIC_INFORMATION mbi;
    BYTE* addr = (BYTE*)sysInfo.lpMinimumApplicationAddress;
    std::vector<char> buffer;
    while (addr < sysInfo.lpMaximumApplicationAddress) {
        if (VirtualQueryEx(hProcess, addr, &mbi, sizeof(mbi)) != sizeof(mbi) || !mbi.RegionSize) break;
        bool readable = mbi.State == MEM_COMMIT && mbi.Protect != PAGE_NOACCESS && !(mbi.Protect & PAGE_GUARD)
            && mbi.Type != MEM_MAPPED;
        if (readable) {
            buffer.resize(mbi.RegionSize);
            SIZE_T bytesRead = 0;
            if (ReadProcessMemory(hProcess, addr, buffer.data(), mbi.RegionSize, &bytesRead) || bytesRead > 0) {
                auto begin = buffer.begin(), end = buffer.begin() + bytesRead;
                for (auto it = std::search(begin, end, finder); it != end; it = std::search(it + needle.size(), end, finder)) {
                    pass.found++;
                    if (!replace) continue;
                    BYTE* at = addr + (it - begin);
                    if (WriteChecked(hProcess, at, with, sysInfo.dwPageSize))
                        pass.written++;
                    else
                        pass.failed++;
                }
            }
        }
        addr = (BYTE*)mbi.BaseAddress + mbi.RegionSize;
    }
    CloseHandle(hProcess);
    return pass;
}

// The player loads images (thumbnails in the app and in game: avatars, shop and inventory pictures) only from its trusted
// image hosts: Roblox's CDN hosts and one std::string built at startup from "img.youtube.com" ("Trust check failed"
// otherwise). Ryzon's images are on t0/imgs.<domain>, so that entry becomes imgs.<domain> (same length), the host Studio's
// package already trusts (build_studio.py) and the site gives the player for images.
void PatchLog(const std::string& line);
void PatchImageHost(DWORD pid) {
    static const std::string host = "imgs.ryzonx.xyz";
    static_assert(sizeof("imgs.ryzonx.xyz") == sizeof("img.youtube.com"), "the image host must be as long as img.youtube.com");
    PatchPass pass = PatchMemory(pid, "img.youtube.com", host.c_str());
    if (pass.found) PatchLog("image host: found " + std::to_string(pass.found) + ", written " + std::to_string(pass.written) + ", failed " + std::to_string(pass.failed));
}

bool SuspendProcess(DWORD pid) {
    HANDLE hSnapshot = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
    if (hSnapshot == INVALID_HANDLE_VALUE) return false;

    THREADENTRY32 te32;
    te32.dwSize = sizeof(THREADENTRY32);

    if (Thread32First(hSnapshot, &te32)) {
        do {
            if (te32.th32OwnerProcessID == pid) {
                HANDLE hThread = OpenThread(THREAD_SUSPEND_RESUME, FALSE, te32.th32ThreadID);
                if (hThread) {
                    SuspendThread(hThread);
                    CloseHandle(hThread);
                }
            }
        } while (Thread32Next(hSnapshot, &te32));
    }

    CloseHandle(hSnapshot);
    return true;
}

bool ResumeProcess(DWORD pid) {
    HANDLE hSnapshot = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
    if (hSnapshot == INVALID_HANDLE_VALUE) return false;

    THREADENTRY32 te32;
    te32.dwSize = sizeof(THREADENTRY32);

    if (Thread32First(hSnapshot, &te32)) {
        do {
            if (te32.th32OwnerProcessID == pid) {
                HANDLE hThread = OpenThread(THREAD_SUSPEND_RESUME, FALSE, te32.th32ThreadID);
                if (hThread) {
                    ResumeThread(hThread);
                    CloseHandle(hThread);
                }
            }
        } while (Thread32Next(hSnapshot, &te32));
    }

    CloseHandle(hSnapshot);
    return true;
}

// %LOCALAPPDATA%\Ryzon\launcher.log: what each patch pass found, so a launch can be checked afterwards.
void PatchLog(const std::string& line) {
    char local[MAX_PATH];
    if (!GetEnvironmentVariableA("LOCALAPPDATA", local, MAX_PATH)) return;
    std::string path = std::string(local) + "\\Ryzon\\launcher.log";
    WIN32_FILE_ATTRIBUTE_DATA info;
    bool big = GetFileAttributesExA(path.c_str(), GetFileExInfoStandard, &info) && info.nFileSizeLow > 512 * 1024;
    std::ofstream out(path, big ? std::ios::trunc : std::ios::app);
    SYSTEMTIME t; GetLocalTime(&t);
    char stamp[32]; snprintf(stamp, sizeof stamp, "%04d-%02d-%02d %02d:%02d:%02d ", t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond);
    out << stamp << line << "\n";
}

// True once the player has a UDP socket: that is RakNet connecting to a game server. iphlpapi is loaded at runtime so its
// headers (which want winsock2 before windows.h) stay out of this file.
bool HasUdpSocket(DWORD pid) {
    typedef DWORD(WINAPI* GetTable)(PVOID, PDWORD, BOOL, ULONG, int, ULONG);
    static GetTable get = (GetTable)GetProcAddress(LoadLibraryA("iphlpapi.dll"), "GetExtendedUdpTable");
    if (!get) return false;
    for (ULONG family : {2UL /* AF_INET */, 23UL /* AF_INET6 */}) {
        DWORD size = 0;
        get(nullptr, &size, FALSE, family, 1 /* UDP_TABLE_OWNER_PID */, 0);
        if (!size) continue;
        std::vector<BYTE> table(size + 4096);
        size = (DWORD)table.size();
        if (get(table.data(), &size, FALSE, family, 1, 0) != NO_ERROR) continue;
        DWORD count = *(DWORD*)table.data();
        // MIB_UDPROW_OWNER_PID is {addr, port, pid}; MIB_UDP6ROW_OWNER_PID is {addr[16], scope, port, pid}.
        size_t rowSize = family == 2 ? 12 : 28, pidAt = family == 2 ? 8 : 24;
        for (DWORD i = 0; i < count; i++)
            if (*(DWORD*)(table.data() + 4 + i * rowSize + pidAt) == pid) return true;
    }
    return false;
}

// The newest player log (%LOCALAPPDATA%\Roblox\logs\*_Player_*_last.log) written since this launch, or "".
std::string PlayerLogSince(FILETIME launched) {
    char local[MAX_PATH];
    if (!GetEnvironmentVariableA("LOCALAPPDATA", local, MAX_PATH)) return "";
    std::string dir = std::string(local) + "\\Roblox\\logs\\";
    WIN32_FIND_DATAA fd;
    HANDLE h = FindFirstFileA((dir + "*_Player_*_last.log").c_str(), &fd);
    if (h == INVALID_HANDLE_VALUE) return "";
    std::string best; FILETIME bestTime = launched;
    do {
        if (CompareFileTime(&fd.ftCreationTime, &bestTime) >= 0) { bestTime = fd.ftCreationTime; best = dir + fd.cFileName; }
    } while (FindNextFileA(h, &fd));
    FindClose(h);
    return best;
}

// The address the player used for the ticket redeem, once its log shows the request ("" until then). Our flags turn on
// HttpTraceLight, so every request URL is logged as it is made.
std::string RedeemSeen(const std::string& log) {
    if (log.empty()) return "";
    HANDLE f = CreateFileA(log.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (f == INVALID_HANDLE_VALUE) return "";
    std::string text; char buf[65536]; DWORD got = 0;
    while (text.size() < 8 * 1024 * 1024 && ReadFile(f, buf, sizeof buf, &got, nullptr) && got) text.append(buf, got);
    CloseHandle(f);
    size_t at = text.find("/v1/authentication-ticket/redeem");
    if (at == std::string::npos) return "";
    size_t start = text.rfind("url:\"", at);
    return start == std::string::npos ? "redeem" : text.substr(start + 5, at - start - 5);
}

// The client keeps making new copies of its host names after it starts (the ticket redeem address is built at runtime
// from "roblox.com"), so a single early pass is not enough: a copy that is missed sends that request to roblox.com and the
// player fails with "authentication error, code 0". The old loop only wrote once it could see 9 copies and then stopped,
// so copies made before or after that moment were never rewritten. Now every pass rewrites whatever it finds, always with
// the player paused, every 250 ms, and it stops as soon as the player's log shows the ticket redeem request. It must stop
// there: right after sign-in the player loads its CoreScripts (loading screen, menu, player list, backpack), and their
// source holds "roblox.com" too; rewriting it while they loaded left them broken (no menu, player list or backpack).
// Without a redeem (opening the app signed out) it stops when the player connects to a game server or after 45 seconds.
void PatchWhileRunning(DWORD pid, const char* search, const char* replace) {
    HANDLE alive = OpenProcess(SYNCHRONIZE, FALSE, pid);
    if (!alive) return;
    auto start = std::chrono::steady_clock::now();
    FILETIME launched; GetSystemTimeAsFileTime(&launched);
    ULARGE_INTEGER back; back.LowPart = launched.dwLowDateTime; back.HighPart = launched.dwHighDateTime;
    back.QuadPart -= 30ULL * 10000000ULL; // the player may have created its log a little before this loop starts
    launched.dwLowDateTime = back.LowPart; launched.dwHighDateTime = back.HighPart;
    std::string playerLog;
    int quietLogs = 0;
    while (WaitForSingleObject(alive, 0) == WAIT_TIMEOUT) {
        double elapsed = std::chrono::duration<double>(std::chrono::steady_clock::now() - start).count();
        if (elapsed >= 45) break;
        if (playerLog.empty()) playerLog = PlayerLogSince(launched);
        std::string redeem = RedeemSeen(playerLog);
        if (!redeem.empty()) { PatchLog("ticket redeem sent to " + redeem + ", patching stops at " + std::to_string((int)(elapsed * 1000)) + " ms"); break; }
        if (HasUdpSocket(pid)) { PatchLog("player is connecting to a game server, patching stops at " + std::to_string((int)(elapsed * 1000)) + " ms"); break; }
        if (!SuspendProcess(pid)) break;
        PatchPass pass = PatchMemory(pid, search, replace);
        // The singleton names only matter while the player starts up; one scan per name keeps each pause short later on.
        PatchPass mutex, event;
        if (elapsed < 5) {
            mutex = PatchMemory(pid, "ROBLOX_singletonMutex", "ROBLOS_singletonMutex");
            event = PatchMemory(pid, "ROBLOX_singletonEvent", "ROBLOS_singletonEvent");
        }
        if (elapsed < 10) PatchImageHost(pid);
        ResumeProcess(pid);
        if (pass.written || mutex.written || event.written) {
            PatchLog("pass at " + std::to_string((int)(elapsed * 1000)) + " ms: " + search + " found " + std::to_string(pass.found)
                + ", written " + std::to_string(pass.written) + ", failed " + std::to_string(pass.failed)
                + (mutex.found + event.found ? ", singleton names " + std::to_string(mutex.written + event.written) + "/" + std::to_string(mutex.found + event.found) : ""));
            quietLogs = 0;
        } else if (quietLogs++ == 0) {
            PatchLog("pass at " + std::to_string((int)(elapsed * 1000)) + " ms: nothing new (" + std::to_string(pass.failed) + " copies Windows would not let us write)");
        }
        if (WaitForSingleObject(alive, 250) != WAIT_TIMEOUT) break;
    }
    PatchLog(WaitForSingleObject(alive, 0) == WAIT_TIMEOUT ? "patching finished" : "client exited");
    CloseHandle(alive);
}

                                                                                        
                                                                                       
std::string PlaceFromLink(const std::string& link) {
    for (const char* key : { "placeId%3D", "placeId=" }) {
        size_t at = link.find(key);
        if (at == std::string::npos) continue;
        at += strlen(key);
        size_t end = at;
        while (end < link.size() && end - at < 18 && link[end] >= '0' && link[end] <= '9') end++;
        if (end > at) return link.substr(at, end - at);
    }
    return "";
}

                                                                                                                         
                                                                                                                             
                                                                           
std::string SignedInJoinArgs(const std::string& link) {
    std::string args = rz::EngineArgs(link);
    if (args.rfind("--play -t ", 0) != 0) return "";
    size_t plain = args.find(" -j \"http://");
    if (plain != std::string::npos) args.insert(plain + 9, "s");
    size_t j = args.find(" -j \"https://");
    if (j == std::string::npos) return "";
    size_t host = j + 13, end = args.find_first_of("/?\"", host);
    if (end == std::string::npos || args[end] != '/') return "";
    std::string name = args.substr(host, end - host);
                                                                                                                                       
    for (const char* domain : { "ryzonx.xyz", "ryzon.wtf", "roblox.com" }) {
        size_t n = strlen(domain);
        if (name.size() < n || name.compare(name.size() - n, n, domain) != 0) continue;
        if (name.size() > n && name[name.size() - n - 1] != '.') continue;
        args.replace(host + name.size() - n, n, "ryzonx.xyz");
        // 0.742 has no -a: a Play link joins from the app shell with the ticket and join URL (--app -t <ticket> -j <url>).
        return "--app" + args.substr(6);
    }
    return "";
}

DWORD LaunchRobloxSuspended(const std::string& placeId, const std::string& joinArgs) {
    STARTUPINFOA si = { sizeof(si) };
    PROCESS_INFORMATION pi;

    char exeDir[MAX_PATH];
    GetModuleFileNameA(NULL, exeDir, MAX_PATH);
    char* lastSlash = strrchr(exeDir, '\\');
    if (lastSlash) *(lastSlash + 1) = '\0';

    std::string exePath = std::string(exeDir) + "RobloxPlayerBeta.exe";
                                                             
    std::string commandLine = "\"" + exePath + "\"" + (!joinArgs.empty() ? " " + joinArgs : placeId.empty() ? std::string(" --app")
        : " --app --deeplink \"roblox://experiences/start?placeId=" + placeId + "\"");

    if (!CreateProcessA(NULL, const_cast<char*>(commandLine.c_str()),
        NULL, NULL, FALSE, CREATE_SUSPENDED, NULL, exeDir, &si, &pi)) {
        std::cerr << "Failed to start RobloxPlayerBeta.exe\n";
        return 0;
    }

    CloseHandle(pi.hThread);
    return pi.dwProcessId;
}

                                                                                                                       
                                                  
BOOL CALLBACK BrandWindow(HWND window, LPARAM pid) {
    DWORD owner = 0;
    GetWindowThreadProcessId(window, &owner);
    if (owner != static_cast<DWORD>(pid) || !IsWindowVisible(window)) return TRUE;
    static HICON big = (HICON)LoadImageA(GetModuleHandleA(NULL), MAKEINTRESOURCEA(1), IMAGE_ICON,
        GetSystemMetrics(SM_CXICON), GetSystemMetrics(SM_CYICON), 0);
    static HICON small = (HICON)LoadImageA(GetModuleHandleA(NULL), MAKEINTRESOURCEA(1), IMAGE_ICON,
        GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), 0);
    DWORD_PTR ignored;
    SendMessageTimeoutA(window, WM_SETICON, ICON_BIG, (LPARAM)big, SMTO_ABORTIFHUNG, 200, &ignored);
    SendMessageTimeoutA(window, WM_SETICON, ICON_SMALL, (LPARAM)small, SMTO_ABORTIFHUNG, 200, &ignored);
    return TRUE;
}

void BrandUntilExit(DWORD pid) {
    HANDLE process = OpenProcess(SYNCHRONIZE, FALSE, pid);
    if (!process) return;
    while (WaitForSingleObject(process, 1000) == WAIT_TIMEOUT)
        EnumWindows(BrandWindow, static_cast<LPARAM>(pid));
    CloseHandle(process);
}

                                                                                                                     
                                                                                                                    
                         
void OverlaysOff() {
    char local[MAX_PATH];
    if (!GetEnvironmentVariableA("LOCALAPPDATA", local, MAX_PATH)) return;
    std::string path = std::string(local) + "\\Roblox\\GlobalBasicSettings_13.xml";
    std::ifstream in(path, std::ios::binary);
    if (!in) return;
    std::string text((std::istreambuf_iterator<char>(in)), std::istreambuf_iterator<char>());
    in.close();
    bool changed = false;
    for (const char* name : { "PerformanceStatsVisible", "OnScreenProfilerEnabled" }) {
        const std::string tag = std::string("<bool name=\"") + name + "\">";
        size_t at = text.find(tag + "true</bool>");
        if (at == std::string::npos) continue;
        text.replace(at + tag.size(), 4, "false");
        changed = true;
    }
    if (!changed) return;
    std::ofstream out(path, std::ios::binary | std::ios::trunc);
    out << text;
}

int main(int argc, char** argv) {
    std::string link = argc > 1 ? argv[1] : "";
    std::string placeId = PlaceFromLink(link), joinArgs = SignedInJoinArgs(link);
    // An app launch that carries a ticket (launchmode:app from the site) opens the app signed in as that account.
    if (joinArgs.empty()) {
        std::string appArgs = rz::EngineArgs(link);
        if (appArgs.rfind("--app -t ", 0) == 0) {
            joinArgs = appArgs;
            if (!placeId.empty()) joinArgs += " --deeplink \"roblox://experiences/start?placeId=" + placeId + "\"";
        }
    }
    if (!joinArgs.empty()) std::cout << "Joining from a website Play link" << std::endl;
    else if (placeId.empty()) std::cout << "Opening the app" << std::endl;
    else std::cout << "Joining place " << placeId << std::endl;
    OverlaysOff();
    DWORD pid = LaunchRobloxSuspended(placeId, joinArgs);
    if (pid == 0) return 0;

    printf("Process launched suspended, patching memory...\n");

    PatchPass first = PatchMemory(pid, "roblox.com", "ryzonx.xyz");
    PatchMemory(pid, "ROBLOX_singletonMutex", "ROBLOS_singletonMutex");
    PatchMemory(pid, "ROBLOX_singletonEvent", "ROBLOS_singletonEvent");
    PatchImageHost(pid);
    PatchLog("launch (" + std::string(joinArgs.empty() ? "no ticket" : "with ticket") + "): first pass found " + std::to_string(first.found)
        + ", written " + std::to_string(first.written) + ", failed " + std::to_string(first.failed));

    printf("Initial patch done, resuming and watching for more...\n");

    ResumeProcess(pid);

    FreeConsole();
    // Window branding runs beside the patch loop (this mingw build has no std::thread).
    HANDLE brander = CreateThread(nullptr, 0, [](LPVOID p) -> DWORD { BrandUntilExit((DWORD)(ULONG_PTR)p); return 0; },
        (LPVOID)(ULONG_PTR)pid, 0, nullptr);
    if (brander) CloseHandle(brander);
    PatchWhileRunning(pid, "roblox.com", "ryzonx.xyz");

    return 0;
}