// studio_rcc.dll: turns a Roblox Studio 0.742 play-test server (RobloxStudioBeta.exe -task StartServer) into a game
// server that replicates client scripts the way RCC does, so players' clients (which have no Luau compiler) run them.
//
// Approach from local_rcc_modern (ratemyavatar/newrepo, itself after local_rcc): two Studio stubs are replaced.
//  1. LuaVM::compile(source, target, options) is a stub returning "" in Studio. It jumps to studio_rcc_compile, which
//     produces exactly what RyzonRCC sends: Luau 0.742 compile, opcodes x227, the client's integrity signature
//     (tools/luauc/signer), then the RSB1 container (zstd frame, XXH32-keyed XOR).
//  2. The NetworkSchema picks ProtectedStringSource for script sources because a predicate is a `xor al,al; ret`
//     stub in Studio; the call becomes `mov al,1`, so the schema uses RCC's ProtectedStringBytecode.
// Patches apply only when the PE timestamp, image size and every original byte match the profile below.
#include <windows.h>

#include <cstdarg>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <memory>
#include <span>
#include <string>
#include <vector>

#include "Luau/BytecodeBuilder.h"
#include "Luau/BytecodeUtils.h"
#include "Luau/Common.h"
#include "Luau/Compiler.h"
#include "signer.h"

LUAU_FASTFLAGVARIABLE(LuauCostModel)

