#!/usr/bin/env python3
"""Ryzon thumbnail shim for the Roblox 0.742 app. Sits behind Caddy so it survives website deploys.

1. POST thumbnails batch (Roblox user agents only): asks the API as usual, then rewrites every imageUrl to the address shape
   the app accepts: https://t0.<domain>/thumbs/x<base64url(path?query)>/<w>/<h>/<Type>/Png/<filter>
2. GET /thumbs/x<key>/<w>/<h>/<Type>/<Format>/<filter>: decodes the key and serves the original image from the API.
"""
import base64, gzip, zlib, http.server, json, re, socketserver, sys, urllib.request, urllib.error

API = "http://127.0.0.1:12001"
PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 12002
PREFIXES = ("/thumbs/", "/group-images/", "/game-media/", "/uploaded-assets/", "/images/", "/cdn/", "/landing-assets/")
XPATH = re.compile(r"^/thumbs/x([A-Za-z0-9_-]{4,600})/\d+/\d+/[A-Za-z0-9]+/[A-Za-z]+/[A-Za-z]+$")


def base_domain(host):
    host = host.split(":")[0].lower()
    host = re.sub(r"^(www|thumbnails|t\d+|c\d+)\.", "", host)
    return host


# Studio 0.742 only loads rbxthumb results from its trusted image hosts; build_studio.py patches img.youtube.com into
# imgs.<domain> (same length), so Studio gets that host. The player keeps t0.<domain>.
def image_host(ua):
    # The Windows player trusts imgs.<domain> too once RyzonLauncher rewrites its img.youtube.com entry; t0 never passed
    # its trust check. Mac players keep t0.
    return "imgs" if "RobloxStudio" in ua or "WinInet" in ua else "t0"


def is_app(ua):
    return "Roblox/" in ua or "RobloxApp" in ua


def cdn_style(url, typ, size, circular, domain, host="t0"):
    if url.startswith("/"):
        url = "https://www." + domain + url
    m = re.match(r"^https?://([^/]+)(/[^?#]*)(\?[^#]*)?", url)
    if not m or "/thumbs/x" in m.group(2) or not m.group(2).startswith(PREFIXES):
        return None
    path_query = m.group(2) + (m.group(3) or "")
    w, h = 150, 150
    mm = re.match(r"^(\d+)x(\d+)$", size or "")
    if mm:
        w, h = int(mm.group(1)), int(mm.group(2))
    kind = "AvatarHeadshot" if typ == "AvatarHeadShot" else ("Image" if not typ else re.sub(r"[^A-Za-z0-9]", "", typ))
    key = base64.urlsafe_b64encode(path_query.encode()).decode().rstrip("=")
    d = re.sub(r"^(www|t\d+)\.", "", m.group(1))
    return f"https://{host}.{d}/thumbs/x{key}/{w}/{h}/{kind}/Png/{'isCircular' if circular else 'noFilter'}"


