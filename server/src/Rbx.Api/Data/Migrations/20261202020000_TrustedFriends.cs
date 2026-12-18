using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Rbx.Api.Data.Migrations;
[DbContext(typeof(AppDb))]
[Migration("20261202020000_TrustedFriends")]
public class TrustedFriends : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("CREATE TABLE IF NOT EXISTS trusted_friends (\"UserId\" bigint NOT NULL, \"FriendId\" bigint NOT NULL, \"Accepted\" boolean NOT NULL DEFAULT false, \"CreatedAt\" timestamp with time zone NOT NULL DEFAULT now(), PRIMARY KEY (\"UserId\", \"FriendId\"), CHECK (\"UserId\" <> \"FriendId\"));");
    protected override void Down(MigrationBuilder m) => m.Sql("DROP TABLE IF EXISTS trusted_friends;");
}
