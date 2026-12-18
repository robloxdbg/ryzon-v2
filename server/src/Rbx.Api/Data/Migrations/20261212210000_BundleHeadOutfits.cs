using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// A body bundle that carries a head (Headless Horseman) also has a head-only outfit for the avatar editor's Heads tab,
// like Roblox's "<bundle> Head" outfits. Additive: a nullable column, its foreign key and a unique index.
[DbContext(typeof(AppDb))]
[Migration("20261212210000_BundleHeadOutfits")]
public class BundleHeadOutfits : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.PurchasedBundleOutfits.HeadOutfitSchema);
    protected override void Down(MigrationBuilder m) => m.Sql("""ALTER TABLE user_outfits DROP COLUMN IF EXISTS "SourceHeadBundleId";""");
}
