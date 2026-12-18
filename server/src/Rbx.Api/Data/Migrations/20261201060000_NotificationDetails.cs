using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Rbx.Api.Data.Migrations;
[DbContext(typeof(AppDb))]
[Migration("20261201060000_NotificationDetails")]
public class NotificationDetails : Migration
{
    protected override void Up(MigrationBuilder m) => m.AddColumn<string>("Detail", "notifications", type:"text", nullable:false, defaultValue:"");
    protected override void Down(MigrationBuilder m) => m.DropColumn("Detail", "notifications");
}
