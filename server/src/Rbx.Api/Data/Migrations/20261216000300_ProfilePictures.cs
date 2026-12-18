using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Donator profile pictures (Site/ProfilePictures). Additive: one new table and its indexes.
[DbContext(typeof(AppDb))]
[Migration("20261216000300_ProfilePictures")]
public class ProfilePicturesTable : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.ProfilePictures.ProfilePictures.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("DROP TABLE IF EXISTS profile_pictures;");
}
