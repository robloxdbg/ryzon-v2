using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

[DbContext(typeof(AppDb))]
[Migration("20261202160000_PurchasedBundleOutfits")]
public class PurchasedBundleOutfits : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE user_outfits ADD COLUMN "SourceBundleId" bigint NULL;
        ALTER TABLE user_outfits ADD CONSTRAINT "FK_user_outfits_catalog_items_SourceBundleId" FOREIGN KEY ("SourceBundleId") REFERENCES catalog_items("Id") ON DELETE CASCADE;
        ALTER TABLE user_outfits ADD COLUMN "BodyColor3s" text[] NULL;
        CREATE UNIQUE INDEX "IX_user_outfits_SourceBundleId" ON user_outfits ("SourceBundleId");
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        ALTER TABLE user_outfits DROP COLUMN "BodyColor3s";
        ALTER TABLE user_outfits DROP COLUMN "SourceBundleId";
        """);
}
