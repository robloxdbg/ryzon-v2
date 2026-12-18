using Microsoft.AspNetCore.Http;
using Rbx.Api.Infrastructure;
using Rbx.Api.Site.Security;
using Xunit;

namespace Rbx.Api.Tests;

public class AndroidAppTests
{
    const string App = "Mozilla/5.0 (7600MB; 1080x2201; 420x420; 411x838; Google Pixel 6; 13) AppleWebKit/537.36 (KHTML, like Gecko)  ROBLOX Android App 2.742.1059 Phone Hybrid()  GooglePlayStore RobloxApp/2.742.1059 (GlobalDist; GooglePlayStore)";
    const string Browser = "Mozilla/5.0 (Linux; Android 13; Pixel 6) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Mobile Safari/537.36";

    static async Task<string> Page(string ua)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = "GET"; ctx.Request.Headers.UserAgent = ua;
        var body = new MemoryStream(); ctx.Response.Body = body;
        await new DeviceMetaMiddleware(async c =>
        {
            c.Response.ContentType = "text/html";
            await c.Response.WriteAsync("<meta name=\"device-meta\" data-device-type=\"computer\" /><main class=\"container-main\" id=\"x\">");
        }).InvokeAsync(ctx);
        return System.Text.Encoding.UTF8.GetString(body.ToArray());
    }

    // What www.roblox.com sends for the same user agents.
    [Fact]
    public async Task The_app_gets_in_app_pages_and_a_phone_browser_does_not()
    {
        var app = await Page(App);
        foreach (var s in new[] { "data-device-type=\"phone\"", "data-is-in-app=\"true\"", "data-is-android-app=\"true\"", "data-is-universal-app=\"true\"", "data-app-type=\"android\"", "no-header-nav touch on-phone in-app" }) Assert.Contains(s, app);
        Assert.Contains("data-device-type=\"tablet\"", await Page(App.Replace(" Phone ", " Tablet ")));
        var web = await Page(Browser);
        foreach (var s in new[] { "data-device-type=\"phone\"", "data-is-in-app=\"false\"", "data-is-android-app=\"false\"", "data-app-type=\"unknown\"" }) Assert.Contains(s, web);
        Assert.DoesNotContain("in-app ", web.Split("<main")[1]);
    }

    [Fact]
    public void Device_lists_name_the_app()
    {
        Assert.Equal("Roblox app on Android", SecurityStore.Label(App));
        Assert.Equal("Chrome on Android", SecurityStore.Label(Browser));
    }
}
