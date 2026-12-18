using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Redeem code redemption requirement (null = everyone); see Site/RedeemController.cs.
[DbContext(typeof(AppDb))]
[Migration("20261216001500_RedeemRequirements")]
public class RedeemRequirements : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.RedeemController.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("""ALTER TABLE redeem_codes DROP COLUMN IF EXISTS "Requirement";""");
}
