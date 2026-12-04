namespace Capastrum.JsonRpc.Transports;

/// <summary>
/// Configures a <see cref="StreamableHttpJsonTransport"/>.
/// </summary>
public sealed class StreamableHttpTransportOptions
{
    /// <summary>The protocol version sent in the <c>MCP-Protocol-Version</c> header.</summary>
    public string? ProtocolVersion { get; init; }

    /// <summary>A bearer token added as <c>Authorization: Bearer</c>.</summary>
    public string? BearerToken { get; init; }

    /// <summary>Additional headers added to every request.</summary>
    public IReadOnlyDictionary<string, string>? Headers { get; init; }

    /// <summary>Whether to open a standalone GET stream when the transport starts.</summary>
    public bool EnableStandaloneGet { get; init; }

    /// <summary>
    /// The timeout for establishing each HTTP response, or null for no timeout. Long-lived
    /// streams are not limited by this value.
    /// </summary>
    public TimeSpan? Timeout { get; init; }
}
