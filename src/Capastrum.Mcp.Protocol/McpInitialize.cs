using System.Text.Json.Serialization;

namespace Capastrum.Mcp.Protocol;

/// <summary>
/// Parameters for the legacy <c>initialize</c> request.
/// </summary>
public sealed record McpInitializeRequestParams
{
    /// <summary>The protocol revision requested by the client.</summary>
    [JsonPropertyName("protocolVersion")]
    public required string ProtocolVersion { get; init; }

    /// <summary>The client capabilities.</summary>
    [JsonPropertyName("capabilities")]
    public required McpClientCapabilities Capabilities { get; init; }

    /// <summary>The client implementation.</summary>
    [JsonPropertyName("clientInfo")]
    public required McpImplementation ClientInfo { get; init; }
}

/// <summary>
/// The result of the legacy <c>initialize</c> request.
/// </summary>
public sealed record McpInitializeResult
{
    /// <summary>The protocol revision selected by the server.</summary>
    [JsonPropertyName("protocolVersion")]
    public required string ProtocolVersion { get; init; }

    /// <summary>The server capabilities.</summary>
    [JsonPropertyName("capabilities")]
    public required McpServerCapabilities Capabilities { get; init; }

    /// <summary>The server implementation.</summary>
    [JsonPropertyName("serverInfo")]
    public required McpImplementation ServerInfo { get; init; }

    /// <summary>Natural-language guidance about the server.</summary>
    [JsonPropertyName("instructions")]
    public string? Instructions { get; init; }
}
