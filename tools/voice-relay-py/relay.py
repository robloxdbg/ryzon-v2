"""Seashell voice relay for the 0.742 client.

The game server (rcc/Protocol/Voice.cs) carries the client's voice events and calls
this process over local HTTP. This process terminates WebRTC: one publish
connection per player (client offers) and one subscribe connection per player
(relay offers). Event and payload shapes were read from 0.742 Studio.

Never log SDP, credentials or addresses here.
"""

import argparse
import asyncio
import base64
import fractions
import json
import logging
import re
import secrets
import socket
import struct
import time
from collections import deque
from urllib.parse import unquote_plus

import av
from aiohttp import web
from aioice import ice, stun, turn
from aiortc import (MediaStreamTrack, RTCConfiguration, RTCIceCandidate,
                    RTCPeerConnection, RTCSessionDescription)
from aiortc.mediastreams import MediaStreamError

log = logging.getLogger("voice")

SAMPLE_RATE = 48000
SAMPLES = 960                    # 20 ms
JITTER_FRAMES = 3                # 60 ms held before playing, to ride out network jitter
JITTER_LIMIT = 10                # beyond 200 ms the oldest audio is dropped
MAX_PARTICIPANTS = 16            # per room; every pair costs one Opus encode
CULL_STUDS = 150.0               # beyond this nothing is forwarded
ROOM_TTL = 180.0                 # the game server renews every 60 s
CHECK_WAIT = 20.0                # wait for the client's first ICE check
ACK_TIMEOUT = 15.0
MUTED = 1                        # Enum.MuteState value the client sends for muted


# ---- ICE -------------------------------------------------------------------
# The client's SDP carries no candidates (they trickle afterwards), and this
# host has a public address. So wait for the client's own connectivity check and
# learn its address from that, instead of failing at once with an empty list.
_connect = ice.Connection.connect


async def _connect_after_first_check(self):
    deadline = time.monotonic() + CHECK_WAIT
    while not self._early_checks and not self._remote_candidates and time.monotonic() < deadline:
        if self._local_candidates_end and not self._protocols:
            break                # closed while waiting
        await asyncio.sleep(0.02)
    await _connect(self)


ice.Connection.connect = _connect_after_first_check


def new_peer():
    return RTCPeerConnection(RTCConfiguration(iceServers=[]))


def describe_value(value):
    """What an SDP argument looks like, without its content: type, length, first characters' classes."""
    if not isinstance(value, str):
        return "%s len=%s" % (type(value).__name__, len(value) if hasattr(value, "__len__") else "?")
    head = "".join("A" if c.isalpha() else "9" if c.isdigit() else c if c in "{}[]=+/:\"'" else "." for c in value[:24])
    return "str len=%d head=%s" % (len(value), head)


# ---- 0.742 SDP compression -----------------------------------------------------
# Read from the pinned 0.742 Studio image (version-9b554450a0fc4e65), which carries the
# same voice client as the Player:
#   * isCompressed (RVA 0x75c4190): the string starts with the 3-byte prefix "pro"
#     (static std::string set at RVA 0x700800 from the bytes 70 72 6f) and is longer than it.
#   * The envelope (writer RVA 0x75c3f30, reader RVA 0x75c3be0) is "pro" + one mode byte +
#     payload. The decoder (RVA 0x75c5dd0) handles mode 2 as a protobuf from
#     sdp_compression.proto (package grpc, embedded at file offset 0xaba6c00) rebuilt with the
#     template for the SDP's kind (1 publish offer, 2 publish answer, 3 subscription offer,
#     4 subscription answer); modes 3 and 4 as a zstd frame of the SDP; any other mode as
#     the original SDP.
#   * isZstd (RVA 0x5f9b330): a bare value starting with the zstd magic 28 B5 2F FD.
#   * otherwise the client checks for "v=" and treats the value as the original SDP.
# The game server reads these strings byte-for-byte (Latin-1), so each code point is a byte.
# The client accepts an uncompressed SDP back, so answers are always sent in full.
SDP_PROTO_PREFIX = b"pro"
ZSTD_MAGIC = b"\x28\xb5\x2f\xfd"
SDP_MODE_PROTO = 2
SDP_MODE_ZSTD = (3, 4)
SDP_DIRECTIONS = {0: "inactive", 1: "recvonly", 2: "sendonly", 3: "sendrecv"}


def _pb_varint(raw, i):
    value = shift = 0
    while True:
        if i >= len(raw) or shift > 63:
            raise ValueError("truncated varint")
        byte = raw[i]
        i += 1
        value |= (byte & 0x7F) << shift
        shift += 7
        if not byte & 0x80:
            return value, i


def _pb_fields(raw):
    """(field number, value) pairs of one protobuf message; values are ints or bytes."""
    i = 0
    while i < len(raw):
        key, i = _pb_varint(raw, i)
        field, wire = key >> 3, key & 7
        if field == 0:
            raise ValueError("field 0")
        if wire == 0:
            value, i = _pb_varint(raw, i)
        elif wire == 2:
            size, i = _pb_varint(raw, i)
            if i + size > len(raw):
                raise ValueError("truncated bytes")
            value, i = raw[i:i + size], i + size
        elif wire == 5:
            value, i = int.from_bytes(raw[i:i + 4], "little"), i + 4
        elif wire == 1:
            value, i = int.from_bytes(raw[i:i + 8], "little"), i + 8
        else:
            raise ValueError("wire type %d" % wire)
        yield field, value


def _pb_message(raw, repeated=()):
    out = {}
    for field, value in _pb_fields(raw):
        if field in repeated:
            out.setdefault(field, []).append(value)
        else:
            out[field] = value
    return out


def _text(value):
    return value.decode("latin-1") if isinstance(value, bytes) else ""


