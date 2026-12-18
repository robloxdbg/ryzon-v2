using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Rbx.Api.Infrastructure;


public class ApiException(int status, int code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public int Code { get; } = code;

    public static ApiException BadRequest(int code, string msg) => new(400, code, msg);
    public static ApiException NotFound(string msg = "Not found") => new(404, 0, msg);
    public static ApiException Forbidden(int code, string msg) => new(403, code, msg);
    public static ApiException Unauthorized() => new(401, 0, "Authorization has been denied for this request.");
    public static ApiException Conflict(int code, string msg) => new(409, code, msg);
}

public record ApiError(int Code, string Message);
public record ApiErrorEnvelope(IReadOnlyList<ApiError> Errors)
{
    public static ApiErrorEnvelope One(int code, string message) => new([new ApiError(code, message)]);
}

public class ApiExceptionFilter(ILogger<ApiExceptionFilter> log) : IExceptionFilter
{
    public void OnException(ExceptionContext ctx)
    {
        if (ctx.Exception is ApiException e)
        {
            ctx.Result = new ObjectResult(ApiErrorEnvelope.One(e.Code, e.Message)) { StatusCode = e.Status };
            ctx.ExceptionHandled = true;
        }
        // A body that isn't JSON, or isn't the shape the action reads, and text Postgres can't store (a NUL character) or a
        // negative offset: the caller's mistake, not a server error.
        else if (BadInput(ctx.Exception))
        {
            log.LogWarning("bad request input on {Path}: {Type} {Message}", ctx.HttpContext.Request.Path, ctx.Exception.GetType().Name, ctx.Exception.Message);
            ctx.Result = new BadRequestObjectResult(ApiErrorEnvelope.One(0, "The request is invalid."));
            ctx.ExceptionHandled = true;
        }
    }

    static bool BadInput(Exception e) => e is System.Text.Json.JsonException
        || e is KeyNotFoundException or InvalidOperationException or FormatException && e.Source?.StartsWith("System.Text.Json", StringComparison.Ordinal) == true // wrong element types come as "System.Text.Json.Rethrowable"
        || (e as Npgsql.PostgresException ?? e.InnerException as Npgsql.PostgresException) is { SqlState: "22021" or "2201X" or "2201W" };
}

public static class ValidationResponse
{
    
    public static IActionResult Factory(ActionContext ctx)
    {
        var msg = ctx.ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage).FirstOrDefault(m => !string.IsNullOrEmpty(m)) ?? "The request is invalid.";
        return new BadRequestObjectResult(ApiErrorEnvelope.One(0, msg));
    }
}
