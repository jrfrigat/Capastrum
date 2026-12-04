namespace Capastrum.Acp.ClaudeCode;

/// <summary>
/// Configures the native Claude Code ACP agent.
/// </summary>
public sealed class ClaudeCodeAgentOptions
{
    /// <summary>The Claude Code executable. Defaults to <c>claude</c>.</summary>
    public string Executable { get; init; } = "claude";

    /// <summary>Additional arguments passed to the Claude Code executable.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>Additional environment variables for the Claude Code process.</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>The model alias or identifier passed to Claude Code.</summary>
    public string? Model { get; init; }

    /// <summary>The permission mode passed to Claude Code.</summary>
    public string? PermissionMode { get; init; }

    /// <summary>A replacement system prompt.</summary>
    public string? SystemPrompt { get; init; }

    /// <summary>Text appended to the default system prompt.</summary>
    public string? AppendSystemPrompt { get; init; }

    /// <summary>Additional directories Claude Code may access.</summary>
    public IReadOnlyList<string> AdditionalDirectories { get; init; } = [];

    /// <summary>Tools allowed without a permission prompt.</summary>
    public IReadOnlyList<string> AllowedTools { get; init; } = [];

    /// <summary>Tools removed from the model's context.</summary>
    public IReadOnlyList<string> DisallowedTools { get; init; } = [];

    /// <summary>The maximum number of agent turns per prompt.</summary>
    public int? MaxTurns { get; init; }

    /// <summary>Whether Claude Code emits partial message events. Defaults to <c>true</c>.</summary>
    public bool IncludePartialMessages { get; init; } = true;

    /// <summary>Whether session MCP servers replace the local MCP configuration. Defaults to <c>true</c>.</summary>
    public bool StrictMcpConfig { get; init; } = true;

    /// <summary>Receives every line Claude Code writes to standard error.</summary>
    public Action<string>? StandardErrorReceived { get; init; }
}
