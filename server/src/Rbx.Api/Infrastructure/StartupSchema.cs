using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;

// Production doesn't run EF migrations, so every feature's idempotent Schema string runs here once at startup, in order.
// Add ONE line per feature to the list (keep tables before anything that references them); nothing else.
public static class StartupSchema
{
    static readonly string[] All =
    [
        Donors.Schema,
        Donors.DiscordSchema,
        Site.Security.SecurityStore.Schema,
        Site.ProfilePictures.ProfilePictures.Schema,
        Rbx.Api.Site.OwnedUsernames.Schema,
        Site.AdminMessaging.AdminBroadcasts.Schema,
        Site.SalesStats.Schema,
        Site.DiscordDisplayController.Schema,
        Site.EzImport.EzImports.Schema,
        Site.Value.ValueStore.Schema,
        Site.Stock.Schema,
        Site.Drops.Schema,
        Site.DropAnnouncements.Schema,
        Site.DropTelemetry.Schema,
        Site.DropPickerController.Schema,
        Site.ItemFlags.Schema,
        Site.TermedCopies.Schema,
        Site.BoostRewards.Schema,
        Site.AdminPanel.AdminPanelSchema.Schema,
        Site.RedeemController.Schema,
    ];

    public static void Run(AppDb db)
    {
        // ExecuteSqlRaw treats {0}-style text as parameters; schemas contain literal braces (JSON defaults, plpgsql).
        foreach (var sql in All) db.Database.ExecuteSqlRaw(sql.Replace("{", "{{").Replace("}", "}}"));
        Site.ItemFlags.Load(db);
    }
}
