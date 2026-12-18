"""Ryzon Discord bot.

Links Discord accounts to Ryzon, keeps member/booster status fresh for the
website (daily rewards, Boost Plus, 2FA DMs).

Talks to the Rbx.Api bot endpoints:
    GET  /v1/discord/bot/accounts?after=<userId>
    POST /v1/discord/bot/verify
Both require `Authorization: Bearer $RYZON_BOT_SECRET` (Discord:BotApiSecret).
"""

import asyncio
import io
import logging
import os
import sys
from datetime import datetime, timezone
from urllib.parse import urlencode

import aiohttp
import discord
from discord import app_commands
from discord.ext import commands, tasks

logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s %(message)s")
log = logging.getLogger("ryzon-bot")

API = os.environ.get("RYZON_API_BASE", "http://127.0.0.1:12001").rstrip("/")
SECRET = os.environ.get("RYZON_BOT_SECRET", "")
TOKEN = os.environ.get("DISCORD_BOT_TOKEN", "")
GUILD_ID = int(os.environ.get("DISCORD_GUILD_ID", "0") or 0)
BOOSTER_ROLE_ID = int(os.environ.get("DISCORD_BOOSTER_ROLE_ID", "0") or 0)
SYNC_MINUTES = int(os.environ.get("SYNC_MINUTES", "3"))
SITE = os.environ.get("RYZON_SITE", "https://ryzon.wtf")
WEBHOOK = os.environ.get("DISCORD_WEBHOOK_URL", "")


def now_iso() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")


def is_booster(member: discord.Member | None) -> bool:
    if member is None:
        return False
    if member.premium_since is not None:
        return True
    return bool(BOOSTER_ROLE_ID) and any(r.id == BOOSTER_ROLE_ID for r in member.roles)


def error_text(body) -> str:
    if isinstance(body, dict):
        errors = body.get("errors")
        if isinstance(errors, list) and errors and isinstance(errors[0], dict):
            return str(errors[0].get("message") or "Request failed.")
        if body.get("message"):
            return str(body["message"])
    return "Request failed."


class Api:
    def __init__(self) -> None:
        self._session: aiohttp.ClientSession | None = None

    async def session(self) -> aiohttp.ClientSession:
        if self._session is None or self._session.closed:
            self._session = aiohttp.ClientSession(
                timeout=aiohttp.ClientTimeout(total=20),
                headers={"Authorization": f"Bearer {SECRET}"},
            )
        return self._session

    async def close(self) -> None:
        if self._session and not self._session.closed:
            await self._session.close()

    async def get(self, path: str):
        s = await self.session()
        async with s.get(API + path) as r:
            try:
                return r.status, await r.json(content_type=None)
            except Exception:
                return r.status, {}

    async def post(self, path: str, payload: dict):
        s = await self.session()
        async with s.post(API + path, json=payload) as r:
            try:
                return r.status, await r.json(content_type=None)
            except Exception:
                return r.status, {}


api = Api()
intents = discord.Intents.default()
intents.members = True
bot = commands.Bot(command_prefix="!ryzon ", intents=intents)
GUILD = discord.Object(id=GUILD_ID) if GUILD_ID else None


async def push(member: discord.Member | None, *, present: bool = True, code: str | None = None):
    """Report one member's state to the API. Returns (status, body)."""
    if member is None:
        return 0, {}
    payload = {
        "discordId": str(member.id),
        "isMember": present,
        "isBooster": present and is_booster(member),
        "observedAt": now_iso(),
    }
    if code:
        payload["code"] = code
    return await api.post("/v1/discord/bot/verify", payload)


async def notify(text: str) -> None:
    """Post to the Ryzon channel webhook. Never raises."""
    if not WEBHOOK:
        return
    try:
        s = await api.session()
        async with s.post(WEBHOOK, json={"content": text, "allowed_mentions": {"parse": []}}) as r:
            if r.status >= 400:
                log.warning("webhook post failed: %s", r.status)
    except Exception as exc:
        log.warning("webhook post failed: %s", exc)


async def resolve_member(guild: discord.Guild | None, discord_id: str) -> discord.Member | None:
    if guild is None or not discord_id.isdigit():
        return None
    member = guild.get_member(int(discord_id))
    if member is not None:
        return member
    try:
        return await guild.fetch_member(int(discord_id))
    except (discord.NotFound, discord.HTTPException):
        return None


@bot.event
async def on_ready() -> None:
    log.info("logged in as %s (%s)", bot.user, bot.user.id if bot.user else "?")
    if GUILD is not None:
        try:
            synced = await bot.tree.sync(guild=GUILD)
            log.info("synced %d slash commands to guild %s", len(synced), GUILD_ID)
        except discord.HTTPException as exc:
            log.warning("slash command sync failed: %s", exc)
    if not sweep.is_running():
        sweep.start()


@bot.event
async def on_member_join(member: discord.Member) -> None:
    status, body = await push(member)
    log.info("join sync %s -> %s %s", member.id, status, "" if status < 400 else error_text(body))


@bot.event
async def on_member_remove(member: discord.Member) -> None:
    status, body = await push(member, present=False)
    log.info("leave sync %s -> %s %s", member.id, status, "" if status < 400 else error_text(body))


@bot.event
async def on_member_update(before: discord.Member, after: discord.Member) -> None:
    if before.premium_since == after.premium_since and [r.id for r in before.roles] == [r.id for r in after.roles]:
        return
    status, body = await push(after)
    log.info("update sync %s -> %s %s", after.id, status, "" if status < 400 else error_text(body))
    if before.premium_since is None and after.premium_since is not None:
        await notify(f"<@{after.id}> started boosting the server — Boost Plus is active.")


