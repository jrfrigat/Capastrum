using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Capastrum.Mcp.AspNetCore;

/// <summary>
/// The ASP.NET Core request behind a tool call.
/// </summary>
public sealed class McpRequestContext
{
    internal McpRequestContext(HttpContext httpContext)
    {
        HttpContext = httpContext;
        RouteValues = httpContext.Request.RouteValues
            .Where(static pair => pair.Value is not null)
            .ToDictionary(
                static pair => pair.Key,
                static pair => pair.Value,
                StringComparer.OrdinalIgnoreCase);
        User = httpContext.User;
    }

    /// <summary>The current HTTP context.</summary>
    public HttpContext HttpContext { get; }

    /// <summary>The scoped request services.</summary>
    public IServiceProvider RequestServices => HttpContext.RequestServices;

    /// <summary>The authenticated user.</summary>
    public ClaimsPrincipal User { get; }

    /// <summary>The route values of the endpoint.</summary>
    public IReadOnlyDictionary<string, object?> RouteValues { get; }
}
