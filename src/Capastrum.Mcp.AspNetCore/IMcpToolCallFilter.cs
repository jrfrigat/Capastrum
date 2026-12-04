using Capastrum.Mcp.Protocol;

namespace Capastrum.Mcp.AspNetCore;

/// <summary>
/// The continuation of a tool call filter.
/// </summary>
/// <param name="cancellationToken">The call cancellation token.</param>
/// <returns>The tool result.</returns>
public delegate ValueTask<McpResult> McpToolCallContinuation(CancellationToken cancellationToken);

/// <summary>
/// Wraps a tool call in the ASP.NET Core host.
/// </summary>
public interface IMcpToolCallFilter
{
    /// <summary>Invokes the filter.</summary>
    /// <param name="context">The tool call context.</param>
    /// <param name="continuation">The next filter or the tool handler.</param>
    /// <param name="cancellationToken">The call cancellation token.</param>
    /// <returns>The tool result.</returns>
    ValueTask<McpResult> InvokeAsync(
        McpToolCallContext context,
        McpToolCallContinuation continuation,
        CancellationToken cancellationToken);
}
