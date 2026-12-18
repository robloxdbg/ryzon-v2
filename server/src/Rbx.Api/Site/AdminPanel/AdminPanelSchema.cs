namespace Rbx.Api.Site.AdminPanel;

// Indexes behind the admin panel's user list, activity timeline and Robux monitor (all on existing core tables).
public static class AdminPanelSchema
{
    public const string Schema = """
        CREATE INDEX IF NOT EXISTS "IX_users_lower_Username" ON users (lower("Username") text_pattern_ops);
        CREATE INDEX IF NOT EXISTS "IX_users_lower_DisplayName" ON users (lower("DisplayName") text_pattern_ops);
        CREATE INDEX IF NOT EXISTS "IX_users_CreatedAt" ON users ("CreatedAt");
        CREATE INDEX IF NOT EXISTS "IX_users_LastOnlineAt" ON users ("LastOnlineAt");
        CREATE INDEX IF NOT EXISTS "IX_users_Robux" ON users ("Robux");
        CREATE INDEX IF NOT EXISTS "IX_users_staff" ON users ("Id") WHERE "IsAdmin";
        CREATE INDEX IF NOT EXISTS "IX_sessions_UserId_CreatedAt" ON sessions ("UserId", "CreatedAt");
        CREATE INDEX IF NOT EXISTS "IX_system_messages_SenderId_CreatedAt" ON system_messages ("SenderId", "CreatedAt");
        CREATE INDEX IF NOT EXISTS "IX_chat_messages_SenderUserId_CreatedAt" ON chat_messages ("SenderUserId", "CreatedAt");
        CREATE INDEX IF NOT EXISTS "IX_moderation_actions_UserId_Kind" ON moderation_actions ("UserId", "Kind");
        CREATE INDEX IF NOT EXISTS "IX_transactions_CreatedAt" ON transactions ("CreatedAt");
        CREATE INDEX IF NOT EXISTS "IX_transactions_Kind_Id" ON transactions ("Kind", "Id");
        CREATE INDEX IF NOT EXISTS "IX_transactions_CounterpartyUserId_Id" ON transactions ("CounterpartyUserId", "Id") WHERE "CounterpartyUserId" IS NOT NULL;
        CREATE INDEX IF NOT EXISTS "IX_admin_audit_AdminUserId_Id" ON admin_audit ("AdminUserId", "Id");
        """;
}
