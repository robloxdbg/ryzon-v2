using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;

namespace Rbx.Api.Site;

[ApiController]
public class VoiceController(AppDb db, IConfiguration config) : ControllerBase
{
    [HttpGet("/_h/voice/v1/settings")]
    public async Task<object> Settings()
    {
        var me = HttpContext.RequireUser();
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == me.Id);
        var native = config.GetValue("Voice:NativeEnabled", false);
        bool eligible = native, optedIn = VoicePermissions.OptedIn(user.Settings);
                                                                                                                           
        return new
        {
            isVoiceEnabled = eligible && optedIn,
            isUserOptIn = optedIn,
            isUserEligible = eligible,
            isBanned = false,
            banReason = 0,
            bannedUntil = (object?)null,
            canVerifyAgeForVoice = false,
            canVerifyPhoneForVoice = false,
            isVerifiedForVoice = eligible,
            denialReason = eligible ? 0 : 4,
            isOptInDisabled = !eligible,
            hasEverOptedAllVoiceIn = optedIn,
            isAvatarVideoEnabled = false,
            isAvatarVideoEligible = false,
            isAvatarVideoOptIn = false,
            isAvatarVideoOptInDisabled = true,
            isPremiumVoiceEnabled = false,
            joinVoiceDetails = (object?)null,
        };
    }

                                                                                    
    public record OptIn(bool IsUserOptIn);

    [HttpGet("/_h/voice/v1/settings/user-opt-in")]
    [HttpGet("/_h/voice/settings/user-opt-in")]
    public async Task<object> GetOptIn()
    {
        var me = HttpContext.RequireUser();
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == me.Id);
        return new { isUserOptIn = VoicePermissions.Enabled(user.IsUnder13, user.Settings, true) };
    }

    [HttpPost("/_h/voice/v1/settings/user-opt-in")]
    public async Task<object> SetOptIn([FromBody] OptIn request)
    {
        var me = HttpContext.RequireUser();
        await UserSettingsStore.UpdateAsync(db, me.Id, stored => stored["voiceChatOptIn"] = request.IsUserOptIn);
        return new { isUserOptIn = request.IsUserOptIn };
    }
}
