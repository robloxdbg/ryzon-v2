using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Ryzon Value: precomputed item/player summaries, daily item history and staff value overrides (Site/Value/ValueData.cs).
[DbContext(typeof(AppDb))]
[Migration("20261216001100_RyzonValue")]
public class RyzonValueTables : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.Value.ValueStore.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DROP TABLE IF EXISTS value_overrides; DROP TABLE IF EXISTS value_player_daily; DROP TABLE IF EXISTS value_players; DROP TABLE IF EXISTS value_item_daily; DROP TABLE IF EXISTS value_items;
        DROP INDEX IF EXISTS ix_user_assets_collectible_user; DROP INDEX IF EXISTS ix_resale_sales_created;
        """);
}
