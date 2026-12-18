using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace Rbx.Api.Tests;

/// <summary>
/// In-process tests for local-only endpoint behavior. Verifies new/changed
/// routes return expected shapes/statuses without hitting live services.
/// </summary>
public class LocalEndpointTests : IClassFixture<ApiTestFixture>
{
    readonly HttpClient _client;

    public LocalEndpointTests(ApiTestFixture fixture)
    {
        _client = fixture.Client;
    }

    #region Trusted Domains

    [Fact]
    public async Task CheckUrl_EmptyTarget_ReturnsUntrusted()
    {
        var resp = await _client.PostAsJsonAsync("/_h/apis/trusted-domains-service/v1/checkUrl",
            new { targetUrl = "", contextUrl = "https://www.ryzonx.xyz" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<TrustedDomainsResult>();
        Assert.NotNull(body);
        Assert.Equal("Untrusted", body!.TargetUrlCategory);
        Assert.Equal("Untrusted", body.UrlTrustCategory);
    }

    [Fact]
    public async Task CheckUrl_NullTarget_ReturnsUntrusted()
    {
        var resp = await _client.PostAsJsonAsync("/_h/apis/trusted-domains-service/v1/checkUrl",
            new { contextUrl = "https://www.ryzonx.xyz" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<TrustedDomainsResult>();
        Assert.Equal("Untrusted", body!.TargetUrlCategory);
    }

    [Fact]
    public async Task CheckUrl_FileScheme_ReturnsSchemeRestricted()
    {
        var resp = await _client.PostAsJsonAsync("/_h/apis/trusted-domains-service/v1/checkUrl",
            new { targetUrl = "file:///etc/passwd", contextUrl = "https://www.ryzonx.xyz" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<TrustedDomainsResult>();
        Assert.Equal("SchemeRestricted", body!.TargetUrlCategory);
        Assert.Equal("Untrusted", body.UrlTrustCategory);
    }

    [Fact]
    public async Task CheckUrl_JavaScriptScheme_ReturnsSchemeRestricted()
    {
        var resp = await _client.PostAsJsonAsync("/_h/apis/trusted-domains-service/v1/checkUrl",
            new { targetUrl = "javascript:alert(1)", contextUrl = "https://www.ryzonx.xyz" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<TrustedDomainsResult>();
        Assert.Equal("SchemeRestricted", body!.TargetUrlCategory);
    }

    [Fact]
    public async Task CheckUrl_MailtoScheme_ReturnsSchemeRestricted()
    {
        var resp = await _client.PostAsJsonAsync("/_h/apis/trusted-domains-service/v1/checkUrl",
            new { targetUrl = "mailto:test@example.com", contextUrl = "https://www.ryzonx.xyz" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<TrustedDomainsResult>();
        Assert.Equal("SchemeRestricted", body!.TargetUrlCategory);
    }

    [Fact]
    public async Task CheckUrl_OwnDomain_ReturnsTrusted()
    {
        var resp = await _client.PostAsJsonAsync("/_h/apis/trusted-domains-service/v1/checkUrl",
            new { targetUrl = "https://www.ryzonx.xyz/home", contextUrl = "https://www.ryzonx.xyz" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<TrustedDomainsResult>();
        Assert.Equal("Trusted", body!.TargetUrlCategory);
        Assert.Equal("Trusted", body.UrlTrustCategory);
    }

    [Fact]
    public async Task CheckUrl_ApexOwnDomain_ReturnsTrusted()
    {
        var resp = await _client.PostAsJsonAsync("/_h/apis/trusted-domains-service/v1/checkUrl",
            new { targetUrl = "https://ryzonx.xyz/home", contextUrl = "https://ryzonx.xyz" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<TrustedDomainsResult>();
        Assert.Equal("Trusted", body!.TargetUrlCategory);
    }

    [Fact]
    public async Task CheckUrl_SubdomainOfOwnDomain_ReturnsTrusted()
    {
        var resp = await _client.PostAsJsonAsync("/_h/apis/trusted-domains-service/v1/checkUrl",
            new { targetUrl = "https://auth.ryzonx.xyz/login", contextUrl = "https://www.ryzonx.xyz" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<TrustedDomainsResult>();
        Assert.Equal("Trusted", body!.TargetUrlCategory);
    }

    [Fact]
    public async Task CheckUrl_ExternalDomain_ReturnsUntrusted()
    {
        var resp = await _client.PostAsJsonAsync("/_h/apis/trusted-domains-service/v1/checkUrl",
            new { targetUrl = "https://evil.example.com/phish", contextUrl = "https://www.ryzonx.xyz" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<TrustedDomainsResult>();
        Assert.Equal("Untrusted", body!.TargetUrlCategory);
        Assert.Equal("Untrusted", body.UrlTrustCategory);
    }

    [Fact]
    public async Task CheckUrl_ContextUrlPreserved()
    {
        var resp = await _client.PostAsJsonAsync("/_h/apis/trusted-domains-service/v1/checkUrl",
            new { targetUrl = "https://www.ryzonx.xyz", contextUrl = "https://game.ryzonx.xyz" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<TrustedDomainsResult>();
        Assert.Equal("https://game.ryzonx.xyz", body!.ContextUrl);
    }

    [Fact]
    public async Task CheckUrl_EmptyContextUrl_ReturnsEmpty()
    {
        var resp = await _client.PostAsJsonAsync("/_h/apis/trusted-domains-service/v1/checkUrl",
            new { targetUrl = "https://www.ryzonx.xyz", contextUrl = "" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<TrustedDomainsResult>();
        Assert.Equal("", body!.ContextUrl);
    }

    #endregion

    #region Captcha / Desktop Login

    [Fact]
    public async Task DesktopLogin_GetChallenge_ReturnsHtml()
    {
        var resp = await _client.GetAsync("/captcha/app/login");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var ct = resp.Content.Headers.ContentType?.MediaType ?? "";
        Assert.Contains("text/html", ct);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("Verification", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Ryzon", body);
        Assert.Contains("__CONFIG__", body);
    }

    [Fact]
    public async Task DesktopLogin_ChallengeHasSecurityHeaders()
    {
        var resp = await _client.GetAsync("/captcha/app/login");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("no-store", resp.Content.Headers.CacheControl?.ToString());
        Assert.Equal("no-referrer", resp.Headers.GetValues("Referrer-Policy").FirstOrDefault());
        Assert.Equal("nosniff", resp.Headers.GetValues("X-Content-Type-Options").FirstOrDefault());
    }

    [Fact]
    public async Task DesktopLogin_Challenge_UnconfiguredShowsUnavailable()
    {
        var body = await _client.GetStringAsync("/captcha/app/login");
        Assert.Contains("__CONFIG__", body);
        Assert.Contains("Login verification is unavailable", body);
    }

    [Fact]
    public async Task DesktopLogin_RouteNotRedirectedToRoot()
    {
        var req = new HttpRequestMessage(HttpMethod.Get,
            "https://www.ryzonx.xyz/captcha/app/login");
        var resp = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.DoesNotContain("hi u found", await resp.Content.ReadAsStringAsync());
    }

    #endregion

    #region Auth Routes

    [Fact]
    public async Task Login_NativeClient_NoToken_AcceptsRequest()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/_h/auth/v2/login");
        req.Headers.Add("User-Agent", "Roblox/0.742.0.7421053 RobloxApp/0.742.0.7421053");
        req.Content = JsonContent.Create(new
        {
            ctype = "Username",
            cvalue = "nonexistent",
            password = "testpass123"
        });
        var resp = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Login_WebClient_NoToken_RejectsWithHumanRequired()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/_h/auth/v2/login");
        req.Content = JsonContent.Create(new
        {
            ctype = "Username",
            cvalue = "nonexistent",
            password = "testpass123"
        });
        var resp = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
    }

    [Fact]
    public async Task Signup_ClientDomain_Returns404()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "https://www.ryzonx.xyz/_h/auth/v2/signup");
        req.Headers.Host = "www.ryzonx.xyz";
        req.Content = JsonContent.Create(new
        {
            username = "testuser",
            password = "testpass1234",
            birthday = "2000-01-01"
        });
        var resp = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task Root_ClientDomain_ReturnsPlainText()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "https://www.ryzonx.xyz/");
        req.Headers.Host = "www.ryzonx.xyz";
        var resp = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Contains("hi u found the game server domain good boy", body);
    }

    #endregion

    #region User Settings

    [Fact]
    public async Task UserSettings_Platform_Returns200WithoutAuth()
    {
        var resp = await _client.GetAsync("/_h/apis/user-settings-api/v1/user-settings/platform");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    #endregion

    #region PlaceLauncher

    [Fact]
    public async Task PlaceLauncher_Unauthed_Returns401()
    {
        var resp = await _client.GetAsync("/_h/assetgame/Game/PlaceLauncher.ashx?placeId=1");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Negotiate_ReturnsEmpty_WithoutTicket()
    {
        var resp = await _client.GetAsync("/_h/auth/Login/Negotiate.ashx?suggest=");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();
        Assert.Equal("", body);
    }

    #endregion

    #region Economy

    [Fact]
    public async Task Currency_Prelogin_Returns401()
    {
        var resp = await _client.GetAsync("/_h/economy/users/0/currency");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    #endregion

    #region Moderation Reminder

    [Fact]
    public async Task ModerationReminder_Anonymous_ReturnsNoReminder()
    {
        var resp = await _client.GetAsync("/_h/usermoderation/v1/reminder");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadFromJsonAsync<ModerationReminderResult>();
        Assert.False(body!.ShouldSurfaceReminder);
        Assert.Equal(0, body.ReminderNumber);
    }

    #endregion
}

public record TrustedDomainsResult(string TargetUrlCategory, string UrlTrustCategory, string ContextUrl);

public record ModerationReminderResult(
    bool ShouldSurfaceReminder,
    string InterventionId,
    string ContentVariant,
    string PolicyViolation,
    int ReminderNumber,
    string ExperimentVariant,
    string NudgeType);
