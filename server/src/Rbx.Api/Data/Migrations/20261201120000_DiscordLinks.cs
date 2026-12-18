using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

[DbContext(typeof(AppDb))]
[Migration("20261201120000_DiscordLinks")]
public class DiscordLinks : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE IF NOT EXISTS economy_accounts (
          "UserId" bigint PRIMARY KEY REFERENCES users("Id") ON DELETE CASCADE,
          "DiscordId" text UNIQUE NULL,
          "DiscordMember" boolean NOT NULL DEFAULT false,
          "DiscordBooster" boolean NOT NULL DEFAULT false,
          "DiscordVerifiedAt" timestamptz NULL
        );
        """);

    protected override void Down(MigrationBuilder m) => m.Sql("""DROP TABLE IF EXISTS economy_accounts;""");
}
