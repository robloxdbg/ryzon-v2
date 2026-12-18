using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Admin messages from the official Ryzon account (Site/AdminMessaging): admin_broadcasts and system_messages."BroadcastId".
[DbContext(typeof(AppDb))]
[Migration("20261216000700_AdminMessaging")]
public class AdminMessagingTables : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.AdminMessaging.AdminBroadcasts.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("""DROP INDEX IF EXISTS "UX_system_messages_broadcast"; ALTER TABLE system_messages DROP COLUMN IF EXISTS "BroadcastId"; DROP TABLE IF EXISTS admin_broadcasts;""");
}