def _fingerprint(value):
    # FUN_1475c6850: each byte as two hex digits (uppercase, zero-filled), joined with ':'
    return ":".join("%02X" % b for b in value) if isinstance(value, bytes) else ""


def sdp_offer_from_proto(raw):
    """grpc.SdpOffer -> the client's publish offer, rebuilt with the 0.742 template
    (header FUN_1475c6dd0, audio section FUN_1475c7c10)."""
    m = _pb_message(raw, repeated=(11,))
    ufrag, pwd, fp = _text(m.get(6)), _text(m.get(7)), _fingerprint(m.get(5))
    if not (ufrag and pwd and fp):
        raise ValueError("SdpOffer without ICE or DTLS fields")
    media = [_pb_message(x) for x in m.get(11, [])]
    audio = next((x for x in media if x.get(2, 0) == 0), media[0] if media else {})
    ssrc, cname = audio.get(4, 0), _text(audio.get(5)) or "roblox"
    fmtp = ("a=fmtp:111 maxaveragebitrate=26000;usedtx=1;useinbandfec=1;minptime=10\r\n" if m.get(12)
            else "a=fmtp:111 maxaveragebitrate=26000;useinbandfec=1;minptime=10\r\n")
    sdp = ("v=0\r\n"
           "o=- %d %d IN IP4 127.0.0.1\r\n"
           "s=-\r\n"
           "t=0 0\r\n"
           "a=group:BUNDLE 0\r\n"
           "a=extmap-allow-mixed\r\n"
           "a=msid-semantic: WMS\r\n" % (m.get(1, 0), m.get(2, 0)))
    sdp += ("m=audio 9 UDP/TLS/RTP/SAVPF 111 63 9 102 0 8 13 110 126\r\n"
            "c=IN IP4 0.0.0.0\r\n"
            "a=rtcp:9 IN IP4 0.0.0.0\r\n"
            "a=ice-ufrag:" + ufrag + "\r\n"
            "a=ice-pwd:" + pwd + "\r\n"
            "a=ice-options:trickle\r\n"
            "a=fingerprint:sha-256 " + fp + "\r\n"
            "a=setup:actpass\r\n"
            "a=mid:0\r\n"
            "a=extmap:1 urn:ietf:params:rtp-hdrext:ssrc-audio-level\r\n"
            "a=extmap:2 http://www.webrtc.org/experiments/rtp-hdrext/abs-send-time\r\n"
            "a=extmap:3 http://www.ietf.org/id/draft-holmer-rmcat-transport-wide-cc-extensions-01\r\n"
            "a=extmap:4 urn:ietf:params:rtp-hdrext:sdes:mid\r\n"
            "a=sendonly\r\n"
            "a=msid:- chat_audio\r\n"
            "a=rtcp-mux\r\n"
            "a=rtpmap:111 opus/48000/2\r\n"
            "a=rtcp-fb:111 transport-cc\r\n")
    sdp += fmtp
    sdp += ("a=rtpmap:63 red/48000/2\r\n"
            "a=fmtp:63 111/111\r\n"
            "a=rtpmap:9 G722/8000\r\n"
            "a=rtpmap:102 ILBC/8000\r\n"
            "a=rtpmap:0 PCMU/8000\r\n"
            "a=rtpmap:8 PCMA/8000\r\n"
            "a=rtpmap:13 CN/8000\r\n"
            "a=rtpmap:110 telephone-event/48000\r\n"
            "a=rtpmap:126 telephone-event/8000\r\n")
    if ssrc:
        sdp += "a=ssrc:%d cname:%s\r\na=ssrc:%d msid:- chat_audio\r\n" % (ssrc, cname, ssrc)
    return sdp


def sdp_answer_from_proto(raw, offer_sdp):
    """grpc.SdpAnswer -> the client's subscription answer. The client's own template
    (FUN_1475ca170) assumes Janus's offer layout (data channel at mid 0), so the m-lines
    here follow the offer this relay actually sent, with the client's ICE/DTLS values and
    each mid's direction from the answer's media list."""
    m = _pb_message(raw, repeated=(11, 12))
    ufrag, pwd, fp = _text(m.get(5)), _text(m.get(6)), _fingerprint(m.get(4))
    if not (ufrag and pwd and fp):
        raise ValueError("SdpAnswer without ICE or DTLS fields")
    directions = {}
    for item in m.get(11, []):
        media = _pb_message(item)
        directions[str(media.get(1, 0))] = SDP_DIRECTIONS.get(media.get(2, 1), "recvonly")
    sections = re.findall(r"^m=(\w+) .*?(?=^m=|\Z)", offer_sdp.replace("\r\n", "\n"), re.M | re.S)
    mids = re.findall(r"^a=mid:(\S+)", offer_sdp.replace("\r\n", "\n"), re.M)
    sdp = ("v=0\r\n"
           "o=- %d %d IN IP4 127.0.0.1\r\n"
           "s=-\r\n"
           "t=0 0\r\n"
           "a=group:BUNDLE %s\r\n"
           "a=extmap-allow-mixed\r\n"
           "a=msid-semantic: WMS\r\n" % (m.get(1, 0), m.get(2, 0), " ".join(mids)))
    common = ("a=ice-ufrag:" + ufrag + "\r\n"
              "a=ice-pwd:" + pwd + "\r\n"
              "a=ice-options:trickle\r\n"
              "a=fingerprint:sha-256 " + fp + "\r\n"
              "a=setup:active\r\n")
    # The client's template writes Opus as payload type 111 because Janus offers it there. A real
    # answer repeats the offer's payload type, so take Opus's from this relay's own offer.
    opus = re.search(r"^a=rtpmap:(\d+) opus/48000/2", offer_sdp, re.M | re.I)
    pt = opus.group(1) if opus else "111"
    for kind, mid in zip(sections, mids):
        if kind == "application":
            sdp += ("m=application 9 UDP/DTLS/SCTP webrtc-datachannel\r\nc=IN IP4 0.0.0.0\r\n" + common +
                    "a=mid:%s\r\na=sctp-port:%d\r\n" % (mid, m.get(8) or 5000))
            continue
        sdp += ("m=audio 9 UDP/TLS/RTP/SAVPF {pt}\r\n"
                "c=IN IP4 0.0.0.0\r\n"
                "a=rtcp:9 IN IP4 0.0.0.0\r\n" + common +
                "a=mid:%s\r\n"
                "a=%s\r\n"
                "a=rtcp-mux\r\n"
                "a=rtpmap:{pt} opus/48000/2\r\n"
                "a=rtcp-fb:{pt} transport-cc\r\n"
                "a=fmtp:{pt} minptime=10;useinbandfec=1\r\n").replace("{pt}", pt) % (mid, directions.get(mid, "recvonly"))
    return sdp


