using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Owned usernames (Site/Usernames/OwnedUsernames.cs): owned_usernames, its guard trigger on users, and the backfill.
[DbContext(typeof(AppDb))]
[Migration("20261216000500_OwnedUsernames")]
public class OwnedUsernamesTable : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.OwnedUsernames.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DROP TRIGGER IF EXISTS owned_usernames_guard ON users;
        DROP FUNCTION IF EXISTS owned_usernames_guard();
        DROP TABLE IF EXISTS owned_usernames;
        """);
}
