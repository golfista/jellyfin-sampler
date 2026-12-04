using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.CantvComments.Services;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.CantvComments.Api;

/// <summary>camelCase JSON in/out, uniform error shape, viewer resolution.</summary>
public abstract class CantvControllerBase : ControllerBase
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    protected ActionResult Json(object? value, int status = 200)
        => new JsonResult(value, JsonOptions) { StatusCode = status };

    protected ActionResult Error(int status, string code, string message)
    {
        if (status == 429)
        {
            Response.Headers.RetryAfter = "10";
        }

        return Json(new ErrorDto(code, message), status);
    }

    /// <summary>Runs an action for a logged-in user, mapping ApiException to the error shape.</summary>
    protected ActionResult Run(ViewerFactory viewers, Func<Viewer, object?> action)
    {
        var viewer = viewers.From(User);
        if (viewer is null)
        {
            return Error(401, "unauthorized", "sign in as a user (API keys can't comment)");
        }

        try
        {
            var result = action(viewer);
            return result is null ? NoContent() : Json(result);
        }
        catch (ApiException e)
        {
            return Error(e.Status, e.Code, e.Message);
        }
    }
}
