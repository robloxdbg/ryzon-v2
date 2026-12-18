using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Rbx.Api.Infrastructure;

// Counts the database commands each request runs and logs the expensive ones (over Diagnostics:SlowRequestMs,
// default 500, or over Diagnostics:MaxQueries, default 20), so a loop that queries once per row shows up in the log
// with its path. The count rides in an AsyncLocal, so it covers every AppDb the request uses.
public sealed class RequestCost(RequestDelegate next, ILogger<RequestCost> log, IConfiguration cfg)
{
    sealed class Tally { public int Queries; public double DbMs; }
    static readonly AsyncLocal<Tally?> Current = new();

    readonly int slowMs = cfg.GetValue("Diagnostics:SlowRequestMs", 500);
    readonly int maxQueries = cfg.GetValue("Diagnostics:MaxQueries", 20);

    public async Task InvokeAsync(HttpContext ctx)
    {
        var tally = Current.Value = new Tally();
        var clock = Stopwatch.StartNew();
        try { await next(ctx); }
        finally
        {
            var ms = clock.Elapsed.TotalMilliseconds;
            // Long-lived responses (streams, long polls, file downloads) are not slow requests.
            var streaming = ctx.Response.ContentType?.StartsWith("text/event-stream", StringComparison.OrdinalIgnoreCase) == true
                || ctx.Request.Path.Value?.Contains("signalr", StringComparison.OrdinalIgnoreCase) == true || ctx.WebSockets.IsWebSocketRequest;
            if (!streaming && (ms > slowMs || tally.Queries > maxQueries))
                log.LogWarning("slow request {Method} {Path} {Status}: {Ms} ms, {Queries} queries ({DbMs} ms in the database)",
                    ctx.Request.Method, Site.DropTelemetry.Redact(ctx.Request.Path.Value), ctx.Response.StatusCode, (int)ms, tally.Queries, (int)tally.DbMs);
            Current.Value = null;
        }
    }

    public sealed class Interceptor : DbCommandInterceptor
    {
        static void Count(CommandExecutedEventData e) { if (Current.Value is { } t) { Interlocked.Increment(ref t.Queries); t.DbMs += e.Duration.TotalMilliseconds; } }

        public override DbDataReader ReaderExecuted(DbCommand c, CommandExecutedEventData e, DbDataReader r) { Count(e); return r; }
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand c, CommandExecutedEventData e, DbDataReader r, CancellationToken t = default) { Count(e); return ValueTask.FromResult(r); }
        public override object? ScalarExecuted(DbCommand c, CommandExecutedEventData e, object? r) { Count(e); return r; }
        public override ValueTask<object?> ScalarExecutedAsync(DbCommand c, CommandExecutedEventData e, object? r, CancellationToken t = default) { Count(e); return ValueTask.FromResult(r); }
        public override int NonQueryExecuted(DbCommand c, CommandExecutedEventData e, int r) { Count(e); return r; }
        public override ValueTask<int> NonQueryExecutedAsync(DbCommand c, CommandExecutedEventData e, int r, CancellationToken t = default) { Count(e); return ValueTask.FromResult(r); }
    }
}
