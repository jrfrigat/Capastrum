using System.Globalization;

namespace Capastrum.Acp.ClaudeCode;

internal static class ClaudeCodeArguments
{
    public static IReadOnlyList<string> Build(
        ClaudeCodeAgentOptions options,
        ClaudeCodeSessionParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(parameters);

        var arguments = new List<string>
        {
            "--print",
            "--input-format", "stream-json",
            "--output-format", "stream-json",
            "--verbose",
            "--permission-prompt-tool", "stdio",
        };

        if (options.IncludePartialMessages)
        {
            arguments.Add("--include-partial-messages");
        }

        if (parameters.Resume)
        {
            arguments.Add("--resume");
            arguments.Add(parameters.SessionId);
        }
        else
        {
            arguments.Add("--session-id");
            arguments.Add(parameters.SessionId);
        }

        AddValue(arguments, "--model", parameters.Model ?? options.Model);
        AddValue(arguments, "--permission-mode", parameters.PermissionMode ?? options.PermissionMode);
        AddValue(arguments, "--system-prompt", options.SystemPrompt);
        AddValue(arguments, "--append-system-prompt", options.AppendSystemPrompt);

        if (options.MaxTurns is { } maxTurns)
        {
            AddValue(arguments, "--max-turns", maxTurns.ToString(CultureInfo.InvariantCulture));
        }

        foreach (var directory in options.AdditionalDirectories
            .Concat(parameters.AdditionalDirectories)
            .Where(static directory => !string.IsNullOrWhiteSpace(directory))
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            arguments.Add("--add-dir");
            arguments.Add(directory);
        }

        AddList(arguments, "--allowedTools", options.AllowedTools);
        AddList(arguments, "--disallowedTools", options.DisallowedTools);

        var mcpConfig = ClaudeCodeProtocol.CreateMcpConfig(parameters.McpServers);
        if (mcpConfig is not null)
        {
            arguments.Add("--mcp-config");
            arguments.Add(mcpConfig);

            if (options.StrictMcpConfig)
            {
                arguments.Add("--strict-mcp-config");
            }
        }

        arguments.AddRange(options.Arguments);
        return arguments;
    }

    private static void AddValue(List<string> arguments, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            arguments.Add(name);
            arguments.Add(value);
        }
    }

    private static void AddList(List<string> arguments, string name, IReadOnlyList<string> values)
    {
        if (values.Count == 0)
        {
            return;
        }

        arguments.Add(name);
        arguments.Add(string.Join(',', values));
    }
}
