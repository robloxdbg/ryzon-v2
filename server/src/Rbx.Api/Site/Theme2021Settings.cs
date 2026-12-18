using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

// What the archived 2021 My Settings page asks for that the current site answers under other names, in other shapes or
// not at all: privacy selects, birthday, gender, location, language and notifications. Everything is kept
// in the account's own settings, the same place the current settings page reads.
public static partial class Theme2021
{
    // The old account endpoints: (setting, field the page sends and expects back, word the page's select uses for "everyone").
    static readonly Dictionary<string, (string Key, string Field, string Everyone)> OldContact = new()
    {
        ["/account/settings/app-chat-privacy"] = ("whoCanChatWithMeInApp", "AppChatPrivacy", "AllUsers"),
        ["/account/settings/game-chat-privacy"] = ("whoCanChatWithMe", "GameChatPrivacy", "AllUsers"),
        ["/account/settings/private-message-privacy"] = ("privateMessagePrivacy", "PrivateMessagePrivacy", "All"),
        ["/account/settings/private-server-invite-privacy"] = ("privateServerInvitePrivacy", "PrivateServerInvitePrivacy", "AllUsers"),
        ["/account/settings/follow-me-privacy"] = ("whoCanJoinMeInExperiences", "FollowMePrivacy", "All"),
    };

    // The accountsettings API: (setting, field, word for "everyone"; null when the value is not a who-can list).
    static readonly Dictionary<string, (string Key, string Field, string? Everyone)> NewPrivacy = new()
    {
        ["/_h/accountsettings/v1/trade-privacy"] = ("whoCanTradeWithMe", "tradePrivacy", "All"),
        ["/_h/accountsettings/v1/trade-value"] = ("tradeQualityFilter", "tradeValue", null),
        ["/_h/accountsettings/v1/inventory-privacy"] = ("whoCanSeeMyInventory", "inventoryPrivacy", "AllUsers"),
        ["/_h/accountsettings/v1/content-restriction"] = ("contentRestrictionLevel", "contentRestrictionLevel", null),
    };

    static readonly string[] NotificationKinds =
    [
        "FriendRequestReceived", "FriendRequestAccepted", "PartyInviteReceived", "PartyMemberJoined", "ChatNewMessage", "PrivateMessageReceived",
        "UserAddedToPrivateServerWhiteList", "ConversationUniverseChanged", "TeamCreateInvite", "GameUpdate", "DeveloperMetricsAvailable",
    ];

    static readonly (int Id, string Name)[] Countries =
    [
        (1, "Argentina"), (2, "Australia"), (3, "Austria"), (4, "Belgium"), (5, "Brazil"), (6, "Bulgaria"), (7, "Canada"), (8, "Chile"), (9, "China"), (10, "Colombia"),
        (11, "Croatia"), (12, "Czechia"), (13, "Denmark"), (14, "Egypt"), (15, "Estonia"), (16, "Finland"), (17, "France"), (18, "Germany"), (19, "Greece"), (20, "Hong Kong"),
        (21, "Hungary"), (22, "Iceland"), (23, "India"), (24, "Indonesia"), (25, "Ireland"), (26, "Israel"), (27, "Italy"), (28, "Japan"), (29, "Kazakhstan"), (30, "Latvia"),
        (31, "Lithuania"), (32, "Malaysia"), (33, "Mexico"), (34, "Mongolia"), (35, "Netherlands"), (36, "New Zealand"), (37, "Norway"), (38, "Pakistan"), (39, "Peru"), (40, "Philippines"),
        (41, "Poland"), (42, "Portugal"), (43, "Romania"), (44, "Russia"), (45, "Saudi Arabia"), (46, "Serbia"), (47, "Singapore"), (48, "Slovakia"), (49, "Slovenia"), (50, "South Africa"),
        (51, "South Korea"), (52, "Spain"), (53, "Sweden"), (54, "Switzerland"), (55, "Taiwan"), (56, "Thailand"), (57, "Turkey"), (58, "Ukraine"), (59, "United Arab Emirates"),
        (60, "United Kingdom"), (61, "United States"), (62, "Uruguay"), (63, "Venezuela"), (64, "Vietnam"), (65, "Other"),
    ];

    // Every field of a JSON or form body as text.
    static async Task<Dictionary<string, string>> Fields(HttpContext ctx)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (ctx.Request.HasFormContentType)
            {
                foreach (var (k, v) in await ctx.Request.ReadFormAsync()) fields[k] = v.ToString();
            }
            else
            {
                using var doc = await JsonDocument.ParseAsync(ctx.Request.Body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                    foreach (var p in doc.RootElement.EnumerateObject()) fields[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.GetRawText();
            }
        }
        catch (JsonException) { }
        return fields;
    }

