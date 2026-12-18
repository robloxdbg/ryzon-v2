using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
namespace Rbx.Api.Data.Migrations;
[DbContext(typeof(AppDb))]
[Migration("20261202010000_NotificationInteracted")]
public class NotificationInteracted : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql("ALTER TABLE notifications ADD COLUMN \"InteractedAt\" timestamp with time zone NULL; UPDATE notifications SET \"InteractedAt\" = \"ReadAt\" WHERE \"ReadAt\" IS NOT NULL;");
    protected override void Down(MigrationBuilder m) => m.DropColumn("InteractedAt", "notifications");
}
