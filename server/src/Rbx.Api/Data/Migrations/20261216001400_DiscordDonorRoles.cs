using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Discord donor tier roles: per-user role floor that Donors.TotalCentsAsync takes the max with (Infrastructure/Donors.cs).
[DbContext(typeof(AppDb))]
[Migration("20261216001400_DiscordDonorRoles")]
public class DiscordDonorRoles : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Infrastructure.Donors.DiscordSchema);
    protected override void Down(MigrationBuilder m) => m.Sql("DROP TABLE IF EXISTS discord_donor_cents;");
}