namespace {
FILE* g_log = nullptr;
CRITICAL_SECTION g_log_lock;

void log(const char* fmt, ...) {
    if (!g_log) return;
    EnterCriticalSection(&g_log_lock);
    SYSTEMTIME t;
    GetLocalTime(&t);
    fprintf(g_log, "%02d:%02d:%02d.%03d ", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds);
    va_list ap;
    va_start(ap, fmt);
    vfprintf(g_log, fmt, ap);
    va_end(ap);
    fputc('\n', g_log);
    fflush(g_log);
    LeaveCriticalSection(&g_log_lock);
}

// ---- profile: RobloxStudioBeta 0.742.0.7421053 (Ryzonx build version-caac3141bcf4431f) ----
struct Site { const char* name; uint64_t va; const uint8_t* original; size_t size; };
constexpr uint32_t kTimestamp = 0xf28a68c4, kSizeOfImage = 0x0e018000;
constexpr uint64_t kImageBase = 0x140000000;
// xor eax,eax; mov qword [rcx+18h],0Fh; mov [rcx],rax; mov [rcx+10h],rax; mov [rcx],al; mov rax,rcx; ret
constexpr uint8_t kCompileStub[] = {0x33, 0xc0, 0x48, 0xc7, 0x41, 0x18, 0x0f, 0x00, 0x00, 0x00, 0x48, 0x89,
                                    0x01, 0x48, 0x89, 0x41, 0x10, 0x88, 0x01, 0x48, 0x8b, 0xc1, 0xc3};
// call 0x1407df660 (xor al,al; ret); test al,al; mov byte [rsp+71h],2Fh; jne +1a; mov byte [rsp+71h],6
constexpr uint8_t kSchemaCall[] = {0xe8, 0x64, 0x9a, 0x92, 0xfa, 0x84, 0xc0, 0xc6, 0x44, 0x24,
                                   0x71, 0x2f, 0x75, 0x1a, 0xc6, 0x44, 0x24, 0x71, 0x06};
constexpr Site kCompile{"LuaVM::compile", 0x1429a7520, kCompileStub, sizeof kCompileStub};
constexpr Site kSchema{"NetworkSchema ProtectedString format predicate", 0x145eb5bf7, kSchemaCall, sizeof kSchemaCall};

// ---- client bytecode, as RyzonRCC builds it (tools/luauc/ryzon-luauc.cpp + World/LuauCompiler.cs WrapRsb1) ----
struct ClientEncoder : Luau::BytecodeEncoder {
    void encode(uint32_t* data, size_t count) override {
        for (size_t i = 0; i < count;) {
            uint8_t op = uint8_t(data[i] & 0xff);
            int len = Luau::getOpLength(LuauOpcode(op));
            data[i] = (data[i] & ~0xffu) | uint8_t(op * 227);
            i += len;
        }
    }
};

std::unique_ptr<Testing::Signer> g_signer;

uint32_t rotl(uint32_t x, int r) { return (x << r) | (x >> (32 - r)); }

uint32_t xxh32(const uint8_t* p, size_t len, uint32_t seed) {
    const uint32_t P1 = 2654435761u, P2 = 2246822519u, P3 = 3266489917u, P4 = 668265263u, P5 = 374761393u;
    const uint8_t* end = p + len;
    uint32_t h;
    auto rd = [](const uint8_t* q) { uint32_t v; std::memcpy(&v, q, 4); return v; };
    if (len >= 16) {
        uint32_t v1 = seed + P1 + P2, v2 = seed + P2, v3 = seed, v4 = seed - P1;
        const uint8_t* limit = end - 16;
        do {
            v1 = rotl(v1 + rd(p) * P2, 13) * P1; p += 4;
            v2 = rotl(v2 + rd(p) * P2, 13) * P1; p += 4;
            v3 = rotl(v3 + rd(p) * P2, 13) * P1; p += 4;
            v4 = rotl(v4 + rd(p) * P2, 13) * P1; p += 4;
        } while (p <= limit);
        h = rotl(v1, 1) + rotl(v2, 7) + rotl(v3, 12) + rotl(v4, 18);
    } else {
        h = seed + P5;
    }
    h += uint32_t(len);
    while (p + 4 <= end) { h = rotl(h + rd(p) * P3, 17) * P4; p += 4; }
    while (p < end) { h = rotl(h + (*p) * P5, 11) * P1; p++; }
    h ^= h >> 15; h *= P2; h ^= h >> 13; h *= P3; h ^= h >> 16;
    return h;
}

// A zstd frame of raw (stored) blocks: valid for any zstd decoder, no compressor needed.
void zstd_raw_frame(std::vector<uint8_t>& out, const uint8_t* data, size_t n) {
    const uint8_t magic[4] = {0x28, 0xb5, 0x2f, 0xfd};
    out.insert(out.end(), magic, magic + 4);
    out.push_back(0xe0); // frame header: Frame_Content_Size 8 bytes, Single_Segment
    for (int i = 0; i < 8; i++) out.push_back(uint8_t(uint64_t(n) >> (8 * i)));
    size_t pos = 0;
    do {
        size_t chunk = std::min<size_t>(n - pos, 128 * 1024);
        bool last = pos + chunk >= n;
        uint32_t hdr = (last ? 1u : 0u) | (0u << 1) | uint32_t(chunk << 3); // Raw_Block
        out.push_back(uint8_t(hdr)); out.push_back(uint8_t(hdr >> 8)); out.push_back(uint8_t(hdr >> 16));
        out.insert(out.end(), data + pos, data + pos + chunk);
        pos += chunk;
    } while (pos < n);
}

std::string rsb1(const std::vector<uint8_t>& signedBytecode) {
    std::vector<uint8_t> buf = {'R', 'S', 'B', '1', 0, 0, 0, 0};
    uint32_t size = uint32_t(signedBytecode.size());
    std::memcpy(&buf[4], &size, 4);
    zstd_raw_frame(buf, signedBytecode.data(), signedBytecode.size());
    uint32_t h = xxh32(buf.data(), buf.size(), 42);
    uint8_t key[4];
    std::memcpy(key, &h, 4);
    for (size_t i = 0; i < buf.size(); i++) buf[i] ^= uint8_t(key[i & 3] + i * 41);
    return std::string(reinterpret_cast<char*>(buf.data()), buf.size());
}

std::string compile_client(const std::string& source, std::string& error) {
    Luau::CompileOptions o;
    o.optimizationLevel = 1;
    o.debugLevel = 1;
    o.typeInfoLevel = 0;
    o.coverageLevel = 0;
    static const char* mutableGlobals[] = {"game", "Game", "workspace", "Workspace", "script", "shared", "plugin", "_G", nullptr};
    o.mutableGlobals = mutableGlobals;
    o.vectorLib = "Vector3";
    o.vectorCtor = "new";
    o.vectorType = "Vector3";
    ClientEncoder enc;
    std::string bc = Luau::compile(source, o, {}, &enc);
    if (bc.empty() || bc[0] == 0) { error = bc.empty() ? "empty output" : bc.substr(1); return bc; }
    std::vector<uint8_t> s = g_signer->Sign(std::span<const uint8_t>(reinterpret_cast<const uint8_t*>(bc.data()), bc.size()));
    return rsb1(s);
}

// ---- Studio's std::string (MSVC x64 layout) ----
struct MsvcString {
    union { char buf[16]; char* ptr; };
    size_t size;
    size_t cap;
    const char* data() const { return cap >= 16 ? ptr : buf; }
};
static_assert(sizeof(MsvcString) == 32, "MSVC std::string is 32 bytes");

using AllocFn = void* (*)(size_t);
AllocFn g_rbx_allocate = nullptr;

MsvcString* make_string(MsvcString* out, const std::string& s) {
    out->size = s.size();
    if (s.size() < 16) {
        std::memset(out->buf, 0, 16);
        std::memcpy(out->buf, s.data(), s.size());
        out->cap = 15;
    } else {
        out->ptr = static_cast<char*>(g_rbx_allocate(s.size() + 1));
        std::memcpy(out->ptr, s.data(), s.size());
        out->ptr[s.size()] = 0;
        out->cap = s.size();
    }
    return out;
}
} // namespace

