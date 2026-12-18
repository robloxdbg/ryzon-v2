                                                   
                                                                                                                    
                                                                                                       
                                                                    
                                                                                                                             
                                                                                                                                   
                                            
                                                                                                                           
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#define WIN32_LEAN_AND_MEAN
#define _WIN32_WINNT 0x0601
#include <windows.h>
#include <winhttp.h>
#include <wincrypt.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <shellapi.h>
#include <tlhelp32.h>
#include <wintrust.h>
#include <softpub.h>
#include <atomic>
#include <string>
#include <vector>
#include "core.hpp"

#ifndef RYZON_SETUP_URL
#define RYZON_SETUP_URL L"https://setup1.ryzon.wtf/"
#endif
#define APP_NAME L"Ryzon"
#define PROTOCOL L"ryzonx-player"
#define DEFAULT_DOMAIN "ryzonx.xyz"
static bool WriteLauncher(const std::wstring& dir);

                                                                         
struct Config {
    std::wstring setupUrl = RYZON_SETUP_URL;
    std::wstring root, versions, downloads, logPath, self;
    bool headless = false, noLaunch = false, force = false, uninstall = false;
    std::wstring link;
} cfg;

static std::wstring W(const std::string& s) {
    if (s.empty()) return L"";
    int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), nullptr, 0);
    std::wstring w(n, 0);
    MultiByteToWideChar(CP_UTF8, 0, s.data(), (int)s.size(), &w[0], n);
    return w;
}
static std::string U8(const std::wstring& w) {
    if (w.empty()) return "";
    int n = WideCharToMultiByte(CP_UTF8, 0, w.data(), (int)w.size(), nullptr, 0, nullptr, nullptr);
    std::string s(n, 0);
    WideCharToMultiByte(CP_UTF8, 0, w.data(), (int)w.size(), &s[0], n, nullptr, nullptr);
    return s;
}

static void Log(const std::wstring& line) {
    SYSTEMTIME t; GetLocalTime(&t);
    wchar_t stamp[40];
    wsprintfW(stamp, L"%04d-%02d-%02d %02d:%02d:%02d ", t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond);
    std::string text = U8(std::wstring(stamp) + line) + "\r\n";
    HANDLE f = CreateFileW(cfg.logPath.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE) return;
    DWORD w; WriteFile(f, text.data(), (DWORD)text.size(), &w, nullptr);
    CloseHandle(f);
    if (cfg.headless) { HANDLE o = GetStdHandle(STD_OUTPUT_HANDLE); if (o && o != INVALID_HANDLE_VALUE) WriteFile(o, text.data(), (DWORD)text.size(), &w, nullptr); }
}
static std::wstring Num(unsigned long long v) { return std::to_wstring(v); }

static std::wstring EnvVar(const wchar_t* name) {
    wchar_t buf[2048];
    DWORD n = GetEnvironmentVariableW(name, buf, 2048);
    return n > 0 && n < 2048 ? std::wstring(buf, n) : L"";
}

static bool Exists(const std::wstring& p) { return GetFileAttributesW(p.c_str()) != INVALID_FILE_ATTRIBUTES; }

static void MakeDirs(const std::wstring& path) {
    for (size_t i = 3; i < path.size(); i++) if (path[i] == L'\\') CreateDirectoryW(path.substr(0, i).c_str(), nullptr);
    CreateDirectoryW(path.c_str(), nullptr);
}

static void DeleteTree(const std::wstring& dir) {
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW((dir + L"\\*").c_str(), &fd);
    if (h != INVALID_HANDLE_VALUE) {
        do {
            std::wstring n = fd.cFileName;
            if (n == L"." || n == L"..") continue;
            std::wstring full = dir + L"\\" + n;
            if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) {
                if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT)) DeleteTree(full); else RemoveDirectoryW(full.c_str());
            } else { SetFileAttributesW(full.c_str(), FILE_ATTRIBUTE_NORMAL); DeleteFileW(full.c_str()); }
        } while (FindNextFileW(h, &fd));
        FindClose(h);
    }
    RemoveDirectoryW(dir.c_str());
}

                                                                                                                     
struct Progress {
    CRITICAL_SECTION lock;
    std::wstring status = L"Getting the latest version", detail;
    std::atomic<unsigned long long> done{0}, total{1};
    std::atomic<bool> cancel{false};
} prog;

static void SetStatus(const std::wstring& status, const std::wstring& detail = L"") {
    EnterCriticalSection(&prog.lock); prog.status = status; prog.detail = detail; LeaveCriticalSection(&prog.lock);
    Log(status + (detail.empty() ? L"" : L" - " + detail));
}

struct SetupError { std::wstring message; };
static void Fail(const std::wstring& message) { Log(L"ERROR: " + message); throw SetupError{message}; }

                                                                                  
struct HttpResult { bool ok = false; DWORD status = 0, error = 0; };

static std::wstring ErrorText(DWORD e) {
    switch (e) {
        case ERROR_WINHTTP_NAME_NOT_RESOLVED: return L"the server name could not be found (no DNS record)";
        case ERROR_WINHTTP_CANNOT_CONNECT: return L"the connection was refused";
        case ERROR_WINHTTP_TIMEOUT: return L"the connection timed out";
        case ERROR_WINHTTP_CONNECTION_ERROR: return L"the connection was reset";
        case ERROR_WINHTTP_SECURE_FAILURE: return L"the secure connection could not be verified";
        default: return L"error " + Num(e);
    }
}

typedef bool (*Sink)(void* ctx, const BYTE* data, DWORD len);

