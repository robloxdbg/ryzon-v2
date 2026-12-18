using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Rbx.Api.Data.Migrations;
[DbContext(typeof(AppDb))]
[Migration("20261201050000_PlusTiers")]
public class PlusTiers : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE premium_memberships DROP CONSTRAINT ck_premium_tier;
        UPDATE premium_memberships SET "Tier"=150, "RenewalEnabled"=false WHERE "Tier" NOT IN (150,2000);
        ALTER TABLE premium_memberships ADD CONSTRAINT ck_premium_tier CHECK ("Tier" IN (150,2000));
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        ALTER TABLE premium_memberships DROP CONSTRAINT ck_premium_tier;
        UPDATE premium_memberships SET "Tier"=450;
        ALTER TABLE premium_memberships ADD CONSTRAINT ck_premium_tier CHECK ("Tier" IN (450,1000,2200));
        """);
}