def unpack_sdp(value, offer_sdp=None):
    """Find the SDP text in whatever the client sent. Returns (sdp, how): how is raw, json,
    proto, zstd, or unknown. offer_sdp is given for answers (to rebuild a compressed answer)."""
    from backports import zstd
    if not isinstance(value, str):
        return "", "unknown"
    text = value.strip()
    if text.startswith("{"):
        try:
            data = json.loads(text)
        except json.JSONDecodeError:
            data = None
        inner = data.get("sdp") if isinstance(data, dict) else None
        if isinstance(inner, str):
            return unpack_sdp(inner, offer_sdp)[0], "json"
    if text.startswith("v="):
        return value, "raw"
    try:
        raw = value.encode("latin-1")
    except UnicodeEncodeError:
        return value, "unknown"
    if raw.startswith(ZSTD_MAGIC):
        try:
            return unpack_sdp(zstd.decompress(raw).decode("latin-1"), offer_sdp)[0], "zstd"
        except Exception:
            return value, "unknown"
    if raw.startswith(SDP_PROTO_PREFIX) and len(raw) > len(SDP_PROTO_PREFIX) + 1:
        mode, body = raw[len(SDP_PROTO_PREFIX)], raw[len(SDP_PROTO_PREFIX) + 1:]
        try:
            if mode == SDP_MODE_PROTO:
                if offer_sdp is None:
                    return sdp_offer_from_proto(body), "proto"
                return sdp_answer_from_proto(body, offer_sdp), "proto"
            if mode in SDP_MODE_ZSTD:
                return zstd.decompress(body).decode("latin-1"), "pro+zstd"
            return body.decode("latin-1"), "pro+original"
        except Exception:
            return value, "unknown"
    return value, "unknown"


def read_sdp(value, offer_sdp=None):
    """Return (sdp, wrapped). The reply uses the same envelope the client used."""
    sdp, kind = unpack_sdp(value, offer_sdp)
    return sdp, kind == "json"


def write_sdp(sdp, kind, wrapped):
    return json.dumps({"type": kind, "sdp": sdp}) if wrapped else sdp


def sdp_shape(sdp):
    """Structure only (media sections, codecs, directions, bundle): no addresses, ports, keys or ids."""
    keep = ("m=", "a=group", "a=sendrecv", "a=sendonly", "a=recvonly", "a=inactive", "a=setup", "a=ice-options", "a=rtcp-mux", "a=rtpmap")
    out = []
    for line in sdp.replace("\r", "").split("\n"):
        if line.startswith(keep):
            out.append(re.sub(r"^m=(\w+) \d+", r"m=\1 <port>", line) if line.startswith("m=") else line)
    return " | ".join(out)[:900]


def read_user_ids(value):
    """usersToMute / userIds: packed little-endian int64, base64 by the game server."""
    raw = base64.b64decode(value["base64"]) if isinstance(value, dict) else b""
    return {struct.unpack_from("<q", raw, i)[0] for i in range(0, len(raw) - 7, 8)}


async def wait_for_ice_gathering(pc, timeout=8.0):
    if pc.iceGatheringState == "complete":
        return
    done = asyncio.get_running_loop().create_future()

    @pc.on("icegatheringstatechange")
    def on_complete():
        if pc.iceGatheringState == "complete" and not done.done():
            done.set_result(None)

    try:
        await asyncio.wait_for(done, timeout)
    except asyncio.TimeoutError:
        pass


def read_candidates(value):
    """Parse trickled ICE candidates without logging their addresses."""
    items = value
    if isinstance(items, str):
        text = items.strip()
        try:
            parsed = json.loads(text)
        except json.JSONDecodeError:
            parsed = None
        if isinstance(parsed, (list, dict)):
            items = parsed
        else:
            items = [line for line in text.splitlines() if "candidate:" in line]
    if isinstance(items, dict):
        items = items.get("candidates") or [items]
    if not isinstance(items, list):
        items = [items]
    out = []
    for item in items:
        if isinstance(item, dict):
            candidate = item.get("candidate") or item.get("candidateString")
            mid = item.get("sdpMid", "0")
            index = item.get("sdpMLineIndex", 0)
        else:
            candidate = str(item).strip()
            if candidate.startswith("a="):
                candidate = candidate[2:]
            mid, index = "0", 0
        if candidate and "candidate:" in candidate:
            parts = candidate.split()
            try:
                at = parts.index("typ")
                parsed = RTCIceCandidate(
                    component=int(parts[1]),
                    foundation=parts[0].split(":", 1)[1],
                    ip=parts[4],
                    port=int(parts[5]),
                    priority=int(parts[3]),
                    protocol=parts[2].lower(),
                    type=parts[at + 1],
                    sdpMid=str(mid),
                    sdpMLineIndex=int(index),
                )
            except (ValueError, IndexError):
                continue
            out.append(parsed)
    return out


