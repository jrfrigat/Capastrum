using Microsoft.AspNetCore.Http;

namespace Capastrum.Mcp.AspNetCore;

/// <summary>
/// Exposes the current ASP.NET Core request to a tool handler.
/// </summary>
public static class McpRequestContextAccessor
{
    private static readonly AsyncLocal<McpRequestContext?> Value = new();

    /// <summary>The request of the tool call running on this async flow.</summary>
    public static McpRequestContext? CurrentContext => Value.Value;

    internal static IDisposable Push(HttpContext httpContext)
    {
        var previous = Value.Value;
        Value.Value = new McpRequestContext(httpContext);
        return new Restore(previous);
    }

    private sealed class Restore : IDisposable
    {
        private readonly McpRequestContext? _previous;

        public Restore(McpRequestContext? previous)
        {
            _previous = previous;
        }

        public void Dispose()
        {
            Value.Value = _previous;
            GC.SuppressFinalize(this);
        }
    }
}
