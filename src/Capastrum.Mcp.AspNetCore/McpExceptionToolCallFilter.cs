using System.Diagnostics.CodeAnalysis;
using Capastrum.JsonRpc;
using Capastrum.Mcp.Protocol;

namespace Capastrum.Mcp.AspNetCore;

/// <summary>
/// Converts an unhandled tool exception into an MCP error result.
/// </summary>
public sealed class McpExceptionToolCallFilter : IMcpToolCallFilter
{
    /// <inheritdoc />
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A tool failure is reported to the client as an MCP error result.")]
    public async ValueTask<McpResult> InvokeAsync(
        McpToolCallContext context,
        McpToolCallContinuation continuation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(continuation);

        try
        {
            return await continuation(cancellationToken).ConfigureAwait(false);
        }
        catch (JsonRpcException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return McpToolResult.Error(exception.Message);
        }
    }
}