# ---- media -----------------------------------------------------------------
class ForwardTrack(MediaStreamTrack):
    """One speaker as heard by one listener: paced 20 ms frames, silence when idle."""

    kind = "audio"

    def __init__(self):
        super().__init__()
        self.queue = deque(maxlen=JITTER_LIMIT)
        self.playing = False
        self.start = None
        self.pts = 0

    async def recv(self):
        if self.readyState != "live":
            raise MediaStreamError
        if self.start is None:
            self.start = time.monotonic()
        else:
            self.pts += SAMPLES
            wait = self.start + self.pts / SAMPLE_RATE - time.monotonic()
            if wait > 0:
                await asyncio.sleep(wait)
        if not self.playing:
            self.playing = len(self.queue) >= JITTER_FRAMES
        if self.playing and self.queue:
            data = self.queue.popleft()
        else:
            self.playing = False       # ran dry: refill before resuming, one gap instead of many
            data = bytes(SAMPLES * 4)
        frame = av.AudioFrame(format="s16", layout="stereo", samples=SAMPLES)
        frame.planes[0].update(data)
        frame.sample_rate = SAMPLE_RATE
        frame.pts = self.pts
        frame.time_base = fractions.Fraction(1, SAMPLE_RATE)
        return frame


class Participant:
    def __init__(self, room, pid, user_id, number):
        self.room = room
        self.pid = pid
        self.user_id = user_id
        self.number = number                 # participantId and feedId on the wire
        self.session = secrets.token_hex(16)
        self.muted = True
        self.blocked = set()
        self.local_mutes = set()
        self.position = None
        self.wrapped = False
        self.publisher = None
        self.published = False               # media connection is up
        self.consumer = None
        self.subscriber = None
        self.tracks = {}                     # speaker pid -> ForwardTrack
        self.pending = None                  # (eventTag, started)
        self.offered = frozenset()           # speaker pids in the current offer
        self.told_empty = False
        self.heard_frames = 0

    def emit(self, name, *args):
        self.room.events.append({"participantId": self.pid, "event": name, "args": list(args)})

    async def close_media(self):
        peers, self.publisher, self.subscriber = (self.publisher, self.subscriber), None, None
        if self.consumer:
            self.consumer.cancel()
            self.consumer = None
        for track in self.tracks.values():
            track.stop()
        self.tracks = {}
        self.pending = None
        self.offered = frozenset()
        self.published = False
        self.told_empty = False
        for pc in peers:
            if pc:
                await pc.close()


