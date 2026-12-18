using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rbx.Api.Data.Migrations;

// Account security: authenticator, recovery codes, trusted devices, security events, persisted 2SV challenges, email
// codes, users."EmailVerifiedAt" and session device columns (Site/Security/SecurityStore.cs).
[DbContext(typeof(AppDb))]
[Migration("20261216000200_Security")]
public class SecurityTables : Migration
{
    protected override void Up(MigrationBuilder m) => m.Sql(Rbx.Api.Site.Security.SecurityStore.Schema);
    protected override void Down(MigrationBuilder m) => m.Sql("""
        DROP TABLE IF EXISTS email_codes, two_step_challenges, security_events, trusted_devices, recovery_codes, user_totp, security_keys;
        ALTER TABLE sessions DROP COLUMN IF EXISTS "Ip", DROP COLUMN IF EXISTS "UserAgent", DROP COLUMN IF EXISTS "LastSeenAt", DROP COLUMN IF EXISTS "TwoStepAt";
        ALTER TABLE users DROP COLUMN IF EXISTS "EmailVerifiedAt";
        """);
}