static HttpResult HttpGet(const std::wstring& url, Sink sink, void* ctx, unsigned long long* length) {
    HttpResult r;
    wchar_t host[256] = {0}, path[2048] = {0};
    URL_COMPONENTS uc = {}; uc.dwStructSize = sizeof(uc);
    uc.lpszHostName = host; uc.dwHostNameLength = 256; uc.lpszUrlPath = path; uc.dwUrlPathLength = 2048;
    if (!WinHttpCrackUrl(url.c_str(), 0, 0, &uc)) { r.error = GetLastError(); return r; }
    HINTERNET ses = WinHttpOpen(L"Ryzon/1.0", 4                                        , WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    if (!ses) ses = WinHttpOpen(L"Ryzon/1.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    if (!ses) { r.error = GetLastError(); return r; }
    DWORD protocols = 0x00000A80 | 0x00002000;                                                    
    if (!WinHttpSetOption(ses, WINHTTP_OPTION_SECURE_PROTOCOLS, &protocols, sizeof(protocols))) { protocols = 0x00000A80; WinHttpSetOption(ses, WINHTTP_OPTION_SECURE_PROTOCOLS, &protocols, sizeof(protocols)); }
    WinHttpSetTimeouts(ses, 15000, 15000, 30000, 60000);
    HINTERNET con = WinHttpConnect(ses, host, uc.nPort, 0);
    HINTERNET req = con ? WinHttpOpenRequest(con, L"GET", path, nullptr, WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, uc.nScheme == INTERNET_SCHEME_HTTPS ? WINHTTP_FLAG_SECURE : 0) : nullptr;
    if (req && WinHttpSendRequest(req, WINHTTP_NO_ADDITIONAL_HEADERS, 0, WINHTTP_NO_REQUEST_DATA, 0, 0, 0) && WinHttpReceiveResponse(req, nullptr)) {
        DWORD status = 0, size = sizeof(status);
        WinHttpQueryHeaders(req, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, WINHTTP_HEADER_NAME_BY_INDEX, &status, &size, WINHTTP_NO_HEADER_INDEX);
        r.status = status;
        if (length) {
            wchar_t len[32]; DWORD ls = sizeof(len);
            *length = WinHttpQueryHeaders(req, WINHTTP_QUERY_CONTENT_LENGTH, WINHTTP_HEADER_NAME_BY_INDEX, len, &ls, WINHTTP_NO_HEADER_INDEX) ? _wcstoui64(len, nullptr, 10) : 0;
        }
        if (status == 200) {
            std::vector<BYTE> buf(1 << 16);
            r.ok = true;
            for (;;) {
                if (prog.cancel) { r.ok = false; r.error = ERROR_CANCELLED; break; }
                DWORD got = 0;
                if (!WinHttpReadData(req, buf.data(), (DWORD)buf.size(), &got)) { r.ok = false; r.error = GetLastError(); break; }
                if (got == 0) break;
                if (!sink(ctx, buf.data(), got)) { r.ok = false; r.error = ERROR_WRITE_FAULT; break; }
            }
        }
    } else r.error = GetLastError();
    if (!r.ok && r.error == 0 && r.status != 0 && r.status != 200) r.error = 0;
    if (req) WinHttpCloseHandle(req);
    if (con) WinHttpCloseHandle(con);
    WinHttpCloseHandle(ses);
    return r;
}

static std::wstring Describe(const HttpResult& r) { return r.status && r.status != 200 ? L"the server answered " + Num(r.status) : ErrorText(r.error); }

struct TextCtx { std::string text; };
static bool TextSink(void* c, const BYTE* d, DWORD n) { auto* t = (TextCtx*)c; if (t->text.size() + n > (4u << 20)) return false; t->text.append((const char*)d, n); return true; }

static std::string GetText(const std::wstring& url, int tries) {
    std::wstring last;
    for (int i = 0; i < tries; i++) {
        TextCtx t; HttpResult r = HttpGet(url, TextSink, &t, nullptr);
        if (r.ok) return t.text;
        last = Describe(r);
        Log(L"GET " + url + L" failed: " + last);
        if (prog.cancel) break;
        if (r.status == 404 || r.status == 403) break;
        if (i + 1 < tries) Sleep(1500 * (i + 1));
    }
    Fail(L"Failed to reach " + url + L" - " + last + L".\nCheck your internet connection and try again.");
    return "";
}

                                                                                   
struct Md5 {
    HCRYPTPROV prov = 0; HCRYPTHASH hash = 0;
    Md5() { if (CryptAcquireContextW(&prov, nullptr, nullptr, PROV_RSA_FULL, CRYPT_VERIFYCONTEXT)) CryptCreateHash(prov, CALG_MD5, 0, 0, &hash); }
    ~Md5() { if (hash) CryptDestroyHash(hash); if (prov) CryptReleaseContext(prov, 0); }
    void Add(const BYTE* d, DWORD n) { if (hash) CryptHashData(hash, d, n, 0); }
    std::string Hex() {
        BYTE b[16]; DWORD n = 16; std::string s;
        if (!hash || !CryptGetHashParam(hash, HP_HASHVAL, b, &n, 0)) return "";
        for (int i = 0; i < 16; i++) { char t[3]; wsprintfA(t, "%02x", b[i]); s += t; }
        return s;
    }
};

static std::string FileMd5(const std::wstring& path) {
    HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
    if (f == INVALID_HANDLE_VALUE) return "";
    Md5 m; std::vector<BYTE> buf(1 << 20); DWORD got;
    while (ReadFile(f, buf.data(), (DWORD)buf.size(), &got, nullptr) && got) m.Add(buf.data(), got);
    CloseHandle(f);
    return m.Hex();
}

struct FileCtx { HANDLE file; Md5* md5; };
static bool FileSink(void* c, const BYTE* d, DWORD n) {
    auto* f = (FileCtx*)c; DWORD w;
    if (!WriteFile(f->file, d, n, &w, nullptr) || w != n) return false;
    f->md5->Add(d, n);
    prog.done += n;
    return true;
}

                                                                                                       
static void Download(const std::wstring& url, const std::wstring& dest, const rz::Package& p) {
    if (Exists(dest) && FileMd5(dest) == p.md5) { prog.done += p.packed; Log(L"cached " + W(p.name)); return; }
    std::wstring last;
    for (int attempt = 1; attempt <= 4; attempt++) {
        unsigned long long before = prog.done;
        HANDLE f = CreateFileW(dest.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
        if (f == INVALID_HANDLE_VALUE) Fail(L"Could not write " + dest + L" (error " + Num(GetLastError()) + L"). Is the disk full?");
        Md5 md5; FileCtx ctx{f, &md5};
        unsigned long long len = 0;
        HttpResult r = HttpGet(url, FileSink, &ctx, &len);
        CloseHandle(f);
        if (r.ok && md5.Hex() == p.md5) return;
        if (prog.cancel) Fail(L"Cancelled.");
        last = r.ok ? L"the download was damaged (checksum mismatch)" : Describe(r);
        Log(L"download " + W(p.name) + L" attempt " + Num(attempt) + L" failed: " + last);
        prog.done = before;
        if (r.status == 404 || r.status == 403) break;
        Sleep(2000 * attempt);
    }
    Fail(L"Failed to download " + url + L" - " + last + L".\nCheck your internet connection and try again.");
}

                                                                         
static void Unzip(const std::wstring& zipPath, const std::wstring& destDir, unsigned long long packedSize) {
    HANDLE f = CreateFileW(zipPath.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (f == INVALID_HANDLE_VALUE) Fail(L"Could not open " + zipPath);
    LARGE_INTEGER sz; GetFileSizeEx(f, &sz);
    HANDLE map = CreateFileMappingW(f, nullptr, PAGE_READONLY, 0, 0, nullptr);
    const BYTE* data = map ? (const BYTE*)MapViewOfFile(map, FILE_MAP_READ, 0, 0, 0) : nullptr;
    if (!data) { if (map) CloseHandle(map); CloseHandle(f); Fail(L"Could not read " + zipPath); }
    std::string err;
    std::vector<rz::ZipEntry> entries;
    bool ok = rz::ZipList(data, (size_t)sz.QuadPart, entries, err);
    std::wstring failure;
    if (!ok) failure = L"The package " + zipPath + L" is damaged (" + W(err) + L").";
    unsigned long long totalUnpacked = 0;
    for (auto& e : entries) totalUnpacked += e.usize;
    for (size_t i = 0; ok && i < entries.size(); i++) {
        const rz::ZipEntry& e = entries[i];
        bool unsafe; std::string name = rz::NormalizeZipName(e.name, unsafe);
        if (unsafe) { ok = false; failure = L"The package contains an unsafe path: " + W(e.name); break; }
        if (name.empty()) continue;
        std::wstring out = destDir + W(name);
        for (auto& ch : out) if (ch == L'/') ch = L'\\';
        if (name.back() == '/') { MakeDirs(out.substr(0, out.size() - 1)); continue; }
        MakeDirs(out.substr(0, out.rfind(L'\\')));
        const BYTE* src = rz::ZipData(data, (size_t)sz.QuadPart, e);
        if (!src) { ok = false; failure = L"The package is damaged near " + W(name); break; }
        HANDLE o = CreateFileW(out.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (o == INVALID_HANDLE_VALUE) { ok = false; failure = L"Could not create " + out + L" (error " + Num(GetLastError()) + L")"; break; }
        uint32_t crc = 0; unsigned long long written = 0;
        double ratio = totalUnpacked ? (double)packedSize / (double)totalUnpacked : 0;
        rz::WriteFn w = [&](const uint8_t* p, size_t n) {
            DWORD got;
            if (!WriteFile(o, p, (DWORD)n, &got, nullptr) || got != n) return false;
            crc = rz::Crc32(crc, p, n); written += n;
            prog.done += (unsigned long long)(n * ratio);
            return true;
        };
        int rc = 0;
        if (e.method == 0) { if (!w(src, e.csize)) rc = -3; }
        else if (e.method == 8) { rz::Inflate inf(src, e.csize, w); rc = inf.Run(); }
        else rc = -4;
        CloseHandle(o);
        if (rc != 0 || written != e.usize || crc != e.crc) {
            ok = false;
            failure = rc == -3 ? L"Could not write " + out + L" (is the disk full?)" : L"The package is damaged at " + W(name) + L" (code " + Num((unsigned)-rc) + L")";
            break;
        }
    }
    UnmapViewOfFile(data); CloseHandle(map); CloseHandle(f);
    if (!ok) Fail(failure);
}

                                                                           
static bool ValidVersion(const std::string& v) {
    if (v.size() != 24 || v.compare(0, 8, "version-") != 0) return false;
    for (size_t i = 8; i < v.size(); i++) if (!isxdigit((unsigned char)v[i])) return false;
    return true;
}

static std::string FetchVersion(int tries) {
    std::string v = GetText(cfg.setupUrl + L"version", tries);
    while (!v.empty() && isspace((unsigned char)v.back())) v.pop_back();
    if (!ValidVersion(v)) Fail(L"The setup server returned an unexpected version (\"" + W(v.substr(0, 40)) + L"\").");
    return v;
}

                                                 
static std::wstring InstalledVersion() {
    WIN32_FIND_DATAW fd; std::wstring best; FILETIME bestTime = {0, 0};
    HANDLE h = FindFirstFileW((cfg.versions + L"\\version-*").c_str(), &fd);
    if (h == INVALID_HANDLE_VALUE) return L"";
    do {
        std::wstring n = fd.cFileName;
        if (!(fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) || n.size() != 24) continue;
        if (!Exists(cfg.versions + L"\\" + n + L"\\.complete")) continue;
        if (best.empty() || CompareFileTime(&fd.ftLastWriteTime, &bestTime) > 0) { best = n; bestTime = fd.ftLastWriteTime; }
    } while (FindNextFileW(h, &fd));
    FindClose(h);
    return best;
}

static bool WebView2Present() {
    const wchar_t* keys[] = { L"SOFTWARE\\WOW6432Node\\Microsoft\\EdgeUpdate\\Clients\\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
                              L"SOFTWARE\\Microsoft\\EdgeUpdate\\Clients\\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}" };
    for (auto k : keys) { HKEY h; if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, k, 0, KEY_READ | KEY_WOW64_64KEY, &h) == ERROR_SUCCESS) { RegCloseKey(h); return true; } }
    HKEY h;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, L"Software\\Microsoft\\EdgeUpdate\\Clients\\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}", 0, KEY_READ, &h) == ERROR_SUCCESS) { RegCloseKey(h); return true; }
    return false;
}

static bool SignedByMicrosoft(const std::wstring& file) {
    WINTRUST_FILE_INFO fi = {}; fi.cbStruct = sizeof(fi); fi.pcwszFilePath = file.c_str();
    WINTRUST_DATA wd = {}; wd.cbStruct = sizeof(wd); wd.dwUIChoice = WTD_UI_NONE; wd.fdwRevocationChecks = WTD_REVOKE_NONE;
    wd.dwUnionChoice = WTD_CHOICE_FILE; wd.pFile = &fi; wd.dwStateAction = WTD_STATEACTION_VERIFY;
    GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    LONG r = WinVerifyTrust(nullptr, &action, &wd);
    wd.dwStateAction = WTD_STATEACTION_CLOSE; WinVerifyTrust(nullptr, &action, &wd);
    return r == 0;
}

static void InstallWebView2(const std::wstring& verDir) {
    if (WebView2Present()) return;
    std::wstring setup = verDir + L"\\WebView2RuntimeInstaller\\MicrosoftEdgeWebview2Setup.exe";
    if (!Exists(setup)) { Log(L"WebView2 installer missing; skipping"); return; }
    if (!SignedByMicrosoft(setup)) { Log(L"WebView2 installer is not signed; skipping"); return; }
    SetStatus(L"Installing components", L"Microsoft Edge WebView2 Runtime");
    std::wstring cmd = L"\"" + setup + L"\" /silent /install";
    STARTUPINFOW si = {sizeof(si)}; PROCESS_INFORMATION pi;
    std::vector<wchar_t> c(cmd.begin(), cmd.end()); c.push_back(0);
    if (CreateProcessW(nullptr, c.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi)) {
        WaitForSingleObject(pi.hProcess, 5 * 60 * 1000);
        CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
    }
}

static void SetReg(HKEY root, const std::wstring& key, const wchar_t* name, const std::wstring& value) {
    HKEY h;
    if (RegCreateKeyExW(root, key.c_str(), 0, nullptr, 0, KEY_WRITE, nullptr, &h, nullptr) != ERROR_SUCCESS) return;
    RegSetValueExW(h, name, 0, REG_SZ, (const BYTE*)value.c_str(), (DWORD)((value.size() + 1) * sizeof(wchar_t)));
    RegCloseKey(h);
}
static void SetRegDword(HKEY root, const std::wstring& key, const wchar_t* name, DWORD v) {
    HKEY h;
    if (RegCreateKeyExW(root, key.c_str(), 0, nullptr, 0, KEY_WRITE, nullptr, &h, nullptr) != ERROR_SUCCESS) return;
    RegSetValueExW(h, name, 0, REG_DWORD, (const BYTE*)&v, sizeof(v));
    RegCloseKey(h);
}

static std::wstring SpecialFolder(int csidl) { wchar_t p[MAX_PATH]; return SUCCEEDED(SHGetFolderPathW(nullptr, csidl, nullptr, 0, p)) ? p : L""; }

static void MakeShortcut(const std::wstring& lnk, const std::wstring& target) {
    IShellLinkW* link = nullptr;
    if (FAILED(CoCreateInstance(CLSID_ShellLink, nullptr, CLSCTX_INPROC_SERVER, IID_IShellLinkW, (void**)&link))) return;
    link->SetPath(target.c_str()); link->SetIconLocation(target.c_str(), 0); link->SetDescription(APP_NAME);
    link->SetWorkingDirectory(cfg.root.c_str());
    IPersistFile* file = nullptr;
    if (SUCCEEDED(link->QueryInterface(IID_IPersistFile, (void**)&file))) { file->Save(lnk.c_str(), TRUE); file->Release(); }
    link->Release();
}

static std::wstring SelfPath() { wchar_t p[MAX_PATH]; DWORD n = GetModuleFileNameW(nullptr, p, MAX_PATH); return std::wstring(p, n); }

static void Register(const std::wstring& version, const std::wstring& verDir) {
                                                                                                   
    std::wstring setup = cfg.root + L"\\RyzonSetup.exe";
    if (_wcsicmp(cfg.self.c_str(), setup.c_str()) != 0) {
        if (!CopyFileW(cfg.self.c_str(), setup.c_str(), FALSE)) Log(L"could not copy the setup exe (" + Num(GetLastError()) + L")");
    }
    if (!Exists(setup)) setup = cfg.self;
    std::wstring proto = L"Software\\Classes\\" PROTOCOL;
    SetReg(HKEY_CURRENT_USER, proto, nullptr, L"URL: Ryzon Protocol");
    SetReg(HKEY_CURRENT_USER, proto, L"URL Protocol", L"");
    SetReg(HKEY_CURRENT_USER, proto + L"\\DefaultIcon", nullptr, L"\"" + setup + L"\",0");
    SetReg(HKEY_CURRENT_USER, proto + L"\\shell\\open\\command", nullptr, L"\"" + setup + L"\" \"%1\"");
    // Play links always go through RyzonSetup.exe (not the version's RyzonLauncher.exe directly): it updates itself, the
    // client and the launcher before starting, so an old install never stays stuck on an old launcher.
    std::wstring arp = L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\RyzonPlayer";
    SetReg(HKEY_CURRENT_USER, arp, L"DisplayName", APP_NAME);
    SetReg(HKEY_CURRENT_USER, arp, L"DisplayVersion", version.substr(8, 8));
    SetReg(HKEY_CURRENT_USER, arp, L"Publisher", APP_NAME);
    SetReg(HKEY_CURRENT_USER, arp, L"InstallLocation", cfg.root);
    SetReg(HKEY_CURRENT_USER, arp, L"DisplayIcon", setup + L",0");
    SetReg(HKEY_CURRENT_USER, arp, L"UninstallString", L"\"" + setup + L"\" -uninstall");
    SetReg(HKEY_CURRENT_USER, arp, L"QuietUninstallString", L"\"" + setup + L"\" -uninstall -quiet");
    SetRegDword(HKEY_CURRENT_USER, arp, L"NoModify", 1);
    SetRegDword(HKEY_CURRENT_USER, arp, L"NoRepair", 1);
    CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    std::wstring programs = SpecialFolder(CSIDL_PROGRAMS), desktop = SpecialFolder(CSIDL_DESKTOPDIRECTORY);
    if (!programs.empty()) MakeShortcut(programs + L"\\Ryzon.lnk", setup);
    if (!desktop.empty()) MakeShortcut(desktop + L"\\Ryzon.lnk", setup);
    CoUninitialize();
    (void)verDir;
}

static void Install() {
    SetStatus(L"Getting the latest version");
    std::string version8 = FetchVersion(4);
    std::wstring version = W(version8);
    std::wstring verDir = cfg.versions + L"\\" + version;
    if (Exists(verDir + L"\\.complete") && !cfg.force) { Log(L"already installed: " + version); Register(version, verDir); return; }

    SetStatus(L"Getting the package list");
    std::vector<rz::Package> packages;
    std::string manifest = GetText(cfg.setupUrl + version + L"-rbxPkgManifest.txt", 4);
    if (!rz::ParseManifest(manifest, packages)) Fail(L"The package list from the setup server is not valid.");

    std::vector<rz::Package> wanted;
    unsigned long long total = 0;
    for (auto& p : packages) {
        bool known; rz::PackageFolder(p.name, known);
        if (!known) { Log(L"skipping unknown package " + W(p.name)); continue; }
        wanted.push_back(p); total += p.packed;
    }
    if (wanted.empty()) Fail(L"The setup server has no packages for this version.");
    prog.total = total * 2; prog.done = 0;                                                             

    MakeDirs(cfg.downloads); MakeDirs(cfg.versions);
    std::wstring staging = verDir + L".part";
    DeleteTree(staging); DeleteTree(verDir);
    MakeDirs(staging);

    for (size_t i = 0; i < wanted.size(); i++) {
        const rz::Package& p = wanted[i];
        std::wstring zip = cfg.downloads + L"\\" + version + L"-" + W(p.name);
        SetStatus(L"Downloading Ryzon", W(p.name));
        Download(cfg.setupUrl + version + L"-" + W(p.name), zip, p);
        SetStatus(L"Installing Ryzon", W(p.name));
        bool known; std::string sub = rz::PackageFolder(p.name, known);
        std::wstring dest = staging + L"\\" + W(sub);
        if (!sub.empty()) MakeDirs(dest.substr(0, dest.size() - 1));
        unsigned long long before = prog.done;
        Unzip(zip, dest, p.packed);
        prog.done = before + p.packed;                                                                       
    }

    if (!Exists(staging + L"\\RobloxPlayerBeta.exe")) Fail(L"The client engine (RobloxPlayerBeta.exe) is missing from the downloaded packages.");
    if (!WriteLauncher(staging)) Fail(L"Could not write the Ryzon launcher into the new version folder.");

    std::string domain = DEFAULT_DOMAIN;                                                                                             
    std::string settings = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Settings>\r\n\t<ContentFolder>content</ContentFolder>\r\n\t<BaseUrl>http://www." + domain + "</BaseUrl>\r\n</Settings>\r\n";
    {
        HANDLE f = CreateFileW((staging + L"\\AppSettings.xml").c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (f == INVALID_HANDLE_VALUE) Fail(L"Could not write AppSettings.xml");
        DWORD w; WriteFile(f, settings.data(), (DWORD)settings.size(), &w, nullptr); CloseHandle(f);
    }
    { HANDLE f = CreateFileW((staging + L"\\.complete").c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr); if (f != INVALID_HANDLE_VALUE) CloseHandle(f); }

    SetStatus(L"Finishing up");
    if (!MoveFileExW(staging.c_str(), verDir.c_str(), MOVEFILE_WRITE_THROUGH)) Fail(L"Could not move the new version into place (error " + Num(GetLastError()) + L").");
    InstallWebView2(verDir);
    Register(version, verDir);

                                                                  
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW((cfg.versions + L"\\*").c_str(), &fd);
    if (h != INVALID_HANDLE_VALUE) {
        do { std::wstring n = fd.cFileName; if (n != L"." && n != L".." && n != version && (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) DeleteTree(cfg.versions + L"\\" + n); } while (FindNextFileW(h, &fd));
        FindClose(h);
    }
    DeleteTree(cfg.downloads);
    Log(L"installed " + version);
}

                                                                                    
                                                                                                                                        
                                                                                                                                       
                                                                                                                     
static bool WriteLauncher(const std::wstring& dir) {
    HRSRC r = FindResourceW(nullptr, MAKEINTRESOURCEW(10), RT_RCDATA);
    HGLOBAL g = r ? LoadResource(nullptr, r) : nullptr;
    const void* p = g ? LockResource(g) : nullptr;
    DWORD n = r ? SizeofResource(nullptr, r) : 0;
    if (!p || !n) { Log(L"the launcher is missing from this installer"); return false; }
    std::wstring path = dir + L"\\RyzonLauncher.exe";
    WIN32_FILE_ATTRIBUTE_DATA info;
    Md5 want; want.Add((const BYTE*)p, n);
    if (GetFileAttributesExW(path.c_str(), GetFileExInfoStandard, &info) && info.nFileSizeLow == n && info.nFileSizeHigh == 0 && FileMd5(path) == want.Hex()) return true;                        
    HANDLE f = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE) { Log(L"could not write " + path + L" (error " + Num(GetLastError()) + L")"); return false; }
    DWORD w = 0; BOOL ok = WriteFile(f, p, n, &w, nullptr); CloseHandle(f);
    return ok && w == n;
}

                                                                                                                           
static void FixBaseUrl(const std::wstring& dir) {
    HANDLE f = CreateFileW((dir + L"\\AppSettings.xml").c_str(), GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (f == INVALID_HANDLE_VALUE) return;
    char buf[2048]; DWORD n = 0;
    if (ReadFile(f, buf, sizeof(buf), &n, nullptr)) {
        std::string s(buf, n); size_t at = s.find("www.ryzon.wtf");
        if (at != std::string::npos) {
            s.replace(at, 13, std::string("www.") + DEFAULT_DOMAIN);
            DWORD w; SetFilePointer(f, 0, nullptr, FILE_BEGIN); WriteFile(f, s.data(), (DWORD)s.size(), &w, nullptr); SetEndOfFile(f);
            Log(L"pointed AppSettings.xml back to ryzonx.xyz");
        }
    }
    CloseHandle(f);
}

static bool LaunchClient(const std::wstring& version, std::wstring* problem) {
    std::wstring dir = cfg.versions + L"\\" + version;
    if (!Exists(dir + L"\\RobloxPlayerBeta.exe")) { *problem = L"RobloxPlayerBeta.exe is missing from " + dir; return false; }
    FixBaseUrl(dir);
    if (!WriteLauncher(dir)) { *problem = L"Could not put the Ryzon launcher in " + dir + L"."; return false; }
    std::wstring cmd = L"\"" + dir + L"\\RyzonLauncher.exe\"";
    if (!cfg.link.empty()) cmd += L" \"" + cfg.link + L"\"";
    Log(L"launch: " + dir + L"\\RyzonLauncher.exe" + (cfg.link.empty() ? L"" : L" (Play link)"));                                   
    STARTUPINFOW si = {sizeof(si)}; PROCESS_INFORMATION pi;
    std::vector<wchar_t> c(cmd.begin(), cmd.end()); c.push_back(0);
    if (!CreateProcessW(nullptr, c.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, dir.c_str(), &si, &pi)) {
        *problem = L"Could not start the Ryzon launcher (error " + Num(GetLastError()) + L").";
        return false;
    }
    CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
    return true;
}

                                                                             
static void Uninstall(bool quiet) {
    CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    SHDeleteKeyW(HKEY_CURRENT_USER, L"Software\\Classes\\" PROTOCOL);
    SHDeleteKeyW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\RyzonPlayer");
    std::wstring programs = SpecialFolder(CSIDL_PROGRAMS), desktop = SpecialFolder(CSIDL_DESKTOPDIRECTORY);
    DeleteFileW((programs + L"\\Ryzon.lnk").c_str()); DeleteFileW((desktop + L"\\Ryzon.lnk").c_str());
    DeleteTree(cfg.versions); DeleteTree(cfg.downloads);
    Log(L"uninstalled");
                                                                                            
    std::wstring cmd = L"cmd.exe /c ping 127.0.0.1 -n 3 >nul & del /f /q \"" + cfg.root + L"\\RyzonSetup.exe\" & rmdir \"" + cfg.root + L"\"";
    STARTUPINFOW si = {sizeof(si)}; PROCESS_INFORMATION pi;
    std::vector<wchar_t> c(cmd.begin(), cmd.end()); c.push_back(0);
    if (CreateProcessW(nullptr, c.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi)) { CloseHandle(pi.hThread); CloseHandle(pi.hProcess); }
    CoUninitialize();
    if (!quiet) MessageBoxW(nullptr, L"Ryzon was uninstalled.", APP_NAME, MB_OK | MB_ICONINFORMATION);
}

                                                                          
                                                                                                                          
                                                                                                              
enum UiState { UI_WORKING, UI_ERROR, UI_DONE };                                                       
static HWND g_wnd;
static volatile UiState g_state = UI_WORKING;
static std::wstring g_error;
static HBITMAP g_mark, g_word; static int g_markW, g_markH, g_wordW, g_wordH;
static HFONT g_btnFont, g_titleFont;
static HANDLE g_worker;
static int g_scale = 100;
static RECT g_cancel;
static bool g_hover = false, g_errorShown = false;
static DWORD g_started = 0;
static bool g_startOnly = false;                                                                                 
static volatile bool g_starting = false;

#define WM_WORK_DONE (WM_APP + 1)
#define WM_SHOW_ERROR (WM_APP + 2)
#define WM_CLIENT_UP (WM_APP + 3)
static int S(int v) { return MulDiv(v, g_scale, 100); }

static const COLORREF C_FOOT = RGB(27, 28, 33), C_LINE = RGB(137, 138, 142), C_BTN = RGB(45, 47, 53), C_BTN_HOT = RGB(62, 64, 71), C_WHITE = RGB(255, 255, 255);
static const int WIN_W = 580, WIN_H = 480, LINE_Y = 386, LINE_H = 4;

                                              
static BOOL CALLBACK FindClientWindow(HWND w, LPARAM found) {
    if (!IsWindowVisible(w)) return TRUE;
    DWORD pid = 0; GetWindowThreadProcessId(w, &pid);
    HANDLE p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!p) return TRUE;
    wchar_t path[MAX_PATH]; DWORD n = MAX_PATH;
    bool engine = QueryFullProcessImageNameW(p, 0, path, &n) && _wcsicmp(PathFindFileNameW(path), L"RobloxPlayerBeta.exe") == 0;
    CloseHandle(p);
    if (!engine) return TRUE;
    *(bool*)found = true;
    return FALSE;
}

static void StartClientFromWindow() {
    g_starting = true;
    std::wstring problem;
    if (!LaunchClient(InstalledVersion(), &problem)) { g_starting = false; throw SetupError{problem}; }
    DWORD start = GetTickCount();
    bool up = false;
    while (!up && !prog.cancel && GetTickCount() - start < 30000) {
        Sleep(200);
        if (GetTickCount() - start > 1500) EnumWindows(FindClientWindow, (LPARAM)&up);
    }
    if (g_wnd) PostMessageW(g_wnd, WM_CLIENT_UP, 0, 0);
}

static DWORD WINAPI Worker(void*) {
    try {
        if (!g_startOnly) Install();
        if (!cfg.noLaunch && (g_startOnly || !cfg.link.empty())) StartClientFromWindow();
        else g_state = UI_DONE;
    }
    catch (SetupError& e) { g_error = e.message; g_state = UI_ERROR; }
    catch (...) { g_error = L"Something unexpected went wrong. See " + cfg.logPath + L" for details."; g_state = UI_ERROR; }
    if (g_wnd) PostMessageW(g_wnd, WM_WORK_DONE, 0, 0);
    return 0;
}

static void StartWorker() {
    g_starting = false; g_state = UI_WORKING; g_errorShown = false; prog.done = 0; prog.total = 1; prog.cancel = false;
    g_worker = CreateThread(nullptr, 0, Worker, nullptr, 0, nullptr);
}

static void Blit(HDC dc, HBITMAP bmp, int bw, int bh, int x, int y, int w, int h) {
    if (!bmp) return;
    HDC mem = CreateCompatibleDC(dc); HGDIOBJ old = SelectObject(mem, bmp);
    SetStretchBltMode(dc, HALFTONE); SetBrushOrgEx(dc, 0, 0, nullptr);
    StretchBlt(dc, x, y, w, h, mem, 0, 0, bw, bh, SRCCOPY);
    SelectObject(mem, old); DeleteDC(mem);
}

static void Fill(HDC dc, int l, int t, int r, int b, COLORREF c) { RECT rc = { l, t, r, b }; HBRUSH br = CreateSolidBrush(c); FillRect(dc, &rc, br); DeleteObject(br); }

static void Paint(HDC dc, RECT client) {
    int w = client.right, h = client.bottom;
    Fill(dc, 0, 0, w, h, RGB(0, 0, 0));
    int ms = S(254);
    Blit(dc, g_mark, g_markW, g_markH, (w - ms) / 2, S(71), ms, ms);

                                                                                             
    int ly = S(LINE_Y), lh = S(LINE_H);
    Fill(dc, 0, ly, w, ly + lh, g_state == UI_DONE ? C_WHITE : C_LINE);
    if (g_state == UI_WORKING) {
        double t = ((GetTickCount() - g_started) % 1600) / 1600.0;
        double e = t < 0.5 ? 2 * t * t : 1 - 2 * (1 - t) * (1 - t);                 
        int sw = S(40), x = (int)(-sw + (w + sw) * e);
        Fill(dc, x < 0 ? 0 : x, ly, x + sw > w ? w : x + sw, ly + lh, C_WHITE);
    }

    if (g_state == UI_WORKING && g_starting) {
        RECT t1 = { 0, S(340), w, S(375) };
        SelectObject(dc, g_titleFont); SetTextColor(dc, C_WHITE); SetBkMode(dc, TRANSPARENT);
        DrawTextW(dc, L"Starting Ryzon...", -1, &t1, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
    }

    if (g_state == UI_DONE && cfg.link.empty()) {
        Fill(dc, 0, S(330), w, ly, RGB(0, 0, 0));
        RECT t1 = { 0, S(334), w, S(364) }, t2 = { 0, S(362), w, S(384) };
        SelectObject(dc, g_titleFont); SetTextColor(dc, C_WHITE); SetBkMode(dc, TRANSPARENT);
        DrawTextW(dc, L"RYZON IS SUCCESSFULLY INSTALLED!", -1, &t1, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
        SelectObject(dc, g_btnFont); SetTextColor(dc, RGB(190, 191, 195));
        DrawTextW(dc, L"Click the 'Play' button on any game to join the action!", -1, &t2, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
    }

             
    Fill(dc, 0, ly + lh, w, h, C_FOOT);
    Blit(dc, g_word, g_wordW, g_wordH, S(33), S(425), S(104), S(22));
    g_cancel = { w - S(29) - S(64), S(418), w - S(29), S(451) };
    Fill(dc, g_cancel.left, g_cancel.top, g_cancel.right, g_cancel.bottom, g_hover ? C_BTN_HOT : C_BTN);
    SelectObject(dc, g_btnFont); SetTextColor(dc, C_WHITE); SetBkMode(dc, TRANSPARENT);
    DrawTextW(dc, g_state == UI_DONE ? L"Close" : L"Cancel", -1, &g_cancel, DT_CENTER | DT_VCENTER | DT_SINGLELINE);
}

static LRESULT CALLBACK WndProc(HWND wnd, UINT msg, WPARAM wp, LPARAM lp) {
    switch (msg) {
    case WM_CREATE: SetTimer(wnd, 1, 16, nullptr); g_started = GetTickCount(); return 0;
    case WM_TIMER: {
        if (g_state == UI_DONE) {
            static DWORD doneAt = 0;
            if (!doneAt) doneAt = GetTickCount();
            DWORD shown = GetTickCount() - doneAt;
            if (shown > (cfg.link.empty() ? 8000u : 900u)) DestroyWindow(wnd);                                                             
        }
        InvalidateRect(wnd, nullptr, FALSE);
        return 0;
    }
    case WM_WORK_DONE: if (g_state == UI_ERROR) PostMessageW(wnd, WM_SHOW_ERROR, 0, 0); return 0;
    case WM_CLIENT_UP: DestroyWindow(wnd); return 0;
    case WM_SHOW_ERROR: {
        if (g_errorShown) return 0;
        g_errorShown = true;
        std::wstring text = g_error + L"\n\nTry again?";
        int r = MessageBoxW(wnd, text.c_str(), APP_NAME, MB_RETRYCANCEL | MB_ICONERROR);
        if (r == IDRETRY) { CloseHandle(g_worker); StartWorker(); } else DestroyWindow(wnd);
        return 0;
    }
    case WM_ERASEBKGND: return 1;
    case WM_PAINT: {
        PAINTSTRUCT ps; HDC dc = BeginPaint(wnd, &ps);
        RECT rc; GetClientRect(wnd, &rc);
        HDC mem = CreateCompatibleDC(dc); HBITMAP bmp = CreateCompatibleBitmap(dc, rc.right, rc.bottom);
        HGDIOBJ old = SelectObject(mem, bmp);
        Paint(mem, rc);
        BitBlt(dc, 0, 0, rc.right, rc.bottom, mem, 0, 0, SRCCOPY);
        SelectObject(mem, old); DeleteObject(bmp); DeleteDC(mem);
        EndPaint(wnd, &ps);
        return 0;
    }
    case WM_NCHITTEST: {
        POINT p = { (short)LOWORD(lp), (short)HIWORD(lp) }; ScreenToClient(wnd, &p);
        return PtInRect(&g_cancel, p) ? HTCLIENT : HTCAPTION;                                        
    }
    case WM_MOUSEMOVE: {
        POINT p = { (short)LOWORD(lp), (short)HIWORD(lp) };
        bool hot = PtInRect(&g_cancel, p) != 0;
        if (hot != g_hover) { g_hover = hot; InvalidateRect(wnd, nullptr, FALSE); }
        TRACKMOUSEEVENT t = { sizeof(t), TME_LEAVE, wnd, 0 }; TrackMouseEvent(&t);
        return 0;
    }
    case WM_MOUSELEAVE: g_hover = false; InvalidateRect(wnd, nullptr, FALSE); return 0;
    case WM_LBUTTONUP: {
        POINT p = { (short)LOWORD(lp), (short)HIWORD(lp) };
        if (PtInRect(&g_cancel, p)) { prog.cancel = true; DestroyWindow(wnd); }
        return 0;
    }
    case WM_CLOSE: prog.cancel = true; DestroyWindow(wnd); return 0;
    case WM_DESTROY: PostQuitMessage(0); return 0;
    }
    return DefWindowProcW(wnd, msg, wp, lp);
}

static int RunWindow(HINSTANCE inst) {
    HDC screen = GetDC(nullptr); g_scale = MulDiv(100, GetDeviceCaps(screen, LOGPIXELSX), 96); ReleaseDC(nullptr, screen);
    BITMAP bm;
    g_mark = (HBITMAP)LoadImageW(inst, MAKEINTRESOURCEW(2), IMAGE_BITMAP, 0, 0, 0);
    if (g_mark && GetObjectW(g_mark, sizeof(bm), &bm)) { g_markW = bm.bmWidth; g_markH = bm.bmHeight; }
    g_word = (HBITMAP)LoadImageW(inst, MAKEINTRESOURCEW(3), IMAGE_BITMAP, 0, 0, 0);
    if (g_word && GetObjectW(g_word, sizeof(bm), &bm)) { g_wordW = bm.bmWidth; g_wordH = bm.bmHeight; }
    g_btnFont = CreateFontW(-S(14), 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH, L"Segoe UI");
    g_titleFont = CreateFontW(-S(24), 0, 0, 0, FW_LIGHT, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH, L"Segoe UI Light");
    WNDCLASSEXW wc = { sizeof(wc) };
    wc.lpfnWndProc = WndProc; wc.hInstance = inst; wc.lpszClassName = L"RyzonSetupWindow"; wc.hCursor = LoadCursor(nullptr, IDC_ARROW);
    wc.hIcon = (HICON)LoadImageW(inst, MAKEINTRESOURCEW(1), IMAGE_ICON, 0, 0, LR_DEFAULTSIZE);
    wc.hIconSm = (HICON)LoadImageW(inst, MAKEINTRESOURCEW(1), IMAGE_ICON, GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), 0);
    RegisterClassExW(&wc);
    int w = S(WIN_W), h = S(WIN_H);
    int x = (GetSystemMetrics(SM_CXSCREEN) - w) / 2, y = (GetSystemMetrics(SM_CYSCREEN) - h) / 2;
    g_wnd = CreateWindowExW(WS_EX_APPWINDOW, wc.lpszClassName, APP_NAME, WS_POPUP | WS_MINIMIZEBOX | WS_SYSMENU, x, y, w, h, nullptr, nullptr, inst, nullptr);
    ShowWindow(g_wnd, SW_SHOW); SetForegroundWindow(g_wnd);
    StartWorker();
    MSG m;
    while (GetMessageW(&m, nullptr, 0, 0) > 0) { TranslateMessage(&m); DispatchMessageW(&m); }
    if (g_worker && WaitForSingleObject(g_worker, 0) == WAIT_TIMEOUT) { prog.cancel = true; WaitForSingleObject(g_worker, 4000); }
    return 0;
}

                                                                                                      
                                                                                                                           
                                                                                                                           
                                                                                                                   
static bool ReplaceInstalledCopy(const std::wstring& from, bool move) {
    std::wstring setup = cfg.root + L"\\RyzonSetup.exe", old = cfg.root + L"\\RyzonSetup.old.exe";
    DeleteFileW(old.c_str());
    if (Exists(setup) && !MoveFileExW(setup.c_str(), old.c_str(), MOVEFILE_REPLACE_EXISTING)) return false;                                                 
    if (move ? MoveFileExW(from.c_str(), setup.c_str(), MOVEFILE_REPLACE_EXISTING) : CopyFileW(from.c_str(), setup.c_str(), FALSE)) return true;
    MoveFileExW(old.c_str(), setup.c_str(), 0);
    return false;
}

static bool SelfUpdate() {                                                                       
    std::wstring setup = cfg.root + L"\\RyzonSetup.exe", fresh = cfg.root + L"\\RyzonSetup.new.exe";
    try {
        std::string manifest = GetText(cfg.setupUrl + W(FetchVersion(1)) + L"-rbxInstallerPkgManifest.txt", 1);
        std::vector<rz::Package> listed;
        if (!rz::ParseManifest(manifest, listed) || listed.size() != 1) { Log(L"self-update: unreadable installer manifest"); return false; }
        std::string mine = FileMd5(cfg.self);
        if (mine.empty()) return false;
        if (mine == listed[0].md5) {
            if (_wcsicmp(cfg.self.c_str(), setup.c_str()) != 0 && Exists(setup) && FileMd5(setup) != mine && !ReplaceInstalledCopy(cfg.self, false))
                Log(L"self-update: could not replace the installed copy");
            return false;
        }
        Log(L"self-update: a different installer is published, downloading it");
                                                                                                       
        Download(cfg.setupUrl + L"RobloxPlayerInstaller.exe", fresh, listed[0]);
        prog.done = 0;
        if (!ReplaceInstalledCopy(fresh, true)) { Log(L"self-update: could not replace the installed copy"); DeleteFileW(fresh.c_str()); return false; }
        SetEnvironmentVariableW(L"RYZON_SETUP_UPDATED", L"1");                                      
        std::wstring cmd = L"\"" + setup + L"\" " + PathGetArgsW(GetCommandLineW());
        std::vector<wchar_t> c(cmd.begin(), cmd.end()); c.push_back(0);
        STARTUPINFOW si = {sizeof(si)}; PROCESS_INFORMATION pi;
        if (!CreateProcessW(nullptr, c.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi)) { Log(L"self-update: could not start the new setup (" + Num(GetLastError()) + L")"); return false; }
        CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
        return true;
    } catch (SetupError& e) { Log(L"self-update skipped: " + e.message); DeleteFileW(fresh.c_str()); prog.done = 0; return false; }
}

                                                                         
static bool StartsWith(const std::wstring& s, const wchar_t* p) { return _wcsnicmp(s.c_str(), p, wcslen(p)) == 0; }

int WINAPI wWinMain(HINSTANCE inst, HINSTANCE, PWSTR, int) {
    InitializeCriticalSection(&prog.lock);
    cfg.self = SelfPath();
    std::wstring local = EnvVar(L"LOCALAPPDATA");
    if (local.empty()) local = SpecialFolder(CSIDL_LOCAL_APPDATA);
    cfg.root = local + L"\\Ryzon"; cfg.versions = cfg.root + L"\\Versions"; cfg.downloads = cfg.root + L"\\Downloads"; cfg.logPath = cfg.root + L"\\setup.log";
    MakeDirs(cfg.root);

    int argc = 0; LPWSTR* argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    bool quiet = false, selfUpdate = true;
    for (int i = 1; i < argc && argv; i++) {
        std::wstring a = argv[i];
        if (a == L"--headless" || a == L"-headless") cfg.headless = true;
        else if (a == L"--no-launch") cfg.noLaunch = true;
        else if (a == L"--force") cfg.force = true;
        else if (a == L"--no-self-update") selfUpdate = false;
        else if (a == L"-uninstall" || a == L"--uninstall") cfg.uninstall = true;
        else if (a == L"-quiet" || a == L"--quiet") quiet = true;
        else if (StartsWith(a, L"--setup-url=")) cfg.setupUrl = a.substr(12);
        else if (a.find(L':') != std::wstring::npos && a.find(L":\\") == std::wstring::npos) cfg.link = a;               
    }
    if (argv) LocalFree(argv);
    std::wstring envUrl = EnvVar(L"RYZON_SETUP_URL"); if (!envUrl.empty()) cfg.setupUrl = envUrl;
    if (!cfg.setupUrl.empty() && cfg.setupUrl.back() != L'/') cfg.setupUrl += L'/';
    if (cfg.headless) { if (!AttachConsole(ATTACH_PARENT_PROCESS)) AllocConsole(); }
    Log(L"ryzon-setup start, setup=" + cfg.setupUrl + (cfg.link.empty() ? L"" : L", Play link"));

    if (cfg.uninstall) { Uninstall(quiet); return 0; }

    if (!EnvVar(L"RYZON_SETUP_UPDATED").empty()) { selfUpdate = false; SetEnvironmentVariableW(L"RYZON_SETUP_UPDATED", nullptr); }
    if (selfUpdate && SelfUpdate()) return 0;

    HANDLE once = CreateMutexW(nullptr, TRUE, L"Local\\RyzonSetupRunning");
    if (once && GetLastError() == ERROR_ALREADY_EXISTS) { Log(L"another setup is already running"); return 0; }

                                                                                                       
    std::wstring installed = InstalledVersion();
    if (!installed.empty() && !cfg.force) {
        bool current = false;
        try { current = (W(FetchVersion(1)) == installed); }
        catch (SetupError&) { current = true; Log(L"server unreachable; starting the installed version " + installed); }
        if (current) {
            std::wstring problem;
            Register(installed, cfg.versions + L"\\" + installed);
            if (cfg.noLaunch) return 0;
            if (!cfg.headless && Exists(cfg.versions + L"\\" + installed + L"\\RobloxPlayerBeta.exe")) { g_startOnly = true; return RunWindow(inst); }
            if (LaunchClient(installed, &problem)) return 0;
            Log(L"installed version is damaged: " + problem);
            cfg.force = true;                   
        }
    }

    if (cfg.headless) {
        try { Install(); Log(L"done"); }
        catch (SetupError& e) { Log(L"FAILED: " + e.message); return 1; }
        std::wstring problem;
        if (!cfg.noLaunch && !cfg.link.empty() && !LaunchClient(InstalledVersion(), &problem)) { Log(L"launch failed: " + problem); return 2; }
        return 0;
    }
    return RunWindow(inst);
}
