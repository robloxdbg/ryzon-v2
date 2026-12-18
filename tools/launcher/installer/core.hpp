                                                                                                                      
                                                                                                                
#pragma once
#include <cstdint>
#include <cstddef>
#include <cstring>
#include <functional>
#include <string>
#include <vector>

namespace rz {

                               
inline uint32_t Crc32(uint32_t crc, const uint8_t* p, size_t n) {
    static uint32_t table[256];
    static bool ready = false;
    if (!ready) {
        for (uint32_t i = 0; i < 256; i++) {
            uint32_t c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        ready = true;
    }
    crc = ~crc;
    while (n--) crc = table[(crc ^ *p++) & 0xFF] ^ (crc >> 8);
    return ~crc;
}

                                                                                
typedef std::function<bool(const uint8_t*, size_t)> WriteFn;

class Inflate {
public:
    Inflate(const uint8_t* in, size_t n, WriteFn w) : in_(in), inLen_(n), write_(w) { obuf_ = new uint8_t[kOut]; }
    ~Inflate() { delete[] obuf_; }
                                                                                                   
    int Run() {
        int last;
        do {
            last = (int)Bits(1);
            int type = (int)Bits(2);
            int err = type == 0 ? Stored() : type == 1 ? Fixed() : type == 2 ? Dynamic() : -2;
            if (err) return err;
            if (eof_) return -1;
        } while (!last);
        if (opos_ > wrote_ && !write_(obuf_ + wrote_, opos_ - wrote_)) return -3;
        wrote_ = opos_;
        return 0;
    }
    size_t Consumed() const { return inPos_; }

private:
    static const size_t kOut = 1 << 20, kWindow = 32768;
    struct Huff { uint16_t count[16]; uint16_t symbol[320]; };

    const uint8_t* in_; size_t inLen_, inPos_ = 0;
    uint32_t bitbuf_ = 0; int bitcnt_ = 0; bool eof_ = false;
    uint8_t* obuf_; size_t opos_ = 0, wrote_ = 0;
    WriteFn write_;

    uint32_t Bits(int need) {
        uint32_t val = bitbuf_;
        while (bitcnt_ < need) {
            if (inPos_ >= inLen_) { eof_ = true; return 0; }
            val |= (uint32_t)in_[inPos_++] << bitcnt_;
            bitcnt_ += 8;
        }
        bitbuf_ = val >> need;
        bitcnt_ -= need;
        return val & ((1u << need) - 1);
    }

    bool Flush() {
                                                                                         
        if (opos_ <= kWindow) return true;
        size_t cut = opos_ - kWindow;
        if (cut > wrote_ && !write_(obuf_ + wrote_, cut - wrote_)) return false;
        memmove(obuf_, obuf_ + cut, kWindow);
        opos_ = kWindow; wrote_ = 0;                                      
        return true;
    }

    int Stored() {
        bitbuf_ = 0; bitcnt_ = 0;
        if (inPos_ + 4 > inLen_) return -1;
        unsigned len = in_[inPos_] | (in_[inPos_ + 1] << 8), nlen = in_[inPos_ + 2] | (in_[inPos_ + 3] << 8);
        inPos_ += 4;
        if (len != (~nlen & 0xFFFF)) return -2;
        if (inPos_ + len > inLen_) return -1;
        size_t left = len;
        while (left) {
            if (opos_ >= kOut - 300 && !Flush()) return -3;
            size_t room = kOut - 300 - opos_, take = left < room ? left : room;
            memcpy(obuf_ + opos_, in_ + inPos_, take);
            opos_ += take; inPos_ += take; left -= take;
        }
        return 0;
    }

    static int Construct(Huff& h, const short* length, int n) {
        int symbol, len, left;
        uint16_t offs[16];
        for (len = 0; len <= 15; len++) h.count[len] = 0;
        for (symbol = 0; symbol < n; symbol++) h.count[length[symbol]]++;
        if (h.count[0] == n) return 0;
        left = 1;
        for (len = 1; len <= 15; len++) { left <<= 1; left -= h.count[len]; if (left < 0) return left; }
        offs[1] = 0;
        for (len = 1; len < 15; len++) offs[len + 1] = offs[len] + h.count[len];
        for (symbol = 0; symbol < n; symbol++) if (length[symbol] != 0) h.symbol[offs[length[symbol]]++] = (uint16_t)symbol;
        return left;
    }

    int Decode(const Huff& h) {
        int code = 0, first = 0, index = 0;
        for (int len = 1; len <= 15; len++) {
            code |= (int)Bits(1);
            int count = h.count[len];
            if (code - count < first) return h.symbol[index + (code - first)];
            index += count; first += count; first <<= 1; code <<= 1;
            if (eof_) return -1;
        }
        return -2;
    }

    int Codes(const Huff& lencode, const Huff& distcode) {
        static const uint16_t lens[29] = {3,4,5,6,7,8,9,10,11,13,15,17,19,23,27,31,35,43,51,59,67,83,99,115,131,163,195,227,258};
        static const uint16_t lext[29] = {0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2,3,3,3,3,4,4,4,4,5,5,5,5,0};
        static const uint16_t dists[30] = {1,2,3,4,5,7,9,13,17,25,33,49,65,97,129,193,257,385,513,769,1025,1537,2049,3073,4097,6145,8193,12289,16385,24577};
        static const uint16_t dext[30] = {0,0,0,0,1,1,2,2,3,3,4,4,5,5,6,6,7,7,8,8,9,9,10,10,11,11,12,12,13,13};
        int symbol;
        do {
            if (opos_ >= kOut - 300 && !Flush()) return -3;
            symbol = Decode(lencode);
            if (symbol < 0) return symbol == -1 ? -1 : -2;
            if (symbol < 256) {
                obuf_[opos_++] = (uint8_t)symbol;
            } else if (symbol > 256) {
                symbol -= 257;
                if (symbol >= 29) return -2;
                unsigned len = lens[symbol] + Bits(lext[symbol]);
                symbol = Decode(distcode);
                if (symbol < 0) return symbol == -1 ? -1 : -2;
                if (symbol >= 30) return -2;
                size_t dist = dists[symbol] + Bits(dext[symbol]);
                if (dist > opos_) return -2;
                while (len--) { obuf_[opos_] = obuf_[opos_ - dist]; opos_++; }
            }
            if (eof_) return -1;
        } while (symbol != 256);
        return 0;
    }

    int Fixed() {
        static bool built = false;
        static Huff lencode, distcode;
        if (!built) {
            short lengths[320];
            int symbol;
            for (symbol = 0; symbol < 144; symbol++) lengths[symbol] = 8;
            for (; symbol < 256; symbol++) lengths[symbol] = 9;
            for (; symbol < 280; symbol++) lengths[symbol] = 7;
            for (; symbol < 288; symbol++) lengths[symbol] = 8;
            Construct(lencode, lengths, 288);
            for (symbol = 0; symbol < 30; symbol++) lengths[symbol] = 5;
            Construct(distcode, lengths, 30);
            built = true;
        }
        return Codes(lencode, distcode);
    }

    int Dynamic() {
        static const short order[19] = {16,17,18,0,8,7,9,6,10,5,11,4,12,3,13,2,14,1,15};
        short lengths[320];
        Huff lencode, distcode;
        int nlen = (int)Bits(5) + 257, ndist = (int)Bits(5) + 1, ncode = (int)Bits(4) + 4;
        if (eof_) return -1;
        if (nlen > 286 || ndist > 30) return -2;
        int index;
        for (index = 0; index < ncode; index++) lengths[order[index]] = (short)Bits(3);
        for (; index < 19; index++) lengths[order[index]] = 0;
        if (Construct(lencode, lengths, 19) != 0) return -2;
        index = 0;
        while (index < nlen + ndist) {
            int symbol = Decode(lencode);
            if (symbol < 0) return symbol == -1 ? -1 : -2;
            if (symbol < 16) lengths[index++] = (short)symbol;
            else {
                int len = 0, rep;
                if (symbol == 16) { if (index == 0) return -2; len = lengths[index - 1]; rep = 3 + (int)Bits(2); }
                else if (symbol == 17) rep = 3 + (int)Bits(3);
                else rep = 11 + (int)Bits(7);
                if (index + rep > nlen + ndist) return -2;
                while (rep--) lengths[index++] = (short)len;
            }
            if (eof_) return -1;
        }
        if (lengths[256] == 0) return -2;
        int err = Construct(lencode, lengths, nlen);
        if (err && (err < 0 || nlen != lencode.count[0] + lencode.count[1])) return -2;
        err = Construct(distcode, lengths + nlen, ndist);
        if (err && (err < 0 || ndist != distcode.count[0] + distcode.count[1])) return -2;
        return Codes(lencode, distcode);
    }
};

                                                                                           
struct ZipEntry { std::string name; uint16_t method; uint32_t crc, csize, usize, localOffset; };

inline uint32_t U16(const uint8_t* p) { return p[0] | (p[1] << 8); }
inline uint32_t U32(const uint8_t* p) { return p[0] | (p[1] << 8) | (p[2] << 16) | ((uint32_t)p[3] << 24); }

inline bool ZipList(const uint8_t* d, size_t n, std::vector<ZipEntry>& out, std::string& err) {
    if (n < 22) { err = "not a zip file"; return false; }
    size_t from = n - 22, stop = n > 65557 ? n - 65557 : 0, eocd = (size_t)-1;
    for (size_t i = from + 1; i-- > stop;) if (U32(d + i) == 0x06054b50) { eocd = i; break; }
    if (eocd == (size_t)-1) { err = "zip end record not found"; return false; }
    unsigned count = U16(d + eocd + 10);
    uint32_t cdSize = U32(d + eocd + 12), cdOff = U32(d + eocd + 16);
    if (count == 0xFFFF || cdSize == 0xFFFFFFFFu || cdOff == 0xFFFFFFFFu) { err = "zip64 is not supported"; return false; }
    if ((size_t)cdOff + cdSize > n) { err = "zip directory is outside the file"; return false; }
    size_t p = cdOff;
    for (unsigned i = 0; i < count; i++) {
        if (p + 46 > n || U32(d + p) != 0x02014b50) { err = "bad zip directory entry"; return false; }
        ZipEntry e;
        unsigned flags = U16(d + p + 8);
        e.method = (uint16_t)U16(d + p + 10); e.crc = U32(d + p + 16); e.csize = U32(d + p + 20); e.usize = U32(d + p + 24);
        unsigned nameLen = U16(d + p + 28), extraLen = U16(d + p + 30), commentLen = U16(d + p + 32);
        e.localOffset = U32(d + p + 42);
        if (p + 46 + nameLen > n) { err = "bad zip entry name"; return false; }
        e.name.assign((const char*)d + p + 46, nameLen);
        if (flags & 1) { err = "encrypted zip entries are not supported"; return false; }
        if (e.csize == 0xFFFFFFFFu || e.usize == 0xFFFFFFFFu || e.localOffset == 0xFFFFFFFFu) { err = "zip64 is not supported"; return false; }
        out.push_back(e);
        p += 46 + nameLen + extraLen + commentLen;
    }
    return true;
}

                                                                                   
inline const uint8_t* ZipData(const uint8_t* d, size_t n, const ZipEntry& e) {
    size_t p = e.localOffset;
    if (p + 30 > n || U32(d + p) != 0x04034b50) return nullptr;
    size_t start = p + 30 + U16(d + p + 26) + U16(d + p + 28);
    if (start + e.csize > n) return nullptr;
    return d + start;
}

                                                                                                                                              
                                                                                                                                    
inline std::string NormalizeZipName(const std::string& raw, bool& unsafe) {
    unsafe = false;
    std::string name;
    for (char c : raw) name += c == '\\' ? '/' : c;
    size_t lead = 0;
    while (lead < name.size() && name[lead] == '/') lead++;
    name.erase(0, lead);
    if (name.empty()) return "";
    if (name.find(':') != std::string::npos) { unsafe = true; return ""; }
    size_t i = 0;
    while (i <= name.size()) {
        size_t j = name.find('/', i);
        if (j == std::string::npos) j = name.size();
        std::string part = name.substr(i, j - i);
        if (part == ".." || part == ".") { unsafe = true; return ""; }
        i = j + 1;
    }
    return name;
}

                                                                                                                                 
struct Package { std::string name, md5; uint64_t packed = 0, unpacked = 0; };

inline bool ParseManifest(const std::string& text, std::vector<Package>& out) {
    std::vector<std::string> lines;
    size_t i = 0;
    while (i < text.size()) {
        size_t j = text.find('\n', i);
        if (j == std::string::npos) j = text.size();
        std::string line = text.substr(i, j - i);
        while (!line.empty() && (line.back() == '\r' || line.back() == ' ')) line.pop_back();
        if (!line.empty()) lines.push_back(line);
        i = j + 1;
    }
    if (lines.empty() || lines[0] != "v0") return false;
    if ((lines.size() - 1) % 4 != 0) return false;
    for (size_t k = 1; k + 3 < lines.size() + 0; k += 4) {
        Package p;
        p.name = lines[k]; p.md5 = lines[k + 1];
        p.packed = strtoull(lines[k + 2].c_str(), nullptr, 10); p.unpacked = strtoull(lines[k + 3].c_str(), nullptr, 10);
        if (p.name.empty() || p.md5.size() != 32 || p.packed == 0) return false;
        for (char& c : p.md5) c = (char)tolower((unsigned char)c);
        out.push_back(p);
    }
    return !out.empty();
}

                                                                                                           
inline const char* PackageFolder(const std::string& name, bool& known) {
    static const struct { const char* zip; const char* dir; } map[] = {
        {"RobloxApp.zip", ""}, {"content-avatar.zip", "content\\avatar\\"}, {"content-configs.zip", "content\\configs\\"},
        {"content-fonts.zip", "content\\fonts\\"}, {"content-sky.zip", "content\\sky\\"}, {"content-sounds.zip", "content\\sounds\\"},
        {"content-textures2.zip", "content\\textures\\"}, {"content-models.zip", "content\\models\\"},
        {"content-textures3.zip", "PlatformContent\\pc\\textures\\"}, {"content-terrain.zip", "PlatformContent\\pc\\terrain\\"},
        {"content-platform-fonts.zip", "PlatformContent\\pc\\fonts\\"},
        {"content-platform-dictionaries.zip", "PlatformContent\\pc\\shared_compression_dictionaries\\"},
        {"extracontent-luapackages.zip", "ExtraContent\\LuaPackages\\"}, {"extracontent-translations.zip", "ExtraContent\\translations\\"},
        {"extracontent-models.zip", "ExtraContent\\models\\"}, {"extracontent-textures.zip", "ExtraContent\\textures\\"},
        {"extracontent-places.zip", "ExtraContent\\places\\"}, {"shaders.zip", "shaders\\"}, {"ssl.zip", "ssl\\"},
        {"redist.zip", ""}, {"WebView2.zip", ""}, {"WebView2RuntimeInstaller.zip", "WebView2RuntimeInstaller\\"},
        {"RyzonShim.zip", ""},
    };
    for (auto& m : map) if (name == m.zip) { known = true; return m.dir; }
    known = false;
    return "";
}

                                                                  
inline std::string UrlDecode(const std::string& s) {
    std::string r;
    for (size_t i = 0; i < s.size(); i++) {
        if (s[i] == '%' && i + 2 < s.size() && isxdigit((unsigned char)s[i + 1]) && isxdigit((unsigned char)s[i + 2])) {
            r += (char)strtol(s.substr(i + 1, 2).c_str(), nullptr, 16); i += 2;
        } else if (s[i] == '+') r += ' ';
        else r += s[i];
    }
    return r;
}

                                                                                                                     
inline bool CleanValue(const std::string& v) {
    if (v.empty() || v.size() > 4096) return false;
    for (unsigned char c : v) if (!(isalnum(c) || strchr("-_.:/?=&%~", c))) return false;
    return true;
}

                                                                                                                                      
                                                                                                                                                          
                                                                                                             
inline std::string EngineArgs(const std::string& link) {
    size_t colon = link.find(':');
    if (colon == std::string::npos) return "--app";
    std::string body = link.substr(colon + 1);
    size_t at = body.find("placeId=");
    if (at == std::string::npos) at = body.find("placeId%3D");
    if (body.find("launchmode") == std::string::npos && at != std::string::npos) {
        at += body[at + 7] == '=' ? 8 : 10;
        std::string id;
        while (at < body.size() && isdigit((unsigned char)body[at]) && id.size() < 18) id += body[at++];
        // 0.742 has no -a option; a deep link is handed to the app with --deeplink (RobloxPlayerBeta's own option list)
        if (!id.empty()) return "--app --deeplink \"roblox://experiences/start?placeId=" + id + "\"";
        return "--app";
    }
    std::string mode = "app", ticket, joinUrl, tracker, rloc, gloc, launchTime, exp;
    size_t i = 0;
    while (i <= body.size()) {
        size_t j = body.find('+', i);
        if (j == std::string::npos) j = body.size();
        std::string tok = body.substr(i, j - i);
        size_t c = tok.find(':');
        if (c != std::string::npos) {
            std::string key = tok.substr(0, c), val = tok.substr(c + 1);
            for (char& ch : key) ch = (char)tolower((unsigned char)ch);
            if (key == "launchmode") mode = val;
            else if (key == "gameinfo") ticket = val;
            else if (key == "placelauncherurl") joinUrl = val;
            else if (key == "browsertrackerid") tracker = val;
            else if (key == "robloxlocale") rloc = val;
            else if (key == "gamelocale") gloc = val;
            else if (key == "launchtime") launchTime = val;
            else if (key == "launchexp") exp = val;
        }
        i = j + 1;
    }
    // A link with a ticket and a join URL is a Play click, even when Roblox's page sent it as launchmode:app (the
    // desktop-app opt-in it may remember from before): Ryzon joins straight into the game.
    if (mode != "play" && !ticket.empty() && !joinUrl.empty()) mode = "play";
    std::string args = mode == "play" ? "--play" : "--app";
    // The ticket goes to the app too: without -t the player starts signed out, the app shows its WebView sign-in
    // (a white window, or an authentication error) and nothing loads.
    if (!ticket.empty() && CleanValue(ticket)) args += " -t " + ticket;
    if (mode == "play" && !joinUrl.empty()) { std::string u = UrlDecode(joinUrl); if (CleanValue(u)) args += " -j \"" + u + "\""; }
    if (!tracker.empty() && CleanValue(tracker)) args += " -b " + tracker;
    if (!launchTime.empty() && CleanValue(launchTime)) args += " --launchtime=" + launchTime;
    if (!rloc.empty() && CleanValue(rloc)) args += " --rloc " + rloc;
    if (!gloc.empty() && CleanValue(gloc)) args += " --gloc " + gloc;
    // LaunchExp InApp / PreferInApp asks the player to open the desktop app and join from inside it; Ryzon has no in-app
    // join, so a play launch always goes straight into the game.
    bool inApp = exp.find("InApp") != std::string::npos;
    if (!exp.empty() && CleanValue(exp) && !(mode == "play" && inApp)) args += " --launchexp " + exp;
    return args;
}

}                 
