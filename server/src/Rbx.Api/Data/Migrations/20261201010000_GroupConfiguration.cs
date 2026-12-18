using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

[DbContext(typeof(AppDb))]
[Migration("20261201010000_GroupConfiguration")]
public class GroupConfiguration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>("ConfigurationJson", "groups", type: "text", nullable: false, defaultValue: "{}");

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn("ConfigurationJson", "groups");
}
