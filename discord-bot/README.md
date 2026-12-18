# Ryzon Discord bot

The website half of the Discord integration already exists in `Rbx.Api`
(`/auth/discord`, `/v1/discord/bot/*`, DM 2FA, daily rewards, Boost Plus).
This directory is the missing half: the bot process that links accounts and
keeps member/booster state fresh.

## What it does

| Piece | Where it lives |
|---|---|
| OAuth "Verify with Discord" button, sign-up gate | `Site/DiscordController.cs`, `Controllers/AuthController.cs` |
| Member / Booster flags, 30 min cache | `Site/DiscordToken.cs` |
| Daily rewards, Boost Plus (2,000 Robux / month for boosters) | `Site/EconomyController.cs` |
| 2FA codes and link codes by DM | `Site/DiscordDm.cs`, `Site/DiscordDmCodes.cs` |
| Bot API (`accounts`, `verify`) | `Site/EconomyController.cs` |
| **The bot** | `discord-bot/bot.py` (this folder) |

Bot responsibilities:

- `/link <code>` — links the Discord account to the Ryzon account that owns the code
- `/lookup <username|id> [post]` — profile card from `GET /v1/discord/bot/lookup`
  (badges, headshot, groups, presence); `post:true` also posts it to the channel webhook
- `/status` — shows link, member and booster state
- on join / leave / role change — pushes the member's state immediately
- every `SYNC_MINUTES` — sweeps every linked account and refreshes member/booster flags
- posts to `DISCORD_WEBHOOK_URL` when someone links and when a member starts boosting
  (keep this **under 5 minutes**: the API treats a member as fresh for 5 minutes, so a
  slower sweep would let booster perks flicker off between runs)

Booster detection uses `premium_since` (real Discord boosting) and falls back to
the configured booster role id.

## Configuration

API side (`/opt/ryzon/api.env`):

```ini
Discord__ClientId=...
Discord__ClientSecret=...
Discord__BotToken=...
Discord__BotApiSecret=<32+ random chars, same value as RYZON_BOT_SECRET>
Discord__GuildId=1363553262682378422
Discord__BoosterRoleId=1568275706084073665
Discord__InviteUrl=https://discord.gg/qJT2P7JsNg
Discord__RedirectUri=https://ryzon.wtf/auth/discord/callback
```

Bot side (`/opt/ryzon/discord-bot/bot.env`, see `bot.env.example`):

```ini
DISCORD_BOT_TOKEN=...
RYZON_BOT_SECRET=...            # must equal Discord__BotApiSecret
DISCORD_GUILD_ID=1363553262682378422
DISCORD_BOOSTER_ROLE_ID=1568275706084073665
RYZON_API_BASE=http://127.0.0.1:12001
DISCORD_WEBHOOK_URL=...
```

## Discord application setup

1. https://discord.com/developers/applications → the Ryzon application
2. **OAuth2** → redirect `https://ryzon.wtf/auth/discord/callback`, scopes `identify`, `guilds.members.read`
3. **Bot** → enable **Server Members Intent**; permissions: View Channels, Send Messages, Manage Roles
4. Invite the bot with the `bot` + `applications.commands` scopes

## Install on the server

```bash
sudo useradd --system --home /opt/ryzon/discord-bot --shell /usr/sbin/nologin ryzon 2>/dev/null || true
sudo mkdir -p /opt/ryzon/discord-bot
sudo cp bot.py requirements.txt bot.env.example /opt/ryzon/discord-bot/
sudo cp bot.env.example /opt/ryzon/discord-bot/bot.env   # then edit
sudo python3 -m venv /opt/ryzon/discord-bot/.venv
sudo /opt/ryzon/discord-bot/.venv/bin/pip install -r /opt/ryzon/discord-bot/requirements.txt
sudo chown -R ryzon:ryzon /opt/ryzon/discord-bot
sudo cp ryzon-discord-bot.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now ryzon-discord-bot
journalctl -u ryzon-discord-bot -f
```

## Smoke test

```bash
# bot API reachable and authorized
curl -s -H "Authorization: Bearer $RYZON_BOT_SECRET" http://127.0.0.1:12001/v1/discord/bot/accounts | head
# website OAuth start redirects to discord.com instead of 400
curl -s -o /dev/null -w '%{http_code} %{redirect_url}\n' https://ryzon.wtf/auth/discord
```
