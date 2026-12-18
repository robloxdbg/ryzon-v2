using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Rbx.Api.Data.Migrations;
[DbContext(typeof(AppDb))]
[Migration("20261201040000_EconomyAccounts")]
public class EconomyAccounts : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE economy_accounts (
          "UserId" bigint PRIMARY KEY REFERENCES users("Id") ON DELETE CASCADE,
          "LastDailyClaimAt" timestamptz NULL, "DailyStreak" integer NOT NULL DEFAULT 0,
          "PlusPeriodStart" timestamptz NULL, "PlusPaidThisPeriod" integer NOT NULL DEFAULT 0,
          "DiscordId" text UNIQUE NULL, "LinkCodeHash" text UNIQUE NULL, "LinkCodeExpiresAt" timestamptz NULL,
          "DiscordMember" boolean NOT NULL DEFAULT false, "DiscordBooster" boolean NOT NULL DEFAULT false,
          "DiscordVerifiedAt" timestamptz NULL
        );
        """);
    protected override void Down(MigrationBuilder m) => m.DropTable("economy_accounts");
}
