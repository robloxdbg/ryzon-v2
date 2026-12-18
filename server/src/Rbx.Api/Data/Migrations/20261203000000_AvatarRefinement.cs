using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

[DbContext(typeof(AppDb))]
[Migration("20261203000000_AvatarRefinement")]
public class AvatarRefinement : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("""
        ALTER TABLE user_worn_items ADD COLUMN IF NOT EXISTS "Meta" text NULL;
        ALTER TABLE user_avatars ADD COLUMN IF NOT EXISTS "ThumbnailCustomizations" text NULL;
        """);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        ALTER TABLE user_worn_items DROP COLUMN IF EXISTS "Meta";
        ALTER TABLE user_avatars DROP COLUMN IF EXISTS "ThumbnailCustomizations";
        """);
}
