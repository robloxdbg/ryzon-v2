using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Admin panel remodel: indexes for the user list, activity timeline and Robux monitor (Site/AdminPanel/AdminPanelSchema.cs).
[DbContext(typeof(AppDb))]
[Migration("20261216001000_AdminPanel")]
public class AdminPanelIndexes : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.AdminPanel.AdminPanelSchema.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DROP INDEX IF EXISTS "IX_users_lower_Username"; DROP INDEX IF EXISTS "IX_users_lower_DisplayName"; DROP INDEX IF EXISTS "IX_users_CreatedAt";
        DROP INDEX IF EXISTS "IX_users_LastOnlineAt"; DROP INDEX IF EXISTS "IX_users_Robux"; DROP INDEX IF EXISTS "IX_users_staff";
        DROP INDEX IF EXISTS "IX_sessions_UserId_CreatedAt"; DROP INDEX IF EXISTS "IX_system_messages_SenderId_CreatedAt"; DROP INDEX IF EXISTS "IX_chat_messages_SenderUserId_CreatedAt";
        DROP INDEX IF EXISTS "IX_moderation_actions_UserId_Kind"; DROP INDEX IF EXISTS "IX_transactions_CreatedAt"; DROP INDEX IF EXISTS "IX_transactions_Kind_Id";
        DROP INDEX IF EXISTS "IX_transactions_CounterpartyUserId_Id"; DROP INDEX IF EXISTS "IX_admin_audit_AdminUserId_Id";
        """);
}