@tasks.loop(minutes=SYNC_MINUTES)
async def sweep() -> None:
    """Refresh member/booster state for every linked account."""
    guild = bot.get_guild(GUILD_ID) if GUILD_ID else None
    if guild is None:
        log.warning("sweep skipped: guild %s not available", GUILD_ID)
        return
    after, checked, failed = 0, 0, 0
    while True:
        status, rows = await api.get(f"/v1/discord/bot/accounts?after={after}")
        if status != 200 or not isinstance(rows, list):
            log.warning("sweep: account page failed with %s %s", status, error_text(rows))
            break
        if not rows:
            break
        for row in rows:
            after = int(row.get("userId") or after)
            member = await resolve_member(guild, str(row.get("discordId") or ""))
            if member is None:
                continue
            st, body = await push(member)
            checked += 1
            if st >= 400:
                failed += 1
                log.warning("sweep: %s failed with %s %s", member.id, st, error_text(body))
        if len(rows) < 500:
            break
    log.info("sweep finished: checked=%d failed=%d", checked, failed)


@sweep.before_loop
async def before_sweep() -> None:
    await bot.wait_until_ready()
    await asyncio.sleep(15)


@bot.tree.command(name="link", description="Link your Ryzon account using the code from the website", guild=GUILD)
@app_commands.describe(code="The code shown on ryzon.wtf (Settings > Connections)")
async def link(interaction: discord.Interaction, code: str) -> None:
    await interaction.response.defer(ephemeral=True)
    member = interaction.user if isinstance(interaction.user, discord.Member) else None
    if member is None:
        await interaction.followup.send("Run this inside the Ryzon server.", ephemeral=True)
        return
    status, body = await push(member, code=code.strip().upper())
    if status == 200:
        await interaction.followup.send(
            f"Linked to Ryzon. Booster perks: **{'active' if body.get('booster') else 'not detected'}**.",
            ephemeral=True,
        )
        await notify(f"<@{member.id}> linked their Discord to Ryzon.")
        return
    if status in (400, 409):
        await interaction.followup.send(error_text(body), ephemeral=True)
        return
    log.warning("link failed: %s %s", status, body)
    await interaction.followup.send("Ryzon could not complete the link. Try again in a moment.", ephemeral=True)


@bot.tree.command(name="lookup", description="Look up a Ryzon profile by username or user id", guild=GUILD)
@app_commands.describe(query="Ryzon username, display name, or numeric user id", post="Also post the card to this channel")
async def lookup(interaction: discord.Interaction, query: str, post: bool = False) -> None:
    await interaction.response.defer()
    params = {"userId": query} if query.strip().isdigit() else {"username": query.strip().lstrip("@")}
    if post:
        params["webhook"] = "true"
    status, body = await api.get("/v1/discord/bot/lookup?" + urlencode(params))
    if status == 404:
        await interaction.followup.send(f"No Ryzon user matches **{query}**.", ephemeral=True)
        return
    if status != 200 or not isinstance(body, dict) or "embed" not in body:
        await interaction.followup.send("Lookup failed: " + error_text(body), ephemeral=True)
        return
    try:
        embed = discord.Embed.from_dict(body["embed"])
    except Exception:
        await interaction.followup.send("Lookup returned an unreadable card.", ephemeral=True)
        return
    file = None
    thumb = body.get("headshotUrl")
    if thumb:
        try:
            s = await api.session()
            async with s.get(thumb) as r:
                if r.status == 200:
                    file = discord.File(io.BytesIO(await r.read()), filename="headshot.png")
                    embed.set_thumbnail(url="attachment://headshot.png")
        except Exception as exc:
            log.warning("lookup headshot fetch failed: %s", exc)
    await interaction.followup.send(embed=embed, file=file)


@bot.tree.command(name="status", description="Show your Ryzon link, member and booster status", guild=GUILD)
async def status_cmd(interaction: discord.Interaction) -> None:
    await interaction.response.defer(ephemeral=True)
    member = interaction.user if isinstance(interaction.user, discord.Member) else None
    if member is None:
        await interaction.followup.send("Run this inside the Ryzon server.", ephemeral=True)
        return
    st, body = await push(member)
    linked = st == 200
    lines = [
        f"Linked: **{'yes' if linked else 'no'}**",
        "Member: **yes**",
        f"Booster: **{'yes' if is_booster(member) else 'no'}**",
    ]
    if linked and body.get("userId"):
        lines.append(f"Ryzon user id: `{body['userId']}`")
    if not linked:
        lines.append(f"Link at {SITE} → Settings → Connections.")
    await interaction.followup.send("\n".join(lines), ephemeral=True)


def main() -> None:
    missing = [name for name, value in (
        ("DISCORD_BOT_TOKEN", TOKEN),
        ("RYZON_BOT_SECRET", SECRET),
        ("DISCORD_GUILD_ID", str(GUILD_ID) if GUILD_ID else ""),
    ) if not value]
    if missing:
        print("missing required environment: " + ", ".join(missing), file=sys.stderr)
        raise SystemExit(2)
    if len(SECRET) < 32:
        print("RYZON_BOT_SECRET must be at least 32 characters (Discord:BotApiSecret)", file=sys.stderr)
        raise SystemExit(2)
    bot.run(TOKEN, log_handler=None)


if __name__ == "__main__":
    main()
