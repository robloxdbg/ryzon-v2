using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;






[ApiController]
public class UserSettings2026Controller(AppDb db) : ControllerBase
{
    static readonly string Defaults = """
    {"phoneNumberDiscoverability":"Unset","contentAgeRestriction":"ThirteenPlus","privateServerJoinRestriction":"Friends","themeType":"Dark","canUploadContacts":null,
     "whoCanChatWithMe":"AllUsers","whoCanWhisperChatWithMeInExperiences":"AllUsers","whoCanChatWithMeInApp":"Friends","whoCanGroupChatWithMeInApp":"AllUsers",
     "whoCanJoinMeInExperiences":"Following","voiceChatOptIn":true,"whoCanSeeMyInventory":"AllUsers","privateMessagePrivacy":"AllUsers","whoCanTradeWithMe":"All","tradeQualityFilter":"None",
     "privateServerInvitePrivacy":"Friends","privateServerPrivacy":"Friends","boundAuthTokenValidation":"Enabled","friendSuggestions":"Enabled",
     "updateFriendsAboutMyActivity":"Yes","allowSellShareData":"Enabled","allowPersonalizedAdvertising":"Enabled","dailyScreenTimeLimit":null,"enablePurchases":"Enabled",
     "whoCanSeeMySocialNetworks":"NoOne","allowAnnouncementsEmailNotifications":"Enabled","allowMarketingEmailNotifications":"Disabled","allowVoiceDataUsage":"Enabled",
     "doNotDisturb":"Disabled","doNotDisturbTimeWindow":{"startTimeMinutes":1320,"endTimeMinutes":420},"eppEnrollmentStatus":"Unenrolled","allowSensitiveIssues":"Enabled",
     "allowFacialAgeEstimation":"Disabled","allowCrossAgeGroupStudioCollaboration":"NoOne","whoCanPartyWithMe":"AllConnections","whoCanUsePartyChatWithMe":"AllConnections",
     "whoCanUsePartyVoiceWithMe":"AllConnections","allowAIRephrase":"Enabled","allowThirdPartySummary":"Enabled","accountTheme":"Default"}
    """;

    internal static JsonObject Effective(User u)
    {
        var o = JsonNode.Parse(Defaults)!.AsObject();
        foreach (var (k, v) in JsonNode.Parse(string.IsNullOrWhiteSpace(u.Settings) ? "{}" : u.Settings)!.AsObject()) o[k] = v?.DeepClone();
        o["xboxCrossPlaySetting"] = new JsonObject { ["userId"] = u.Id, ["isEnabled"] = true, ["created"] = "0001-01-01T00:00:00", ["updated"] = "0001-01-01T00:00:00" };
        return o;
    }