class Room:
    def __init__(self, name):
        self.name = name
        self.members = {}
        self.events = deque(maxlen=2000)
        self.touched = time.monotonic()
        self.lock = asyncio.Lock()
        self.numbers = secrets.randbelow(1_000_000) * 1000 + 1000
        self.tag = 0

    def drain(self):
        out = list(self.events)
        self.events.clear()
        return out

    def may_hear(self, listener, speaker):
        return (listener is not speaker
                and listener.user_id != speaker.user_id
                and speaker.user_id not in listener.blocked
                and listener.user_id not in speaker.blocked)

    def audible(self, listener, speaker):
        if speaker.muted or speaker.user_id in listener.local_mutes or not self.may_hear(listener, speaker):
            return False
        a, b = listener.position, speaker.position
        if a is None or b is None:
            return True
        return sum((x - y) ** 2 for x, y in zip(a, b)) <= CULL_STUDS ** 2

    def forward(self, speaker, data):
        for listener in self.members.values():
            track = listener.tracks.get(speaker.pid)
            if track is not None and self.audible(listener, speaker):
                track.queue.append(data)

    # -- publish --------------------------------------------------------------
    async def publish(self, member, offer_value, mute_state):
        if member.publisher:
            await member.publisher.close()
            member.publisher = None
            member.published = False
        sdp, how = unpack_sdp(offer_value)
        member.wrapped = how == "json"
        log.info("user %s: offer arrived as %s; text is %s; shape: %s", member.user_id, describe_value(offer_value),
                 how, sdp_shape(sdp))
        if not re.search(r"^m=audio ", sdp, re.M):
            # answering an unreadable offer only produces an empty answer after the ICE wait
            raise ValueError("publish offer is not an SDP the relay can read (%s)" % how)
        member.muted = mute_state == MUTED
        pc = new_peer()
        member.publisher = pc

        @pc.on("iceconnectionstatechange")
        def on_ice_state():
            log.info("user %s publish ICE: %s", member.user_id, pc.iceConnectionState)

        @pc.on("icegatheringstatechange")
        def on_ice_gathering():
            log.info("user %s publish ICE gathering: %s", member.user_id, pc.iceGatheringState)

        @pc.on("track")
        def on_track(track):
            if track.kind != "audio":
                return

            async def consume():
                resampler = av.AudioResampler(format="s16", layout="stereo", rate=SAMPLE_RATE)
                buffered = bytearray()
                try:
                    while True:
                        frame = await track.recv()
                        if member.heard_frames == 0:
                            log.info("user %s: audio is arriving", member.user_id)
                        member.heard_frames += 1
                        for out in resampler.resample(frame):
                            buffered += bytes(out.planes[0])[: out.samples * 4]
                        while len(buffered) >= SAMPLES * 4:
                            chunk = bytes(buffered[: SAMPLES * 4])
                            del buffered[: SAMPLES * 4]
                            if not member.muted:
                                self.forward(member, chunk)
                except MediaStreamError:
                    pass

            member.consumer = asyncio.ensure_future(consume())

        @pc.on("connectionstatechange")
        async def on_state():
            log.info("user %s publish connection: %s", member.user_id, pc.connectionState)
            if member.publisher is not pc:
                return
            if pc.connectionState == "connected" and not member.published:
                member.published = True
                member.emit("PublishingHandshakeCompleted", member.session)
                self.announce_mute(member)
                await self.reconcile()
            elif pc.connectionState == "failed":
                member.published = False
                member.emit("VoiceSetupFailed", 0, "connection_failed", member.session)

        await pc.setRemoteDescription(RTCSessionDescription(sdp=sdp, type="offer"))
        await pc.setLocalDescription(await pc.createAnswer())
        await wait_for_ice_gathering(pc)
        log.info("user %s: answer shape: %s", member.user_id, sdp_shape(pc.localDescription.sdp or ""))
        remote_types = sorted(set(re.findall(r" typ (\w+)", sdp)))
        local_types = sorted(set(re.findall(r" typ (\w+)", pc.localDescription.sdp or "")))
        log.info("user %s: ICE candidate types offer=%s answer=%s", member.user_id,
                 remote_types, local_types)
        member.emit("PublishingHandshakeAcked",
                    write_sdp(pc.localDescription.sdp, "answer", member.wrapped), member.session)
        log.info("user %s: answered publish offer (%s SDP)", member.user_id,
                 "wrapped" if member.wrapped else "raw")

    def announce_mute(self, speaker):
        for other in self.members.values():
            if other is not speaker and self.may_hear(other, speaker):
                other.emit("VoiceChatplayerMuteStatusChangedEvent", speaker.user_id, speaker.muted, other.session)

    # -- subscribe ------------------------------------------------------------
    async def reconcile(self):
        async with self.lock:
            for member in list(self.members.values()):
                try:
                    await self.reconcile_member(member)
                except Exception as error:                       # one bad peer must not stop the rest
                    log.warning("user %s: subscribe update failed: %s", member.user_id, type(error).__name__)

    async def reconcile_member(self, member):
        if not member.published:
            return
        if member.pending and time.monotonic() - member.pending[1] < ACK_TIMEOUT:
            return
        wanted = frozenset(s.pid for s in self.members.values() if s.published and self.may_hear(member, s))
        stale = member.pending is not None
        if wanted == member.offered and not stale:
            if not wanted and not member.told_empty:
                member.told_empty = True
                member.emit("VoiceChatSubscriptionInitialBatchEmpty", member.session)
            return
        old, member.subscriber = member.subscriber, None
        for track in member.tracks.values():
            track.stop()
        member.tracks = {}
        member.pending = None
        member.offered = wanted
        if wanted:
            member.told_empty = True       # the empty-batch notice is only for the first state
        if old:
            await old.close()
        if not wanted:
            if not member.told_empty:
                member.told_empty = True
                member.emit("VoiceChatSubscriptionInitialBatchEmpty", member.session)
            return

        pc = new_peer()
        member.subscriber = pc
        transceivers = []
        for pid in sorted(wanted):
            track = ForwardTrack()
            member.tracks[pid] = track
            transceivers.append((pid, pc.addTransceiver(track, direction="sendonly")))

        @pc.on("connectionstatechange")
        async def on_state():
            log.info("user %s subscribe connection: %s", member.user_id, pc.connectionState)
            if member.subscriber is pc and pc.connectionState == "failed":
                member.offered = frozenset()
                member.pending = None

        await pc.setLocalDescription(await pc.createOffer())
        states = []
        for pid, transceiver in transceivers:
            speaker = self.members[pid]
            states.append({"userId": speaker.user_id,
                           "feed": {"feedId": speaker.number, "isMuted": speaker.muted,
                                    "tracks": [{"mid": transceiver.mid, "mediaType": "audio"}]}})
        self.tag += 1
        member.pending = (self.tag, time.monotonic())
        member.emit("SubscriptionHandshakeInitiated",
                    write_sdp(pc.localDescription.sdp, "offer", member.wrapped),
                    json.dumps(states, separators=(",", ":")), True, member.session, self.tag)
        log.info("user %s: offered %d speaker(s)", member.user_id, len(states))

    async def add_candidates(self, member, value, path):
        pc = member.publisher if path == 0 else member.subscriber
        if pc is None:
            return
        candidates = read_candidates(value)
        for candidate in candidates:
            try:
                await pc.addIceCandidate(candidate)
            except Exception as error:
                log.warning("user %s: ICE candidate rejected: %s", member.user_id, type(error).__name__)
        if candidates:
            log.info("user %s: added %d ICE candidate(s) on %s types=%s", member.user_id,
                     len(candidates), "publish" if path == 0 else "subscribe",
                     sorted({candidate.type for candidate in candidates}))

    async def subscribe_ack(self, member, tag, answer_value, mutes):
        if not member.subscriber or not member.pending or member.pending[0] != tag:
            return
        sdp, how = unpack_sdp(answer_value, member.subscriber.localDescription.sdp)
        if how != "raw":
            log.info("user %s: subscription answer arrived as %s", member.user_id, how)
        member.local_mutes |= read_user_ids(mutes)
        await member.subscriber.setRemoteDescription(RTCSessionDescription(sdp=sdp, type="answer"))
        member.pending = None
        member.emit("SubscriptionHandshakeCompleted", member.session, tag)

    # -- events from the client -------------------------------------------------
    async def event(self, member, name, args):
        if name in ("VoiceChatClientVoiceCapability", "VoiceChatClientVoiceCapabilityWithConfig",
                    "ClientRetryJoinWithConfig"):
            retry = name == "ClientRetryJoinWithConfig"
            await member.close_media()
            member.session = secrets.token_hex(16)
            log.info("user %s: %s (config %s)", member.user_id, name, args[0] if args else "none")
            member.emit("ReJoinedVoice" if retry else "JoinedVoice",
                        "default", member.number, member.session, self.name)
            self.turn_auth(member)
        elif name == "UpdateTurnAuthInfoRequest":
            self.turn_auth(member)
        elif name == "PublishingHandshakeInitiated":
            await self.publish(member, args[0], args[1])
        elif name == "PublishingHandshakeInitiatedWithBothSdp":
            await self.publish(member, args[1], args[2])          # (compressed, full, mute, session, mode)
        elif name == "SubscriptionHandshakeAcked":
            await self.subscribe_ack(member, args[0], args[1], args[2])
            await self.reconcile()
        elif name == "PublishStateChange":
            member.muted = args[0] == MUTED
            self.announce_mute(member)
        elif name == "SubscribeStateChange":
            ids = read_user_ids(args[1])
            if args[0] == MUTED:
                member.local_mutes |= ids
            else:
                member.local_mutes -= ids
        elif name == "RelayCandidatesGathered":
            await self.add_candidates(member, args[1], args[0])
        else:
            log.info("user %s: unhandled voice event %s", member.user_id, name)

    def turn_auth(self, member):
        if TURN_URI:
            username, password = turn_credentials()
            member.emit("UserTurnAuth", member.session, username, password,
                        TURN_TTL, [TURN_URI])


