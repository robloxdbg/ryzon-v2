using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Weekly Discord boost rewards: per-user boost start and paid-through time (Site/BoostRewards.cs).
[DbContext(typeof(AppDb))]
[Migration("20261216001410_BoostRewards")]
public class BoostRewards : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.BoostRewards.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("DROP TABLE IF EXISTS discord_boost_rewards;");
}