// Replacement for LuaVM::compile(const std::string& source, int target, int options); the result comes back through
// the hidden return pointer in rcx, as MSVC does.
extern "C" MsvcString* studio_rcc_compile(MsvcString* out, const MsvcString* source, int target, int options) {
    std::string src(source->data(), source->size), error;
    std::string result;
    try { result = compile_client(src, error); }
    catch (const std::exception& e) { error = e.what(); result = std::string(1, '\0') + error; }
    if (!error.empty()) log("compile error (target %d, %zu bytes): %s", target, src.size(), error.c_str());
    else log("compiled target %d options %d: source %zu -> rsb1 %zu", target, options, src.size(), result.size());
    return make_string(out, result);
}

namespace {
bool write_code(uint64_t addr, const void* bytes, size_t n) {
    DWORD old;
    if (!VirtualProtect(reinterpret_cast<void*>(addr), n, PAGE_EXECUTE_READWRITE, &old)) return false;
    std::memcpy(reinterpret_cast<void*>(addr), bytes, n);
    VirtualProtect(reinterpret_cast<void*>(addr), n, old, &old);
    FlushInstructionCache(GetCurrentProcess(), reinterpret_cast<void*>(addr), n);
    return true;
}

void apply(HMODULE self) {
    HMODULE exe = GetModuleHandleW(nullptr);
    auto* nt = reinterpret_cast<IMAGE_NT_HEADERS64*>(reinterpret_cast<uint8_t*>(exe) + reinterpret_cast<IMAGE_DOS_HEADER*>(exe)->e_lfanew);
    uint32_t ts = nt->FileHeader.TimeDateStamp, soi = nt->OptionalHeader.SizeOfImage;
    log("host %p timestamp %08x size %08x", exe, ts, soi);
    if (ts != kTimestamp || soi != kSizeOfImage) return log("unsupported Studio build; nothing patched");
    uint64_t slide = reinterpret_cast<uint64_t>(exe) - kImageBase;
    for (const Site* s : {&kCompile, &kSchema})
        if (std::memcmp(reinterpret_cast<void*>(s->va + slide), s->original, s->size) != 0)
            return log("bytes at %s differ; nothing patched", s->name);
    g_rbx_allocate = reinterpret_cast<AllocFn>(GetProcAddress(exe, "rbxAllocate"));
    if (!g_rbx_allocate) return log("rbxAllocate export missing; nothing patched");

    wchar_t dll[MAX_PATH];
    GetModuleFileNameW(self, dll, MAX_PATH);
    auto tables = std::filesystem::path(dll).parent_path() / "signer" / "tables";
    try { g_signer = std::make_unique<Testing::Signer>(tables); }
    catch (const std::exception& e) { return log("signer tables at %ls: %s; nothing patched", tables.c_str(), e.what()); }

    uint8_t jmp[14] = {0xff, 0x25, 0, 0, 0, 0}; // jmp qword [rip+0]; dq studio_rcc_compile
    uint64_t target = reinterpret_cast<uint64_t>(&studio_rcc_compile);
    std::memcpy(jmp + 6, &target, 8);
    if (!write_code(kCompile.va + slide, jmp, sizeof jmp)) return log("failed to patch %s", kCompile.name);
    const uint8_t movAl1[5] = {0xb0, 0x01, 0x90, 0x90, 0x90};
    if (!write_code(kSchema.va + slide, movAl1, sizeof movAl1)) return log("failed to patch %s", kSchema.name);
    log("patched: LuaVM::compile -> signed client bytecode; ProtectedString replicates as bytecode");
}
} // namespace

BOOL WINAPI DllMain(HINSTANCE self, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        InitializeCriticalSection(&g_log_lock);
        char path[MAX_PATH];
        DWORD n = GetEnvironmentVariableA("STUDIO_RCC_LOG", path, sizeof path);
        if (n == 0 || n >= sizeof path) std::strcpy(path, "studio_rcc.log");
        g_log = std::fopen(path, "a");
        log("studio_rcc loaded");
        apply(self);
    }
    return TRUE;
}