# ---- a minimal STUN/TURN server -----------------------------------------------
# The 0.742 client only accepts "turn:" server addresses. This relays to one place
# only, the voice relay on this same machine, and only for credentials issued here.
TURN_REALM = "seashell"
TURN_TTL = 86400
TURN_MAX_ALLOCATIONS = 256
TURN_USERS = {}                  # username -> (password, expiry)


def turn_credentials():
    now = time.time()
    for name in [n for n, (_, until) in TURN_USERS.items() if until < now]:
        del TURN_USERS[name]
    username, password = secrets.token_hex(8), secrets.token_hex(16)
    TURN_USERS[username] = (password, now + TURN_TTL)
    return username, password


def turn_data_indication(peer, data):
    """RFC 5766 Data Indication; aioice does not encode the TURN DATA attribute."""
    cookie = 0x2112A442
    transaction = secrets.token_bytes(12)
    ip = socket.inet_aton(peer[0])
    xor_ip = bytes(a ^ b for a, b in zip(ip, struct.pack("!I", cookie)))
    peer_value = struct.pack("!BBH", 0, 1, peer[1] ^ (cookie >> 16)) + xor_ip
    attrs = struct.pack("!HH", 0x0012, len(peer_value)) + peer_value
    attrs += struct.pack("!HH", 0x0013, len(data)) + data
    attrs += b"\0" * ((4 - len(data) % 4) % 4)
    return struct.pack("!HHI", 0x0017, len(attrs), cookie) + transaction + attrs


def turn_data_attribute(raw):
    """The DATA attribute of a Send indication. aioice does not know attribute 0x0013 and drops it while parsing,
    which made every Send indication (the way browsers talk before their channel is bound) vanish silently."""
    offset = 20
    while offset + 4 <= len(raw):
        kind, length = struct.unpack_from("!HH", raw, offset)
        if kind == 0x0013:
            return raw[offset + 4:offset + 4 + length]
        offset += 4 + length + (-length % 4)
    return None


class Allocation(asyncio.DatagramProtocol):
    """The public side of one client's allocation."""

    def __init__(self, server, client, username):
        self.server, self.client, self.username = server, client, username
        self.transport = None
        self.expiry = 0.0
        self.permitted = False
        self.channels = {}           # channel number -> peer
        self.numbers = {}            # peer -> channel number
        self.reply = None            # (transaction id, bytes) of the Allocate answer

    def connection_made(self, transport):
        self.transport = transport

    def datagram_received(self, data, addr):
        if not self.permitted or addr[0] != self.server.host:
            return
        number = self.numbers.get(addr[:2])
        if number is not None:
            self.server.transport.sendto(struct.pack("!HH", number, len(data)) + data, self.client)
            return
        self.server.transport.sendto(turn_data_indication(addr[:2], data), self.client)

    def close(self):
        if self.transport:
            self.transport.close()


