using System.Text.Json;
using Capastrum.Acp.ClaudeCode;
using Capastrum.Acp.Protocol;
using Xunit;

namespace Capastrum.Acp.ClaudeCode.Tests;

public sealed class ClaudeCodeArgumentsTests
{
    [Fact]
    public void NewSessionUsesSessionId()
    {
        var arguments = Build(
            new ClaudeCodeAgentOptions(),
            new ClaudeCodeSessionParameters
            {
                SessionId = "11111111-1111-1111-1111-111111111111",
                WorkingDirectory = "/tmp",
            });

        AssertContainsSequence(arguments, "--print", "--input-format", "stream-json");
        AssertContainsSequence(arguments, "--output-format", "stream-json");
        AssertContainsSequence(arguments, "--permission-prompt-tool", "stdio");
        AssertContainsSequence(
            arguments,
            "--session-id",
            "11111111-1111-1111-1111-111111111111");

        Assert.DoesNotContain("--resume", arguments);
    }

    [Fact]
    public void ResumeUsesResumeFlag()
    {
        var arguments = Build(
            new ClaudeCodeAgentOptions(),
            new ClaudeCodeSessionParameters
            {
                SessionId = "22222222-2222-2222-2222-222222222222",
                WorkingDirectory = "/tmp",
                Resume = true,
            });

        AssertContainsSequence(
            arguments,
            "--resume",
            "22222222-2222-2222-2222-222222222222");

        Assert.DoesNotContain("--session-id", arguments);
    }

    [Fact]
    public void OptionsArePassedToTheCommandLine()
    {
        var options = new ClaudeCodeAgentOptions
        {
            Model = "sonnet",
            PermissionMode = "acceptEdits",
            MaxTurns = 3,
            SystemPrompt = "system",
            AppendSystemPrompt = "append",
            AdditionalDirectories = ["/work/extra"],
            AllowedTools = ["Bash", "Read"],
            DisallowedTools = ["Edit"],
        };

        var arguments = Build(
            options,
            new ClaudeCodeSessionParameters
            {
                SessionId = "33333333-3333-3333-3333-333333333333",
                WorkingDirectory = "/tmp",
            });

        AssertContainsSequence(arguments, "--model", "sonnet");
        AssertContainsSequence(arguments, "--permission-mode", "acceptEdits");
        AssertContainsSequence(arguments, "--max-turns", "3");
        AssertContainsSequence(arguments, "--system-prompt", "system");
        AssertContainsSequence(arguments, "--append-system-prompt", "append");
        AssertContainsSequence(arguments, "--add-dir", "/work/extra");
        AssertContainsSequence(arguments, "--allowedTools", "Bash,Read");
        AssertContainsSequence(arguments, "--disallowedTools", "Edit");
    }

    [Fact]
    public void McpServersBecomeMcpConfig()
    {
        var parameters = new ClaudeCodeSessionParameters
        {
            SessionId = "44444444-4444-4444-4444-444444444444",
            WorkingDirectory = "/tmp",
            McpServers =
            [
                new AcpMcpServer
                {
                    Name = "local",
                    Command = "npx",
                    Args = ["-y", "@scope/server"],
                    Environment = new Dictionary<string, string> { ["TOKEN"] = "secret" },
                },
                new AcpMcpServer
                {
                    Name = "remote",
                    Type = "http",
                    Url = "https://example.com/mcp",
                    Headers = [new AcpHttpHeader { Name = "X-Test", Value = "value" }],
                },
            ],
        };

        var arguments = Build(new ClaudeCodeAgentOptions(), parameters);

        Assert.Contains("--strict-mcp-config", arguments);
        var index = IndexOf(arguments, "--mcp-config");
        Assert.True(index >= 0 && index + 1 < arguments.Count, "The MCP config argument is missing.");

        using var document = JsonDocument.Parse(arguments[index + 1]);
        var servers = document.RootElement.GetProperty("mcpServers");

        var local = servers.GetProperty("local");
        Assert.Equal("npx", local.GetProperty("command").GetString());
        Assert.Equal("-y", local.GetProperty("args")[0].GetString());
        Assert.Equal("secret", local.GetProperty("env").GetProperty("TOKEN").GetString());

        var remote = servers.GetProperty("remote");
        Assert.Equal("http", remote.GetProperty("type").GetString());
        Assert.Equal("https://example.com/mcp", remote.GetProperty("url").GetString());
        Assert.Equal("value", remote.GetProperty("headers").GetProperty("X-Test").GetString());
    }

    [Fact]
    public void NoMcpServersMeansNoMcpArguments()
    {
        var arguments = Build(
            new ClaudeCodeAgentOptions(),
            new ClaudeCodeSessionParameters
            {
                SessionId = "55555555-5555-5555-5555-555555555555",
                WorkingDirectory = "/tmp",
            });

        Assert.DoesNotContain("--mcp-config", arguments);
        Assert.DoesNotContain("--strict-mcp-config", arguments);
    }

    private static IReadOnlyList<string> Build(
        ClaudeCodeAgentOptions options,
        ClaudeCodeSessionParameters parameters) =>
        ClaudeCodeArguments.Build(options, parameters);

    private static int IndexOf(IReadOnlyList<string> arguments, string value)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            if (string.Equals(arguments[index], value, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private static void AssertContainsSequence(
        IReadOnlyList<string> arguments,
        params string[] sequence)
    {
        for (var start = 0; start <= arguments.Count - sequence.Length; start++)
        {
            var matches = true;

            for (var offset = 0; offset < sequence.Length; offset++)
            {
                if (!string.Equals(
                    arguments[start + offset],
                    sequence[offset],
                    StringComparison.Ordinal))
                {
                    matches = false;
                    break;
                }
            }

            if (matches)
            {
                return;
            }
        }

        Assert.Fail(
            $"Expected sequence [{string.Join(", ", sequence)}] in [{string.Join(", ", arguments)}].");
    }
}
