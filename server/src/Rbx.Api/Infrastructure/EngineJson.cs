using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Rbx.Api.Infrastructure;

public static class EngineJson
{
    public static readonly JsonSerializerOptions Exact = new() { PropertyNamingPolicy = null, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static JsonResult Of(object? value, int status = StatusCodes.Status200OK) => new(value, Exact) { StatusCode = status };

    public static IActionResult Keep(IActionResult result) =>
        result is ObjectResult o ? new JsonResult(o.Value, Exact) { StatusCode = o.StatusCode ?? StatusCodes.Status200OK } : result;
}
