using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Profile Collections: the items a user added to their profile from the item page.
[DbContext(typeof(AppDb))]
[Migration("20261208120000_ProfileShowcase")]
public class ProfileShowcaseTable : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        CREATE TABLE profile_showcase (
            "UserId" bigint NOT NULL REFERENCES users ("Id") ON DELETE CASCADE,
            "CatalogItemId" bigint NOT NULL REFERENCES catalog_items ("Id") ON DELETE CASCADE,
            "AddedAt" timestamp with time zone NOT NULL,
            PRIMARY KEY ("UserId", "CatalogItemId")
        );
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("DROP TABLE profile_showcase;");
}
