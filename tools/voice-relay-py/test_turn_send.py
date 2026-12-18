"""Raw TURN check: allocate, permit, then talk to a local peer ONLY with Send indications (what browsers do before a channel bind)."""
import asyncio, os, socket, struct, sys, time
sys.argv = ["x"]; sys.path.insert(0, os.path.dirname(__file__))
import relay
from aioice import stun, turn
HOST = "103.60.12.127" if len(sys.argv) < 0 else os.environ.get("TURN_TEST_HOST", "127.0.0.1")

async def main():
    loop = asyncio.get_running_loop()
    relay.TURN_USERS["u"] = ("p", time.time() + 100)
    server = relay.Turn(HOST)
    await loop.create_datagram_endpoint(lambda: server, local_addr=(HOST, 34780))
    peer = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); peer.bind((HOST, 0)); peer.settimeout(3)
    cli = socket.socket(socket.AF_INET, socket.SOCK_DGRAM); cli.bind((HOST, 0)); cli.settimeout(3)
    key = turn.make_integrity_key("u", relay.TURN_REALM, "p")
    async def rpc(msg):
        cli.sendto(bytes(msg), (HOST, 34780))
        for _ in range(50):
            await asyncio.sleep(0.02)
            try: return stun.parse_message(cli.recv(4096))
            except socket.timeout: break
            except BlockingIOError: pass
    cli.setblocking(False)
    def req(method, attrs):
        m = stun.Message(message_method=method, message_class=stun.Class.REQUEST, transaction_id=os.urandom(12))
        m.attributes.update(attrs); return m
    first = await rpc(req(stun.Method.ALLOCATE, {"REQUESTED-TRANSPORT": 0x11000000}))
    nonce = first.attributes["NONCE"]
    auth = {"USERNAME": "u", "REALM": relay.TURN_REALM.encode() if False else relay.TURN_REALM, "NONCE": nonce}
    m = req(stun.Method.ALLOCATE, {"REQUESTED-TRANSPORT": 0x11000000, **auth}); m.add_message_integrity(key)
    got = await rpc(m); relayed = got.attributes["XOR-RELAYED-ADDRESS"]; print("allocated", relayed[1] > 0)
    m = req(stun.Method.CREATE_PERMISSION, {"XOR-PEER-ADDRESS": (HOST, peer.getsockname()[1]), **auth}); m.add_message_integrity(key)
    print("permission", (await rpc(m)).message_class.name)
    # client -> peer with a Send indication
    cookie = 0x2112A442; pp = peer.getsockname()[1]
    pv = struct.pack("!BBH", 0, 1, pp ^ (cookie >> 16)) + bytes(a ^ b for a, b in zip(socket.inet_aton(HOST), struct.pack("!I", cookie)))
    payload = b"hello-through-turn"
    attrs = struct.pack("!HH", 0x0012, len(pv)) + pv + struct.pack("!HH", 0x0013, len(payload)) + payload + b"\0" * (-len(payload) % 4)
    cli.sendto(struct.pack("!HHI", 0x0016, len(attrs), cookie) + os.urandom(12) + attrs, (HOST, 34780))
    await asyncio.sleep(0.3)
    try: data, src = peer.recvfrom(4096); ok = data == payload and src[1] == relayed[1]
    except socket.timeout: ok = False
    print("send-indication delivered:", ok)
    # peer -> client comes back as a Data indication
    peer.sendto(b"back", (HOST, relayed[1])); await asyncio.sleep(0.3)
    try: back = cli.recv(4096); print("data-indication back:", b"back" in back)
    except BlockingIOError: print("data-indication back: False")
    print("RESULT", "PASS" if ok else "FAIL")
asyncio.run(main())
