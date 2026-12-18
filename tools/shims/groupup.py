#!/usr/bin/env python3
"""Ryzon group-up (Party/Squad) shim on 127.0.0.1:12004: logs requests, in-memory squads."""
import json, time, uuid, urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
API = "http://127.0.0.1:12001"
LOG = "/opt/ryzon/groupup.log"
SQUADS = {}

def log(*a):
    with open(LOG, "a") as f:
        f.write(time.strftime("%H:%M:%S ") + " ".join(str(x) for x in a) + "\n")

def me(headers, host):
    try:
        req = urllib.request.Request(API + "/_h/users/v1/users/authenticated", headers={"Host": host, "Cookie": headers.get("Cookie", ""), "Accept": "application/json"})
        with urllib.request.urlopen(req, timeout=5) as r:
            return json.loads(r.read())
    except Exception as e:
        log("me failed", e)
        return {}

class H(BaseHTTPRequestHandler):
    def reply(self, code, obj):
        body = json.dumps(obj).encode()
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def handle_any(self, method):
        host = self.headers.get("Host", "apis.ryzonx.xyz")
        n = int(self.headers.get("Content-Length") or 0)
        raw = self.rfile.read(n) if n else b""
        path = self.path.split("?", 1)[0]
        try:
            body = json.loads(raw) if raw else {}
        except Exception:
            body = {}
        u = me(self.headers, host)
        log(method, self.path, raw[:600], "user", u.get("id"))
        uid = u.get("id")
        now = time.strftime("%Y-%m-%dT%H:%M:%S.000Z", time.gmtime())
        def squad_for(uid):
            for sq in SQUADS.values():
                if any(m["userId"] == uid for m in sq["members"]) and sq["deletedAtTime"] is None:
                    return sq
            return None
        def view(sq):
            v = dict(sq)
            v["selfPermissions"] = {"canInvite": True, "canStartExperience": True, "canKick": True, "canLeave": True}
            return v
        out = {}
        if path.endswith("/join-or-create-for-channel") and uid:
            sq = squad_for(uid) if not body.get("leaveExisting") else None
            if sq is None:
                old = squad_for(uid)
                if old:
                    old["members"] = [m for m in old["members"] if m["userId"] != uid]
                    if not old["members"]: old["deletedAtTime"] = now
                sid = str(uuid.uuid4())
                sq = {"squadId": sid, "groupUpId": sid, "initiatorId": uid, "parentChannelId": body.get("parentChannelId"),
                      "members": [{"userId": uid, "joinedAtTime": now}], "invitees": [], "partyVoiceEligible": True,
                      "canSeeRegroupPromptToast": False, "canSeeRegroupJoinButton": False,
                      "createdAtTime": now, "updatedAtTime": now, "deletedAtTime": None}
                SQUADS[sid] = sq
            v = view(sq)
            out = dict(v); out["squad"] = v
        elif path.endswith("/active-status"):
            sq = squad_for(uid) if uid else None
            v = view(sq) if sq else None
            out = {"squad": v}
            if v: out.update(v)
        log("->", json.dumps(out)[:300])
        self.reply(200, out)

    def do_GET(self): self.handle_any("GET")
    def do_POST(self): self.handle_any("POST")
    def log_message(self, *a): pass

ThreadingHTTPServer(("127.0.0.1", 12004), H).serve_forever()
