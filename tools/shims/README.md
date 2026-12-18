# Small services in front of the API (Linux box)

They run beside the website so a website deploy does not remove them.

- `widgetshim.py` (127.0.0.1:12003): fills the app catalog tab's empty widget, drops taken-down items from catalog lists
  (their details route answers 404 and the app then wipes the list) and replaces nulls in item details.
  The proper fix for the taken-down items belongs in the website's catalog queries.
- `groupup.py` (127.0.0.1:12004): Party (squad) API stub with in-memory squads. The app accepts the squad and shows
  "Connecting"; party voice itself is not built.

Install: copy the `.py` to `/opt/ryzon/`, the `.service` to `/etc/systemd/system/`, add the blocks from
`Caddyfile.snippet` before the `@create` host and restart caddy.