    [HttpGet("/_h/apis/user-settings-api/v1/user-settings")]
    [HttpGet("/_h/apis/user-settings-api/v1/user-settings/platform")]
    public async Task<IActionResult> Get()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().SingleAsync(x => x.Id == me.Id);
        var eff = Effective(u);
        if (eff["accountTheme"]?.GetValue<string>() is { } t && t != "Default" && !await AppThemes.IsMember(db, me.Id)) eff["accountTheme"] = "Default";
        return Content(eff.ToJsonString(), "application/json");
    }

    
    [HttpPost("/_h/apis/user-settings-api/v1/user-settings")]
    public async Task<object> Update([FromBody] JsonElement body)
    {
        var me = HttpContext.RequireUser();
        Theme2021.Forget(me.Id);
        if (body.ValueKind != JsonValueKind.Object) throw ApiException.BadRequest(1, "Invalid request.");
        var defaults = JsonNode.Parse(Defaults)!.AsObject();
        if (body.TryGetProperty("accountTheme", out var theme))
        {
            var name = theme.ValueKind == JsonValueKind.String ? theme.GetString() : null;
            if (!AppThemes.IsKnown(name)) throw ApiException.BadRequest(3, "Invalid value for accountTheme.");
            if (name != "Default" && !await AppThemes.IsMember(db, me.Id)) throw ApiException.Forbidden(4, "Exclusive themes need Plus or Boost Plus.");
        }
        var changes = new Dictionary<string, JsonNode?>();
        foreach (var p in body.EnumerateObject())
        {
            if (!defaults.ContainsKey(p.Name) && !Known.Value.ContainsKey(p.Name)) throw ApiException.BadRequest(2, $"Unknown setting: {p.Name}.");
            var d = defaults.ContainsKey(p.Name) ? defaults[p.Name] : Known.Value[p.Name];
            var ok = d is null || p.Value.ValueKind == d.GetValueKind() || (p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False && d.GetValueKind() is JsonValueKind.True or JsonValueKind.False);
            if (!ok || p.Value.GetRawText().Length > 2000 || (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString()!.Length > 64)) throw ApiException.BadRequest(3, $"Invalid value for {p.Name}.");
            changes[p.Name] = JsonNode.Parse(p.Value.GetRawText());
        }
        await using var t = await db.Database.BeginTransactionAsync();
        await UserSettingsStore.UpdateAsync(db, me.Id, s => { foreach (var (k, v) in changes) s[k] = v; });
        if (body.TryGetProperty("whoCanSeeMyInventory", out var inventory) && inventory.ValueKind == JsonValueKind.String)
        {
            var visible = inventory.GetString() != "NoOne";
            await db.Users.Where(x => x.Id == me.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.InventoryPublic, visible));
        }
        await t.CommitAsync();
        return new { };
    }

    
    [HttpGet("/_h/accountsettings/v1/themes/{consumerType}/{id:long}")]
    public async Task<IActionResult> Theme(long id)
    {
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return u is null ? NotFound() : Ok(new { themeType = Effective(u)["themeType"]!.GetValue<string>() });
    }

    const string OptionsKey = "/user-settings-api/v1/user-settings/settings-and-options";
    const string SubsetKey = "/user-settings-api/v2/user-settings/settings-and-options-subset";

    static readonly Lazy<JsonObject> Recorded = new(() =>
        JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Site", "platform-config-2026.json")))!.AsObject());

                                                                                        
    static readonly Lazy<Dictionary<string, JsonNode?>> Known = new(() =>
    {
        var all = new Dictionary<string, JsonNode?>();
        foreach (var key in new[] { OptionsKey, SubsetKey })
            foreach (var (name, node) in Recorded.Value[key]!.AsObject())
                if (node is JsonObject s && !all.ContainsKey(name)) all[name] = s["currentValue"];
        return all;
    });

    [HttpGet("/_h/apis/user-settings-api/v1/user-settings/settings-and-options")]
    public Task<IActionResult> SettingsOptions() => WithCurrent(OptionsKey);

    [HttpGet("/_h/apis/user-settings-api/v2/user-settings/settings-and-options-subset")]
    public Task<IActionResult> SettingsSubset() => WithCurrent(SubsetKey);

                                                                                                
    async Task<IActionResult> WithCurrent(string key)
    {
        var stored = new JsonObject();
        if (HttpContext.CurrentUserOrNull() is { } me)
        {
            var raw = await db.Users.AsNoTracking().Where(x => x.Id == me.Id).Select(x => x.Settings).SingleAsync();
            if (!string.IsNullOrWhiteSpace(raw)) stored = JsonNode.Parse(raw)!.AsObject();
        }
        var defaults = JsonNode.Parse(Defaults)!.AsObject();
        var main = Recorded.Value[OptionsKey]!.AsObject();
        var doc = Recorded.Value[key]!.DeepClone().AsObject();
        foreach (var (name, node) in doc)
        {
            if (node is not JsonObject s) continue;
            var options = s["options"] as JsonArray ?? [];
                                                                                          
            foreach (var o in options.OfType<JsonObject>())
            {
                if (o["requirement"] is JsonValue r && r.GetValue<string>() != "ReadableButNotActionable") o["requirement"] = "SelfUpdateSetting";
                if (o["requiredActions"] is JsonArray a && a.Any(x => x?.GetValue<string>() is "FacialAgeEstimation" or "Inherited" or "IdVerification"))
                    o["requiredActions"] = new JsonArray();
            }
            if (!s.ContainsKey("currentValue")) continue;
            bool Offered(JsonNode? v) => v is not null && (options.Count == 0 || options.Any(o => JsonNode.DeepEquals(o?["option"]?["optionValue"], v)));
            var fallback = new[] { defaults[name], (main[name] as JsonObject)?["currentValue"] }.FirstOrDefault(Offered);
            var value = stored.ContainsKey(name) ? stored[name] : fallback;
            if (value is not null) s["currentValue"] = value.DeepClone();
        }
        return Content(doc.ToJsonString(), "application/json");
    }

    public record ThemeRequest(string? ThemeType);

    [HttpGet("/_h/accountsettings/v1/themes/user")]
    public async Task<object> MyTheme()
    {
        var me = HttpContext.RequireUser();
        var u = await db.Users.AsNoTracking().SingleAsync(x => x.Id == me.Id);
        return new { themeType = Effective(u)["themeType"]!.GetValue<string>() };
    }

    [HttpPost("/_h/accountsettings/v1/themes/user")]
    [HttpPatch("/_h/accountsettings/v1/themes/user")]
    public async Task<object> SetMyTheme(ThemeRequest req)
    {
        var me = HttpContext.RequireUser();
        if (req.ThemeType is not ("Light" or "Dark")) throw ApiException.BadRequest(1, "Invalid theme.");
        Theme2021.Forget(me.Id);
        await UserSettingsStore.UpdateAsync(db, me.Id, s => s["themeType"] = req.ThemeType);
        return new { themeType = req.ThemeType };
    }

    [HttpPost("/_h/apis/user-settings-api/v1/user-settings/gpc")]
    public object Gpc() => new { };

    [HttpGet("/_h/apis/parental-controls-api/v1/parental-controls/consents")]
    public object Consents() => new { consents = Array.Empty<object>() };

    [HttpGet("/_h/apis/user-settings-api/v1/account-insights/age-group")]
    public object AgeGroup()
    {
        var me = HttpContext.RequireUser();
        return new { ageGroupTranslationKey = me.IsUnder13 ? "Label.AgeGroupUnder13" : "Label.AgeGroupOver13", isChecked = false, ageVerificationDeadline = (string?)null,
            isPendingWithUnknownDeadline = false, estimatedAgeGroupTranslationKey = (string?)null, estimatedAge = (int?)null };
    }
}
