using Capastrum.Acp.Protocol;

namespace Capastrum.Acp.ClaudeCode;

internal sealed record ClaudeCodeSessionParameters
{
    public required string SessionId { get; init; }

    public required string WorkingDirectory { get; init; }

    public string? Model { get; init; }

    public string? PermissionMode { get; init; }

    public bool Resume { get; init; }

    public IReadOnlyList<AcpMcpServer> McpServers { get; init; } = [];

    public IReadOnlyList<string> AdditionalDirectories { get; init; } = [];
}