    static async Task<JsonObject> StoredSettings(AppDb db, long id)
    {
        var raw = await db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.Settings).SingleAsync();
        return JsonNode.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw)!.AsObject();
    }

    static async Task Keep(AppDb db, long id, Action<JsonObject> change)
    {
        await Infrastructure.UserSettingsStore.UpdateAsync(db, id, change);
        Forget(id);
    }

    static async Task<bool> Refuse(HttpContext ctx, string message)
    {
        ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
        await ctx.Response.WriteAsJsonAsync(new { errors = new[] { new { code = 3, message } } });
        return true;
    }

    // The routes are chosen before this runs, so a call for another address is sent there (307 keeps its method and body).
    static bool Send307(HttpContext ctx, string to)
    {
        ctx.Response.StatusCode = StatusCodes.Status307TemporaryRedirect;
        ctx.Response.Headers.Location = to + ctx.Request.QueryString;
        return true;
    }

    static bool IsEveryone(string? v) => v is "All" or "AllUsers" or "Everyone";

    static object LocaleBody(int index)
    {
        var (code, native, english) = SiteLocale.Supported[index];
        var id = index + 1;
        return new
        {
            id, locale = code.Replace('-', '_'), name = english, nativeName = native,
            language = new { id, name = english, nativeName = native, languageCode = code.Split('-')[0] },
        };
    }

    static bool SettingsPath(string path) => path.StartsWith("/account/settings/", StringComparison.Ordinal) || path.StartsWith("/_h/accountsettings/v1/", StringComparison.Ordinal)
        || path.StartsWith("/_h/accountinformation/v1/", StringComparison.Ordinal) || path.StartsWith("/_h/locale/v1/locales", StringComparison.Ordinal)
        || path.StartsWith("/_h/notifications/v2/notifications/", StringComparison.Ordinal);

    // True when the call was answered here (or sent on to the address that answers it).
    static async Task<bool> SettingsCompat(HttpContext ctx, long meId)
    {
        var path = ctx.Request.Path.Value ?? "";
        var get = HttpMethods.IsGet(ctx.Request.Method);
        var write = HttpMethods.IsPost(ctx.Request.Method) || HttpMethods.IsPatch(ctx.Request.Method) || HttpMethods.IsPut(ctx.Request.Method);
        if (!get && !write) return false;
        var db = ctx.RequestServices.GetRequiredService<AppDb>();

        if (OldContact.TryGetValue(path, out var old))
        {
            if (get)
            {
                var current = UserSettings2026Controller.Effective(await db.Users.AsNoTracking().SingleAsync(u => u.Id == meId))[old.Key]?.GetValue<string>() ?? "Friends";
                return await Json(ctx, new Dictionary<string, string> { [old.Field] = IsEveryone(current) ? old.Everyone : current });
            }
            var asked = (await Fields(ctx)).GetValueOrDefault(old.Field);
            if (string.IsNullOrEmpty(asked) || asked.Length > 32) return await Refuse(ctx, "Invalid value.");
            await Keep(db, meId, s => s[old.Key] = IsEveryone(asked) ? "AllUsers" : asked);
            return await Json(ctx, new { });
        }

        if (NewPrivacy.TryGetValue(path, out var neu))
        {
            if (get)
            {
                var effective = UserSettings2026Controller.Effective(await db.Users.AsNoTracking().SingleAsync(u => u.Id == meId));
                var value = (await StoredSettings(db, meId))[neu.Key]?.GetValue<string>() ?? effective[neu.Key]?.GetValue<string>()
                    ?? (neu.Field == "contentRestrictionLevel" ? "NoRestriction" : "None");
                if (neu.Everyone is not null && IsEveryone(value)) value = neu.Everyone;
                return await Json(ctx, new Dictionary<string, string> { [neu.Field] = value });
            }
            var asked = (await Fields(ctx)).GetValueOrDefault(neu.Field);
            if (string.IsNullOrEmpty(asked) || asked.Length > 40) return await Refuse(ctx, "Invalid value.");
            var keep = neu.Everyone is not null && IsEveryone(asked) ? "AllUsers" : asked;
            await Keep(db, meId, s => s[neu.Key] = keep);
            if (neu.Key == "whoCanSeeMyInventory")
            {
                var open = asked != "NoOne";
                await db.Users.Where(u => u.Id == meId).ExecuteUpdateAsync(u => u.SetProperty(x => x.InventoryPublic, open));
            }
            return await Json(ctx, new Dictionary<string, string> { [neu.Field] = asked });
        }

        switch (path)
        {
            // birthday and gender are asked of the account information host; the current site keeps them with the user
            case "/_h/accountinformation/v1/birthdate" when write:
                return Send307(ctx, "/_h/users/v1/birthdate");
            case "/_h/accountinformation/v1/gender" when write:
                return Send307(ctx, "/_h/users/v1/gender");
            case "/account/settings/countries" when get:
                return await Json(ctx, new
                {
                    success = true,
                    countryList = Countries.OrderBy(c => c.Id == 65).ThenBy(c => c.Name, StringComparer.Ordinal).Select(c => new { countryId = c.Id, countryName = c.Name, localizedName = c.Name, disabled = false }),
                });
            case "/account/settings/account-country" when get:
                return await Json(ctx, new { success = true, countryId = (await StoredSettings(db, meId))["countryId"]?.GetValue<int>() ?? 0 });
            case "/account/settings/account-country" when write:
            {
                var asked = (await Fields(ctx)).GetValueOrDefault("countryId");
                if (!int.TryParse(asked, out var id) || Countries.All(c => c.Id != id)) return await Json(ctx, new { success = false, errorMessage = "Invalid country." });
                await Keep(db, meId, s => s["countryId"] = id);
                return await Json(ctx, new { success = true });
            }

            case "/_h/locale/v1/locales" when get:
                return await Json(ctx, new
                {
                    data = Enumerable.Range(0, SiteLocale.Supported.Length).Select(i => new
                    {
                        locale = LocaleBody(i), isEnabledForFullExperience = true, isEnabledForSignupAndLogin = true, isEnabledForInGameUgc = true,
                    }),
                });
            case "/_h/locale/v1/locales/user-localization-locus-supported-locales" when get:
            {
                var index = Math.Max(0, SiteLocale.IndexOf(SiteLocale.Of(ctx)));
                return await Json(ctx, new { signupAndLogin = LocaleBody(index), generalExperience = LocaleBody(index), ugc = LocaleBody(index) });
            }
            case "/_h/locale/v1/locales/set-user-supported-locale" when write:
                return Send307(ctx, "/v1/locales/set-user-supported-locale");

            case "/_h/notifications/v2/notifications/get-settings" when get:
            {
                var stored = await StoredSettings(db, meId);
                var off = (stored["notificationsOff"] as JsonArray)?.Select(x => x?.GetValue<string>()).ToHashSet() ?? [];
                var streamOff = stored["notificationStreamOff"]?.GetValue<bool>() ?? false;
                return await Json(ctx, new
                {
                    notificationBandSettings = NotificationKinds.Select(k => new
                    {
                        notificationSourceType = k, receiverDestinationType = "NotificationStream", isEnabled = !off.Contains(k), isOverridable = true, isSetByReceiver = false,
                    }),
                    optedOutNotificationSourceTypes = Array.Empty<string>(),
                    optedOutReceiverDestinationTypes = streamOff ? new[] { "NotificationStream" } : Array.Empty<string>(),
                });
            }
            case "/_h/notifications/v2/notifications/update-notification-settings" when write:
            {
                using var doc = await JsonDocument.ParseAsync(ctx.Request.Body);
                var changes = doc.RootElement.TryGetProperty("updatedSettings", out var list) && list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().Select(e => (
                    Kind: e.TryGetProperty("notificationSourceType", out var k) ? k.GetString() : null,
                    On: !(e.TryGetProperty("isEnabled", out var on) && on.ValueKind == JsonValueKind.False))).ToList() : [];
                await Keep(db, meId, s =>
                {
                    var off = (s["notificationsOff"] as JsonArray)?.Select(x => x?.GetValue<string>()).Where(x => x is not null).Select(x => x!).ToHashSet() ?? [];
                    foreach (var (kind, on) in changes)
                    {
                        if (kind is null || !NotificationKinds.Contains(kind)) continue;
                        if (on) off.Remove(kind); else off.Add(kind);
                    }
                    s["notificationsOff"] = new JsonArray(off.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
                });
                return await Json(ctx, new { });
            }
            case "/_h/notifications/v2/notifications/receiver-destination-types/allow" when write:
            case "/_h/notifications/v2/notifications/receiver-destination-types/opt-out" when write:
            {
                var optOut = path.EndsWith("/opt-out", StringComparison.Ordinal);
                await Keep(db, meId, s => s["notificationStreamOff"] = optOut);
                return await Json(ctx, new { });
            }
        }
        return false;
    }
}
