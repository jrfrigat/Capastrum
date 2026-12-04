namespace Capastrum.Acp.ClaudeCode;

/// <summary>
/// Creates host options for launching Claude Code as an ACP agent.
/// </summary>
public static class ClaudeCodeLaunch
{
    /// <summary>The default npm package that provides the Claude Code ACP adapter.</summary>
    public const string DefaultNpxPackage = "@zed-industries/claude-code-acp";

    /// <summary>
    /// Launches a native ACP agent executable, such as the Claude Code bridge sample.
    /// </summary>
    /// <param name="executable">The native agent executable.</param>
    /// <param name="workspaceRoot">The workspace root.</param>
    /// <param name="arguments">Additional agent arguments.</param>
    /// <param name="environment">Additional environment variables.</param>
    /// <returns>The host options for the native agent.</returns>
    public static AcpClientOptions Native(
        string executable,
        string workspaceRoot,
        IReadOnlyList<string>? arguments = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);

        return new AcpClientOptions
        {
            Executable = executable,
            Arguments = arguments ?? [],
            WorkspaceRoot = workspaceRoot,
            Environment = environment,
        };
    }

    /// <summary>
    /// Launches the Claude Code ACP adapter through <c>npx</c>.
    /// </summary>
    /// <param name="workspaceRoot">The workspace root.</param>
    /// <param name="package">The npm package; the default adapter is used when null.</param>
    /// <param name="environment">Additional environment variables.</param>
    /// <returns>The host options for the npx adapter.</returns>
    public static AcpClientOptions Npx(
        string workspaceRoot,
        string? package = null,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);

        return new AcpClientOptions
        {
            Executable = "npx",
            Arguments = ["-y", package ?? DefaultNpxPackage],
            WorkspaceRoot = workspaceRoot,
            Environment = environment,
        };
    }
}
