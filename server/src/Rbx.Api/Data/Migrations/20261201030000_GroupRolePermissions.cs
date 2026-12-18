using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Rbx.Api.Data.Migrations;
[DbContext(typeof(AppDb))]
[Migration("20261201030000_GroupRolePermissions")]
public class GroupRolePermissions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.AddColumn<string>("PermissionsJson", "group_roles", type: "text", nullable: false, defaultValue: "{}");
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn("PermissionsJson", "group_roles");
}
