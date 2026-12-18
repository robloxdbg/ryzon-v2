"""Loopback self-test for relay.py: a real aiortc client publishes a tone through the relay's own TURN server."""
import asyncio, json, math, sys, time, fractions
import aiohttp, av
import aioice.ice
if len(sys.argv) > 3 and sys.argv[3] == "relay":      # a client with no usable local address: relay candidate only
    aioice.ice.get_host_addresses = lambda *a, **k: []
from aiortc import RTCPeerConnection, RTCConfiguration, RTCIceServer, RTCSessionDescription
from aiortc.mediastreams import AudioStreamTrack

BASE, KEY = sys.argv[1], open(sys.argv[2]).read().strip()
MODE = sys.argv[3] if len(sys.argv) > 3 else "direct"
H = {"Authorization": "Bearer " + KEY}

class Tone(AudioStreamTrack):
    def __init__(self): super().__init__(); self.t = 0
    async def recv(self):
        await asyncio.sleep(0.02)
        f = av.AudioFrame(format="s16", layout="mono", samples=960)
        import array
        a = array.array("h", (int(8000 * math.sin(2 * math.pi * 440 * (self.t + i) / 48000)) for i in range(960)))
        f.planes[0].update(a.tobytes()); f.sample_rate = 48000; f.pts = self.t; f.time_base = fractions.Fraction(1, 48000); self.t += 960
        return f

async def ev(http, room, pid, name, args):
    async with http.post(f"{BASE}/rooms/{room}/native/participants/{pid}/events", json={"event": name, "args": args}, headers=H) as r:
        return (await r.json())["events"]

async def main():
    async with aiohttp.ClientSession() as http:
        await http.post(f"{BASE}/rooms/t1", headers=H)
        async with http.post(f"{BASE}/rooms/t1/participants/p1", json={"authorized": True, "consented": True, "userId": 77}, headers=H) as r: print("add", r.status)
        events = await ev(http, "t1", "p1", "VoiceChatClientVoiceCapabilityWithConfig", [138])
        auth = next(e for e in events if e["event"] == "UserTurnAuth")
        _, user, pw, ttl, uris = auth["args"]
        print("turn auth ok", uris)
        pc = RTCPeerConnection(RTCConfiguration(iceServers=[RTCIceServer(urls=uris, username=user, credential=pw)]))
        pc.addTrack(Tone())
        await pc.setLocalDescription(await pc.createOffer())
        types = sorted({l.split(" typ ")[1].split()[0] for l in pc.localDescription.sdp.splitlines() if " typ " in l})
        print("client candidate types:", types)
        sdp = pc.localDescription.sdp
        relay_lines = [l[2:] for l in sdp.splitlines() if l.startswith("a=candidate") and " typ relay" in l]
        if MODE == "relay":      # like the real client: offer without candidates, relay candidate trickled afterwards
            sdp = "\r\n".join(l for l in sdp.splitlines() if not l.startswith("a=candidate") and l != "a=end-of-candidates") + "\r\n"
        events = await ev(http, "t1", "p1", "PublishingHandshakeInitiated", [json.dumps({"type": "offer", "sdp": sdp}), 0, "s"])
        if MODE == "relay":
            await ev(http, "t1", "p1", "RelayCandidatesGathered", [0, json.dumps([{"candidate": c, "sdpMid": "0", "sdpMLineIndex": 0} for c in relay_lines]), True, "s", "s", 0])
        ack = next(e for e in events if e["event"] == "PublishingHandshakeAcked")
        ans = json.loads(ack["args"][0])
        print("answer candidate types:", sorted({l.split(" typ ")[1].split()[0] for l in ans["sdp"].splitlines() if " typ " in l}))
        asdp = ans["sdp"]
        await pc.setRemoteDescription(RTCSessionDescription(sdp=asdp, type="answer"))
        t0 = time.time(); done = None
        while time.time() - t0 < 25:
            await asyncio.sleep(1)
            for e in await ev(http, "t1", "p1", "UpdateTurnAuthInfoRequest", []):
                if e["event"] == "PublishingHandshakeCompleted": done = time.time() - t0
            print(int(time.time() - t0), "client ice:", pc.iceConnectionState, "conn:", pc.connectionState, "completed:", done)
            if done: break
        await asyncio.sleep(3)
        async with http.delete(f"{BASE}/rooms/t1/participants/p1", headers=H): pass
        await pc.close()
        print("RESULT", "PASS" if done else "FAIL")
asyncio.run(main())
