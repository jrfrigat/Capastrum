using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Capastrum.Mcp.AspNetCore;

/// <summary>
/// Maps the Capastrum MCP server as an ASP.NET Core endpoint.
/// </summary>
public static class McpEndpointRouteBuilderExtensions
{
    private static readonly string[] Methods =
        ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    /// <summary>
    /// Maps an MCP endpoint that serves 2026-07-28 stateless requests and 2025-11-25 sessions.
    /// Only POST carries a JSON-RPC request; DELETE closes a legacy session; other methods
    /// receive 405. Subscriptions and streaming are not available.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="pattern">The endpoint pattern.</param>
    /// <returns>The endpoint convention builder.</returns>
    public static IEndpointConventionBuilder MapCapastrumMcp(
        this IEndpointRouteBuilder endpoints,
        string pattern = "/mcp")
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);

        return endpoints.MapMethods(pattern, Methods, HandleAsync);
    }

    private static async Task HandleAsync(HttpContext context)
    {
        var server = context.RequestServices.GetRequiredService<McpServer>();

        using var scope = McpRequestContextAccessor.Push(context);

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in context.Request.Headers)
        {
            headers[header.Key] = header.Value.ToString();
        }

        var body = await ReadBodyAsync(context.Request, context.RequestAborted)
            .ConfigureAwait(false);

        var response = await server.HandleHttpRequestAsync(
            new McpHttpRequest
            {
                Method = context.Request.Method,
                Headers = headers,
                Body = body,
            },
            context.RequestAborted).ConfigureAwait(false);

        context.Response.StatusCode = response.StatusCode;

        if (response.Headers is { Count: > 0 } responseHeaders)
        {
            foreach (var header in responseHeaders)
            {
                context.Response.Headers[header.Key] = header.Value;
            }
        }

        if (response.ContentType is not null)
        {
            context.Response.ContentType = response.ContentType;
        }

        if (!response.Body.IsEmpty)
        {
            await context.Response.Body
                .WriteAsync(response.Body, context.RequestAborted)
                .ConfigureAwait(false);
        }
    }

    private static async Task<ReadOnlyMemory<byte>> ReadBodyAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        using var memory = new MemoryStream();
        await request.Body.CopyToAsync(memory, cancellationToken).ConfigureAwait(false);
        return memory.ToArray();
    }
}
