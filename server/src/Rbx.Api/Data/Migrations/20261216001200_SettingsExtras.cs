using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Settings redesign / Discord display (Site/SettingsExtras/DiscordDisplay.cs): discord_profiles as a real table with a refresh time.
[DbContext(typeof(AppDb))]
[Migration("20261216001200_SettingsExtras")]
public class SettingsExtrasTables : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.DiscordDisplayController.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("""ALTER TABLE discord_profiles DROP COLUMN IF EXISTS "UpdatedAt";""");
}
