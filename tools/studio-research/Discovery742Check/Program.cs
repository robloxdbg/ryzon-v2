using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rbx.Api.Data;
using Rbx.Api.Infrastructure;
using Rbx.Api.Site;

// Local controller integration fixture: ephemeral in-memory database, loopback
// HTTP listener, no production API/config/cookies and no real player admission.
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Configuration["Platform:ConfigFile"] = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".missing");
// Share the same isolated store across request scopes.
var database = Guid.NewGuid().ToString();
builder.Services.AddDbContext<AppDb>(o => o.UseInMemoryDatabase(database));
builder.Services.AddSingleton<PlatformConfig>();
builder.Services.AddSingleton<GameJobs>();
await using var app = builder.Build();
app.Use(async (context, next) => {
    if (context.Request.Headers["X-Synthetic-Test-User"] == "7")
        context.Items[SessionMiddleware.ItemKey] = new CurrentUser(7, "Fixture", "Fixture", false, "synthetic", "synthetic");
    try { await next(); }
    catch (ApiException error) { context.Response.StatusCode = error.Status; await context.Response.WriteAsJsonAsync(ApiErrorEnvelope.One(error.Code, error.Message)); }
});
PlatformController Controller(HttpContext context, AppDb db, PlatformConfig config) =>
    new(db, config, NullLogger<PlatformController>.Instance, app.Configuration) { ControllerContext = new ControllerContext { HttpContext = context } };
app.MapPost("/_h/apis/discovery-api/omni-recommendation", async (HttpContext c, AppDb db, PlatformConfig config) => Results.Json(await Controller(c, db, config).OmniRecommendation()));
app.MapPost("/_h/apis/discovery-api/omni-recommendation-metadata", async (HttpContext c, AppDb db, PlatformConfig config) => Results.Json(await Controller(c, db, config).OmniRecommendationMetadata()));
using (var scope = app.Services.CreateScope()) {
    var db = scope.ServiceProvider.GetRequiredService<AppDb>();
    db.Experiences.AddRange(
        new Experience { Id = 1, RootPlaceId = 101, Name = "Public", IsPublic = true, Visits = 20 },
        new Experience { Id = 2, RootPlaceId = 102, Name = "PRIVATE MUST NOT LEAK", Description = "Private description", IsPublic = false, Visits = 10000 },
        new Experience { Id = 3, RootPlaceId = 103, Name = "Continue", IsPublic = true, Visits = 10 });
    db.ExperiencePlays.AddRange(new ExperiencePlay { UserId = 7, ExperienceId = 2 }, new ExperiencePlay { UserId = 7, ExperienceId = 3 });
    await db.SaveChangesAsync();
}
await app.StartAsync();
var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
using var http = new HttpClient { BaseAddress = new Uri(address) };
const string route = "/_h/apis/discovery-api/omni-recommendation";
void Require(bool value, string message) { if (!value) throw new Exception(message); }
async Task<JsonDocument> Feed(bool authenticated) {
    using var request = new HttpRequestMessage(HttpMethod.Post, route) { Content = JsonContent.Create(new { pageType = "Home" }) };
    if (authenticated) request.Headers.Add("X-Synthetic-Test-User", "7");
    using var response = await http.SendAsync(request);
    Require(response.StatusCode == HttpStatusCode.OK, "Discovery request failed");
    Require(response.Headers.CacheControl?.NoStore == true, "Personalized discovery response is cacheable");
    return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
}
using (var anonymous = await Feed(false)) {
    var root = anonymous.RootElement;
    Require(root.GetProperty("pageType").GetString() == "Home", "Missing home feed contract");
    Require(!root.GetProperty("isSessionExpired").GetBoolean(), "Anonymous feed was marked expired");
    Require(!root.GetProperty("contentMetadata").GetProperty("Game").TryGetProperty("2", out _), "Private experience leaked in feed");
    Require(root.GetProperty("sorts").EnumerateArray().All(s => s.GetProperty("topic").GetString() != "Continue"), "Anonymous feed contains history");
}
using (var authenticated = await Feed(true)) {
    var sorts = authenticated.RootElement.GetProperty("sorts");
    var continuation = sorts.EnumerateArray().Single(s => s.GetProperty("topic").GetString() == "Continue");
    Require(continuation.GetProperty("recommendationList").EnumerateArray().All(r => r.GetProperty("contentId").GetInt64() == 3), "Private or unrelated history leaked");
}
using (var response = await http.PostAsJsonAsync(route + "-metadata", new { universeIds = new[] { 1, 2, 3 } })) {
    Require(response.StatusCode == HttpStatusCode.OK, "Metadata lookup failed");
    using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    var games = json.RootElement.GetProperty("contentMetadata").GetProperty("Game");
    Require(games.TryGetProperty("1", out _) && games.TryGetProperty("3", out _) && !games.TryGetProperty("2", out _), "Metadata does not respect public visibility");
}
foreach (var body in new[] { "{", "{\"contentId\":true}", "{\"universeIds\":[-1]}", JsonSerializer.Serialize(new { universeIds = Enumerable.Range(1, 101) }) }) {
    using var response = await http.PostAsync(route + "-metadata", new StringContent(body, Encoding.UTF8, "application/json"));
    Require(response.StatusCode == HttpStatusCode.BadRequest, "Invalid metadata request was not rejected");
}
Console.WriteLine("PASS anonymous discovery HTTP200; no private games/history; authenticated Continue isolated; metadata hides private IDs; malformed/type-invalid/over-limit requests HTTP400; responses no-store.");
await app.StopAsync();
