namespace Capastrum.JsonRpc;

/// <summary>
/// A transport that opens a long-lived stream after the protocol handshake.
/// </summary>
public interface IStartableJsonRpcTransport : IJsonRpcTransport
{
    /// <summary>
    /// Starts the post-handshake stream. Calling it more than once has no additional effect.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the stream has started or the transport does not need one.</returns>
    ValueTask StartAsync(CancellationToken cancellationToken = default);
}
