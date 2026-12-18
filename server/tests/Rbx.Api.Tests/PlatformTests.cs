using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Rbx.Api.Infrastructure;
using Xunit;

namespace Rbx.Api.Tests;

public class PlatformTests
{
    static async Task<(int Status, bool Passed)> ClientDomain(string host, string path, string method = "GET")
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Site:ClientDomain"] = "client.test" }).Build();
        var passed = false;
        var ctx = new DefaultHttpContext();
        ctx.Request.Host = new HostString(host); ctx.Request.Path = path; ctx.Request.Method = method;
        await new ClientDomainMiddleware(_ => { passed = true; return Task.CompletedTask; }, cfg).InvokeAsync(ctx);
        return (ctx.Response.StatusCode, passed);
    }

    [Theory]
    [InlineData("client.test", "/signup")]
    [InlineData("WWW.CLIENT.TEST", "/SignUp/")]
    [InlineData("apis.client.test", "/CreateAccount")]
    [InlineData("client.test:443", "/account/signupredir")]
    public async Task ClientDomain_HasNoSignup(string host, string path) => Assert.Equal((404, false), await ClientDomain(host, path));

    [Theory]
    [InlineData("client.test", "/", false)]
    [InlineData("client.test", "/login", true)]
    [InlineData("apis.client.test", "/", true)]
    [InlineData("site.test", "/signup", true)]
    [InlineData("notclient.test", "/signup", true)]
    [InlineData("client.test.evil.test", "/signup", true)]
    public async Task ClientDomain_RootPageAndOtherHosts(string host, string path, bool passed) => Assert.Equal((200, passed), await ClientDomain(host, path));

    [Theory]
    [InlineData("/_h/avatar/v1/avatar/render", true)]
    [InlineData("/_h/avatar/v1//avatar/render", true)]
    [InlineData("/v1/catalog/items//details", true)]
    [InlineData("/_h/avatar/v1/avatar", false)]
    public void ExpensivePaths(string path, bool expensive) => Assert.Equal(expensive, RateLimits.IsExpensive(path));

    [Fact]
    public void WrongJsonShapeIsABadRequest_OtherErrorsAreNot()
    {
        static bool Handled(Action act)
        {
            var ctx = new ExceptionContext(new(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()), []) { Exception = Assert.ThrowsAny<Exception>(act) };
            new ApiExceptionFilter(NullLogger<ApiExceptionFilter>.Instance).OnException(ctx);
            return ctx.ExceptionHandled;
        }
        var array = JsonDocument.Parse("[]").RootElement;
        Assert.True(Handled(() => array.TryGetProperty("x", out _)));
        Assert.True(Handled(() => JsonDocument.Parse("{").Dispose()));
        Assert.True(Handled(() => JsonDocument.Parse("{}").RootElement.GetProperty("x")));
        Assert.True(Handled(() => JsonDocument.Parse("1.5").RootElement.GetInt64()));
        Assert.False(Handled(() => int.Parse("x")));
        Assert.False(Handled(() => Array.Empty<int>().First()));
    }
}