class H(http.server.BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *a):
        pass

    def reply(self, code, body=b"", ctype="application/octet-stream", extra=None):
        self.send_response(code)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(body)))
        for k, v in (extra or {}).items():
            self.send_header(k, v)
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def upstream(self, method, path, host, body=None, headers=None):
        req = urllib.request.Request(API + path, data=body, method=method)
        req.add_header("Host", host)
        for k, v in (headers or {}).items():
            req.add_header(k, v)
        try:
            with urllib.request.urlopen(req, timeout=30) as r:
                return r.status, r.read(), r.headers
        except urllib.error.HTTPError as e:
            return e.code, e.read(), e.headers

    def do_HEAD(self):
        self.do_GET()

    def do_GET(self):
        path = self.path.split("?")[0]
        m = XPATH.match(path)
        if not m:
            return self.passthrough_get(path)
        try:
            s = m.group(1)
            original = base64.urlsafe_b64decode(s + "=" * (-len(s) % 4)).decode()
        except Exception:
            return self.reply(404, b"{}", "application/json")
        p = original.split("?")[0]
        if len(p) > 300 or ".." in p or not p.startswith(PREFIXES) or p.startswith("/thumbs/x"):
            return self.reply(404, b"{}", "application/json")
        apex = base_domain(self.headers.get("Host", ""))
        ua = self.headers.get("User-Agent", "")
        status, data, hdr = 0, b"", {}
        loc = original
        # the site redirects www -> apex for some deployments: ask the apex first and follow up to 3 redirects within our own site
        for host in (apex, "www." + apex):
            loc = original
            for _ in range(3):
                status, data, hdr = self.upstream("GET", loc, host, headers={"User-Agent": ua, "X-Forwarded-Proto": "https"})
                if status in (301, 302, 307, 308) and hdr.get("Location"):
                    loc = re.sub(r"^https?://[^/]+", "", hdr["Location"])
                    continue
                break
            if status == 200:
                break
        extra = {"Cache-Control": hdr.get("Cache-Control") or "public, max-age=3600", "Access-Control-Allow-Origin": "*"}
        self.reply(status, data, hdr.get("Content-Type") or "image/png", extra)

    def passthrough_get(self, path):
        """Game icon / thumbnail lists: ask the API, then give the app absolute CDN-shaped image addresses."""
        host = self.headers.get("Host", "")
        ua = self.headers.get("User-Agent", "")
        if not (host.lower().startswith("thumbnails.") or path.startswith("/_h/thumbnails/")):
            return self.reply(404, b"{}", "application/json")
        fwd = {k: v for k, v in self.headers.items() if k.lower() not in ("host", "connection", "accept-encoding")}
        status, data, hdr = self.upstream("GET", self.path, host, None, fwd)
        ctype = hdr.get("Content-Type") or "application/json"
        try:
            if status == 200 and is_app(ua) and "json" in ctype:
                query = dict(re.findall(r"([^&=?]+)=([^&]*)", self.path.split("?", 1)[1] if "?" in self.path else ""))
                thumbs = "thumbnails" in path and "icon" not in path
                typ, size = ("GameThumbnail", "768x432") if thumbs else ("GameIcon", query.get("size") or "150x150")
                circ = query.get("isCircular", "").lower() == "true"
                domain = base_domain(host)

                def walk(o):
                    if isinstance(o, dict):
                        for k, v in o.items():
                            if k == "imageUrl" and isinstance(v, str) and v:
                                o[k] = cdn_style(v, typ, size, circ, domain, image_host(ua)) or v
                            else:
                                walk(v)
                    elif isinstance(o, list):
                        for v in o:
                            walk(v)
                doc = json.loads(data)
                walk(doc)
                data = json.dumps(doc, separators=(",", ":")).encode()
        except Exception:
            pass
        self.reply(status, data, ctype, {"Cache-Control": "no-store"})

    def do_POST(self):
        n = int(self.headers.get("Content-Length") or 0)
        body = self.rfile.read(n) if n else b""
        host = self.headers.get("Host", "")
        ua = self.headers.get("User-Agent", "")
        fwd = {k: v for k, v in self.headers.items() if k.lower() not in ("host", "content-length", "connection", "accept-encoding")}
        status, data, hdr = self.upstream("POST", self.path, host, body, fwd)
        ctype = hdr.get("Content-Type") or "application/json"
        try:
            if status == 200 and is_app(ua):
                raw = body
                enc = (self.headers.get("Content-Encoding") or "").lower()
                if enc == "gzip" or raw[:2] == b"\x1f\x8b":
                    raw = gzip.decompress(raw)
                elif enc == "deflate":
                    raw = zlib.decompress(raw)
                reqs = json.loads(raw)
                resp = json.loads(data)
                domain = base_domain(host)
                if isinstance(reqs, list) and isinstance(resp, dict) and isinstance(resp.get("data"), list):
                    for i, item in enumerate(resp["data"]):
                        r = reqs[i] if i < len(reqs) and isinstance(reqs[i], dict) else {}
                        if isinstance(r.get("alias"), str):
                            item["alias"] = r["alias"]
                        u = item.get("imageUrl")
                        if isinstance(u, str) and u:
                            styled = cdn_style(u, r.get("type"), r.get("size"), r.get("isCircular") is True, domain, image_host(ua))
                            if styled:
                                item["imageUrl"] = styled
                    data = json.dumps(resp, separators=(",", ":")).encode()
        except Exception:
            pass
        self.reply(status, data, ctype, {"Cache-Control": "no-store"})


class S(socketserver.ThreadingMixIn, http.server.HTTPServer):
    daemon_threads = True
    request_queue_size = 128


if __name__ == "__main__":
    S(("127.0.0.1", PORT), H).serve_forever()
