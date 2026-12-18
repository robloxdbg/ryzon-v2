using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Rbx.Api.Data;

namespace Rbx.Api.Infrastructure;

// users."Settings" (a JSON text column) is shared by many features; writing it with a row lock keeps two concurrent
// edits of different keys from overwriting each other. Joins the caller's transaction if one is open.
// Note: a tracked User entity loaded earlier in the same request still holds the old Settings; don't SaveChanges it after.
public static class UserSettingsStore
{
    public static async Task UpdateAsync(AppDb db, long userId, Action<JsonObject> edit)
    {
        var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync() : null;
        try
        {
            var raw = (await db.Database.SqlQuery<string>($"""SELECT "Settings" AS "Value" FROM users WHERE "Id" = {userId} FOR UPDATE""").ToListAsync())
                .FirstOrDefault() ?? throw ApiException.NotFound("User not found");
            // Strict here: never overwrite settings we couldn't read.
            var o = JsonNode.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw) as JsonObject ?? throw new InvalidOperationException($"users.Settings of {userId} is not a JSON object");
            edit(o);
            var json = o.ToJsonString();
            await db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE users SET "Settings" = {json} WHERE "Id" = {userId}""");
            if (tx is not null) await tx.CommitAsync();
        }
        finally { if (tx is not null) await tx.DisposeAsync(); }
    }

    public static async Task<JsonObject> ReadAsync(AppDb db, long userId) =>
        Parse((await db.Database.SqlQuery<string>($"""SELECT "Settings" AS "Value" FROM users WHERE "Id" = {userId}""").ToListAsync()).FirstOrDefault()
            ?? throw ApiException.NotFound("User not found"));

    static JsonObject Parse(string? raw)
    {
        try { return JsonNode.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw) as JsonObject ?? new JsonObject(); }
        catch (System.Text.Json.JsonException) { return new JsonObject(); }
    }
}