class Turn(asyncio.DatagramProtocol):
    def __init__(self, host):
        self.host = host
        self.allocations = {}        # client address -> Allocation
        self.nonce = secrets.token_hex(16)
        self.noted = {}
        self.transport = None

    def connection_made(self, transport):
        self.transport = transport

    def datagram_received(self, data, addr):
        try:
            self.handle(data, addr)
        except (ValueError, KeyError, TypeError, struct.error):
            return

    def note(self, what, addr):
        # once a minute per sender and kind; the sender itself is never written
        now = time.time()
        if now - self.noted.get((addr, what), 0) < 60 or len(self.noted) > 4096:
            return
        self.noted[(addr, what)] = now
        log.info("turn: %s%s", what, " (from this server)" if addr[0] == self.host else " (from outside)")

    def sweep(self):
        now = time.time()
        for client in [c for c, a in self.allocations.items() if a.expiry < now]:
            self.allocations.pop(client).close()

    def answer(self, request, addr, attributes=None, key=None, error=None):
        reply = stun.Message(message_method=request.message_method,
                             message_class=stun.Class.ERROR if error else stun.Class.RESPONSE,
                             transaction_id=request.transaction_id)
        if error:
            reply.attributes["ERROR-CODE"] = error
        reply.attributes.update(attributes or {})
        if key:
            reply.add_message_integrity(key)
        data = bytes(reply)
        self.transport.sendto(data, addr)
        return data

    def handle(self, data, addr):
        allocation = self.allocations.get(addr)
        if len(data) >= 4 and 0x40 <= data[0] <= 0x7f:             # ChannelData
            number, length = struct.unpack("!HH", data[:4])
            if allocation and number in allocation.channels and length <= len(data) - 4:
                allocation.transport.sendto(data[4:4 + length], allocation.channels[number])
            return
        request = stun.parse_message(data)
        method = request.message_method
        if request.message_class == stun.Class.INDICATION:
            if method == stun.Method.SEND and allocation and allocation.permitted:
                peer = request.attributes["XOR-PEER-ADDRESS"]
                payload = turn_data_attribute(data)
                if peer[0] == self.host and payload:
                    allocation.transport.sendto(payload, peer[:2])
            return
        if request.message_class != stun.Class.REQUEST:
            return
        self.note("%s request%s" % (method.name, " with password" if "MESSAGE-INTEGRITY" in request.attributes else ""), addr)
        if method == stun.Method.BINDING:
            self.answer(request, addr, {"XOR-MAPPED-ADDRESS": addr[:2]})
            return

        challenge = {"REALM": TURN_REALM, "NONCE": self.nonce.encode()}
        username = request.attributes.get("USERNAME")
        user = TURN_USERS.get(username)
        if "MESSAGE-INTEGRITY" not in request.attributes or not user or user[1] < time.time():
            self.answer(request, addr, challenge, error=(401, "Unauthorized"))
            return
        key = turn.make_integrity_key(username, TURN_REALM, user[0])
        try:
            stun.parse_message(data, integrity_key=key)
        except ValueError:
            self.answer(request, addr, challenge, error=(401, "Unauthorized"))
            return
        self.sweep()
        allocation = self.allocations.get(addr)
        if allocation and allocation.username != username:
            self.answer(request, addr, key=key, error=(441, "Wrong Credentials"))
        elif method == stun.Method.ALLOCATE:
            asyncio.ensure_future(self.allocate(request, addr, username, key))
        elif allocation is None:
            self.answer(request, addr, key=key, error=(437, "Allocation Mismatch"))
        elif method == stun.Method.REFRESH:
            lifetime = min(request.attributes.get("LIFETIME", 600), 3600)
            allocation.expiry = time.time() + lifetime
            self.answer(request, addr, {"LIFETIME": lifetime}, key)
            if lifetime == 0:
                self.allocations.pop(addr).close()
        elif method in (stun.Method.CREATE_PERMISSION, stun.Method.CHANNEL_BIND):
            peer = request.attributes["XOR-PEER-ADDRESS"]
            if peer[0] != self.host:
                self.answer(request, addr, key=key, error=(403, "Forbidden"))
                return
            if method == stun.Method.CHANNEL_BIND:
                number = request.attributes["CHANNEL-NUMBER"]
                if not 0x4000 <= number <= 0x7ffe or len(allocation.channels) >= 32:
                    self.answer(request, addr, key=key, error=(400, "Bad Request"))
                    return
                allocation.channels[number] = peer[:2]
                allocation.numbers[peer[:2]] = number
            allocation.permitted = True
            self.answer(request, addr, key=key)

    async def allocate(self, request, addr, username, key):
        current = self.allocations.get(addr)
        if current:                  # a retransmission gets the same answer again
            if current.reply and current.reply[0] == request.transaction_id:
                self.transport.sendto(current.reply[1], addr)
            elif current.reply:
                self.answer(request, addr, key=key, error=(437, "Allocation Mismatch"))
            return
        if request.attributes.get("REQUESTED-TRANSPORT") != 0x11000000:
            self.answer(request, addr, key=key, error=(442, "Unsupported Transport Protocol"))
            return
        if len(self.allocations) >= TURN_MAX_ALLOCATIONS:
            self.answer(request, addr, key=key, error=(486, "Allocation Quota Reached"))
            return
        allocation = self.allocations[addr] = Allocation(self, addr, username)
        lifetime = min(max(request.attributes.get("LIFETIME", 600), 60), 3600)
        allocation.expiry = time.time() + lifetime
        await asyncio.get_running_loop().create_datagram_endpoint(lambda: allocation, local_addr=(self.host, 0))
        port = allocation.transport.get_extra_info("sockname")[1]
        allocation.reply = (request.transaction_id, self.answer(request, addr, {
            "XOR-RELAYED-ADDRESS": (self.host, port), "XOR-MAPPED-ADDRESS": addr[:2],
            "LIFETIME": lifetime}, key))
        log.info("turn: allocation opened (%d active)", len(self.allocations))


# ---- client voice telemetry ---------------------------------------------------
# The web server hands the client's counter posts here. Only the names of voice and
# audio counters are written down, never the post itself.
TELEMETRY_NAME = re.compile(r"[A-Za-z0-9_.-]{0,80}(?:[Vv]oice|[Ww]eb[Rr]tc|WebRTC|TurnAuth|[Mm]icrophone|AudioDevice|PeerConnection|IceCandidate|RtcIo)[A-Za-z0-9_.-]{0,80}")
TELEMETRY_SEEN = {}


async def telemetry(request):
    try:
        body = (await request.content.read(262144)).decode("latin-1")
        for name in set(TELEMETRY_NAME.findall(unquote_plus(request.query_string) + " " + unquote_plus(body))[:60]):
            if time.time() - TELEMETRY_SEEN.get(name, 0) > 30 and len(TELEMETRY_SEEN) < 2000:
                TELEMETRY_SEEN[name] = time.time()
                log.info("client telemetry: %s", name)
    except Exception as error:
        log.info("client telemetry unreadable: %s", type(error).__name__)
    return web.Response(status=204)


