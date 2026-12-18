#!/usr/bin/env python3
"""Ryzon catalog shim (127.0.0.1:12003).
1) App catalog tab: marketplace-widgets/v1/widgets returns an OrganicContent widget with no content;
   fill it with the item ids of the website's /web widget.
2) Catalog search/widget lists include TAKEN-DOWN items that the single-item details route answers
   404 for; the app then wipes its whole catalog list. Drop those items from the lists.
On any failure the original answer is passed through."""
import json, time, urllib.request, urllib.error
from concurrent.futures import ThreadPoolExecutor
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
API = "http://127.0.0.1:12001"
COUNT = 30
TTL = 60
_ok = {}            # (id, itemType) -> (expires, bool)
POOL = ThreadPoolExecutor(8)

def call(path, host, headers=None, method="GET", data=None):
    h = {"Host": host, "Accept": "application/json"}
    h.update(headers or {})
    req = urllib.request.Request(API + path, headers=h, method=method, data=data)
    try:
        with urllib.request.urlopen(req, timeout=10) as r:
            return r.status, r.read(), r.headers.get("Content-Type", "application/json")
    except urllib.error.HTTPError as e:
        return e.code, e.read(), e.headers.get("Content-Type", "application/json")

def exists(iid, itype, host):
    k = (iid, itype)
    now = time.time()
    c = _ok.get(k)
    if c and c[0] > now:
        return c[1]
    st, _, _ = call(f"/_h/catalog/v1/catalog/items/{iid}/details?itemType={itype}", host)
    ok = st != 404
    _ok[k] = (now + TTL, ok)
    return ok

def keep(entries, host, idkey="id", typekey="itemType"):
    pairs = [(e.get(idkey), e.get(typekey) or "Asset") for e in entries]
    res = list(POOL.map(lambda p: exists(p[0], p[1], host), pairs))
    return [e for e, r in zip(entries, res) if r]

class H(BaseHTTPRequestHandler):
    def passthrough(self, path, host, hdrs):
        return call(path, host, hdrs)

    def do_GET(self):
        host = self.headers.get("Host", "apis.ryzonx.xyz")
        hdrs = {k: v for k, v in self.headers.items() if k.lower() in ("cookie", "authorization", "x-csrf-token", "user-agent")}
        path = self.path
        base = path.split("?", 1)[0]
        qs = path.split("?", 1)[1] if "?" in path else ""
        try:
            if base == "/marketplace-widgets/v1/widgets":
                api = "/_h/apis/marketplace-widgets/v1/widgets" + ("?" + qs if qs else "")
                st, body, ct = call(api, host, hdrs)
                data = json.loads(body)
                _, web, _ = call("/_h/apis/marketplace-widgets/v1/widgets/web", host, hdrs)
                ids = json.loads(web)["widgets"]["0"]["content"]
                ids = keep(ids, host, typekey="type")[:COUNT]
                for w in data.get("widgets", {}).values():
                    if w.get("type") == "OrganicContent" and not w.get("content"):
                        w["content"] = ids
                body = json.dumps(data).encode(); st = 200
            else:  # catalog search lists
                api = "/_h/catalog" + base.replace("/_h/catalog", "", 1) if not base.startswith("/_h/") else base
                st, body, ct = call(api + ("?" + qs if qs else ""), host, hdrs)
                if st == 200:
                    data = json.loads(body)
                    if isinstance(data.get("data"), list):
                        data["data"] = keep(data["data"], host)
                        body = json.dumps(data).encode()
        except Exception:
            try:
                st, body, ct = call(path if path.startswith("/_h/") else "/_h/apis" + path, host, hdrs)
            except Exception:
                st, body, ct = 502, b"{}", "application/json"
        self.send_response(st)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        host = self.headers.get("Host", "apis.ryzonx.xyz")
        n = int(self.headers.get("Content-Length") or 0)
        raw = self.rfile.read(n) if n else b""
        hdrs = {k: v for k, v in self.headers.items() if k.lower() in ("cookie", "authorization", "x-csrf-token", "user-agent", "content-type")}
        base = self.path.split("?", 1)[0]
        api = base if base.startswith("/_h/") else "/_h/apis" + base
        try:
            st, body, ct = call(api, host, hdrs, method="POST", data=raw)
            if st == 200 and base.endswith("/marketplace-items/v1/items/details"):
                data = json.loads(body)
                for it in (data if isinstance(data, list) else data.get("data", [])):
                    if it.get("itemRestrictions") is None: it["itemRestrictions"] = []
                    if it.get("experiences") is None: it["experiences"] = []
                    if str(it.get("offSaleDeadline", "")).startswith("0001-"): it["offSaleDeadline"] = None
                body = json.dumps(data).encode()
        except Exception:
            st, body, ct = 502, b"{}", "application/json"
        self.send_response(st)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)
    def log_message(self, *a): pass

ThreadingHTTPServer(("127.0.0.1", 12003), H).serve_forever()
