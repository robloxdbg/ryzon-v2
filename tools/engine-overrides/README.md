# RyzonEngine CoreGui overrides

Copy this folder's `CoreGui/...` files into the engine's `engine/ExtraContent/ServerCoreGui/Overrides/` (same paths) on the
game server and restart the engine. The engine sends them to players in place of the bundled modules.

- `CoreGui/RobloxGui/Modules/PlayerList/Components/Presentation/PlayerNameTag.lua`: the engine's player list name tag
  plus a coloured badge after the name for players with the `RyzonBadgeColor` attribute (the pink badge from the
  Toolbox; the site's game add-on sets the attribute). The verified badge is drawn as before.

The admin icon needs no override: the engine's `PlayerIcon.lua` override already shows it for players with
`RyzonPlayerListAdminBadge`, which the game add-on sets for staff.