async def start_telemetry():
    app = web.Application(client_max_size=262144)
    app.router.add_route("*", "/{tail:.*}", telemetry)
    runner = web.AppRunner(app, access_log=None)
    await runner.setup()
    await web.TCPSite(runner, "127.0.0.1", 5291).start()


# ---- HTTP control API (loopback only) -----------------------------------------
ROOMS = {}
TURN_URI = None


def position(value):
    if isinstance(value, list) and len(value) == 3 and all(isinstance(v, (int, float)) for v in value):
        return tuple(float(v) for v in value)
    return None


def find(request, member=True):
    room = ROOMS.get(request.match_info["room"])
    if room is None:
        raise web.HTTPNotFound()
    room.touched = time.monotonic()
    if not member:
        return room
    found = room.members.get(request.match_info["pid"])
    if found is None:
        raise web.HTTPNotFound()
    return room, found


async def create_room(request):
    name = request.match_info["room"]
    ROOMS.setdefault(name, Room(name)).touched = time.monotonic()
    return web.json_response({})


async def renew_room(request):
    find(request, member=False)
    return web.json_response({})


async def close_room(room):
    ROOMS.pop(room.name, None)
    members, room.members = list(room.members.values()), {}
    for member in members:
        await member.close_media()


async def delete_room(request):
    room = ROOMS.get(request.match_info["room"])
    if room:
        await close_room(room)
    return web.json_response({})


async def add_member(request):
    room = find(request, member=False)
    pid = request.match_info["pid"]
    body = await request.json()
    if body.get("authorized") is not True or body.get("consented") is not True:
        raise web.HTTPForbidden()
    if pid not in room.members and len(room.members) >= MAX_PARTICIPANTS:
        raise web.HTTPTooManyRequests()
    old = room.members.pop(pid, None)
    if old:
        await old.close_media()
    room.numbers += 1
    member = Participant(room, pid, int(body["userId"]), room.numbers)
    member.position = position(body.get("position"))
    member.blocked = {int(v) for v in body.get("blocked", [])}
    room.members[pid] = member
    log.info("user %s joined a voice room (%d in room)", member.user_id, len(room.members))
    return web.json_response({})


async def patch_member(request):
    room, member = find(request)
    body = await request.json()
    if "position" in body:
        member.position = position(body["position"])
    if "blocked" in body:
        member.blocked = {int(v) for v in body["blocked"]}
        await room.reconcile()
    return web.json_response({})


async def delete_member(request):
    room = find(request, member=False)
    member = room.members.pop(request.match_info["pid"], None)
    if member:
        await member.close_media()
        log.info("user %s left voice (%d frames received)", member.user_id, member.heard_frames)
        await room.reconcile()
    return web.json_response({})


async def member_event(request):
    room, member = find(request)
    body = await request.json()
    try:
        await room.event(member, body["event"], body.get("args", []))
    except Exception as error:
        log.warning("user %s: %s failed: %s: %s", member.user_id, body.get("event"),
                    type(error).__name__, str(error)[:200])
        member.emit("VoiceSetupFailed", 0, "relay_error", member.session)
    return web.json_response({"events": room.drain()})


async def tick(request):
    room = find(request, member=False)
    await room.reconcile()
    return web.json_response({"events": room.drain()})


async def health(request):
    return web.json_response({"rooms": len(ROOMS), "participants": sum(len(r.members) for r in ROOMS.values())})


def application(key):
    @web.middleware
    async def auth(request, handler):
        given = request.headers.get("Authorization", "")
        if not secrets.compare_digest(given, "Bearer " + key):
            raise web.HTTPUnauthorized()
        return await handler(request)

    app = web.Application(middlewares=[auth], client_max_size=512 * 1024)
    app.router.add_get("/health", health)
    app.router.add_post("/rooms/{room}", create_room)
    app.router.add_patch("/rooms/{room}", renew_room)
    app.router.add_delete("/rooms/{room}", delete_room)
    app.router.add_post("/rooms/{room}/participants/{pid}", add_member)
    app.router.add_patch("/rooms/{room}/participants/{pid}", patch_member)
    app.router.add_delete("/rooms/{room}/participants/{pid}", delete_member)
    app.router.add_post("/rooms/{room}/native/participants/{pid}/events", member_event)
    app.router.add_post("/rooms/{room}/native/tick", tick)
    return app


async def run(args):
    global TURN_URI
    with open(args.key_file, encoding="ascii") as handle:
        key = handle.read().strip()
    if len(key) < 32:
        raise SystemExit("the relay key must be at least 32 characters")
    if args.port == 5290:
        await start_telemetry()
    if args.stun_host:
        await asyncio.get_running_loop().create_datagram_endpoint(
            lambda: Turn(args.stun_host), local_addr=(args.stun_host, args.stun_port))
        TURN_URI = "turn:%s:%d?transport=udp" % (args.stun_host, args.stun_port)
    runner = web.AppRunner(application(key), access_log=None)
    await runner.setup()
    await web.TCPSite(runner, "127.0.0.1", args.port).start()
    log.info("voice relay listening on 127.0.0.1:%d", args.port)
    while True:
        await asyncio.sleep(30)
        for room in list(ROOMS.values()):
            if time.monotonic() - room.touched > ROOM_TTL:
                log.info("closing an abandoned room")
                await close_room(room)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=5290)
    parser.add_argument("--key-file", required=True)
    parser.add_argument("--stun-host", default="")
    parser.add_argument("--stun-port", type=int, default=3478)
    parser.add_argument("--log-file", default=None)
    options = parser.parse_args()
    logging.basicConfig(level=logging.WARNING, filename=options.log_file,
                        format="%(asctime)s %(levelname)s %(message)s")
    log.setLevel(logging.INFO)
    asyncio.run(run(options))
