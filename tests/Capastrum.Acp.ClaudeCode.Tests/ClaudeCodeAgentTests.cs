using System.IO.Pipelines;
using Capastrum.Acp;
using Capastrum.Acp.ClaudeCode;
using Capastrum.Acp.Protocol;
using Capastrum.JsonRpc.Transports;
using Xunit;

namespace Capastrum.Acp.ClaudeCode.Tests;

public sealed class ClaudeCodeAgentTests
{
    private const string InitLine =
        "{\"type\":\"system\",\"subtype\":\"init\",\"session_id\":\"fake\",\"model\":\"fake\"}";

    private const string HelloLine =
        "{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_delta\","
        + "\"delta\":{\"type\":\"text_delta\",\"text\":\"Hello from fake\"}}}";

    private const string WorkingLine =
        "{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_delta\","
        + "\"delta\":{\"type\":\"text_delta\",\"text\":\"working\"}}}";

    private const string ResultLine =
        "{\"type\":\"result\",\"subtype\":\"success\",\"is_error\":false,"
        + "\"result\":\"done\",\"stop_reason\":\"end_turn\"}";

    private const string ToolUseLine =
        "{\"type\":\"assistant\",\"parent_tool_use_id\":null,"
        + "\"message\":{\"content\":[{\"type\":\"tool_use\",\"id\":\"tool-1\","
        + "\"name\":\"Bash\",\"input\":{\"command\":\"echo hi\"}}]}}";

    private const string ToolResultLine =
        "{\"type\":\"user\",\"message\":{\"content\":[{\"type\":\"tool_result\","
        + "\"tool_use_id\":\"tool-1\",\"is_error\":false,\"content\":\"hi\"}]}}";

    private const string PermissionLine =
        "{\"type\":\"control_request\",\"request_id\":\"perm-1\","
        + "\"request\":{\"subtype\":\"can_use_tool\",\"tool_name\":\"Bash\","
        + "\"input\":{\"command\":\"echo hi\"},\"tool_use_id\":\"tool-1\","
        + "\"description\":\"Run echo\"}}";

    [Fact]
    public async Task PromptStreamsTextAndCompletes()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var script = CreateScript(
                directory,
                "text",
                ["set /p line=", "echo " + InitLine, "echo " + HelloLine, "echo " + ResultLine],
                ["read line", Print(InitLine), Print(HelloLine), Print(ResultLine)]);

            await using var context = await AgentTestContext.StartAsync(script, directory);

            var updates = new List<AcpSessionUpdate>();
            context.Client.OnSessionUpdate(notification =>
            {
                lock (updates)
                {
                    updates.Add(notification.Update);
                }
            });

            var session = await context.Client.NewSessionAsync(directory);
            var response = await context.Client.SendPromptAsync(
                session.SessionId,
                [new AcpTextContent { Text = "hello" }]);

            Assert.Equal(AcpStopReason.EndTurn, response.StopReason);

            lock (updates)
            {
                Assert.Contains(
                    updates,
                    update => update is AcpAgentMessageChunk chunk
                        && chunk.Content is AcpTextContent text
                        && text.Text == "Hello from fake");
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PermissionRequestIsForwarded(bool allow)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var script = CreateScript(
                directory,
                "permission",
                [
                    "set /p line=",
                    "echo " + InitLine,
                    "echo " + PermissionLine,
                    "set /p line2=",
                    "set /p line3=",
                    "echo " + HelloLine,
                    "echo " + ResultLine,
                ],
                [
                    "read line",
                    Print(InitLine),
                    Print(PermissionLine),
                    "read line2",
                    "read line3",
                    Print(HelloLine),
                    Print(ResultLine),
                ]);

            await using var context = await AgentTestContext.StartAsync(script, directory);

            var permissionSeen = false;
            context.Client.OnActionConfirm((_, _) =>
            {
                permissionSeen = true;
                return ValueTask.FromResult(
                    allow ? ConfirmationResult.Allowed : ConfirmationResult.Denied);
            });

            var session = await context.Client.NewSessionAsync(directory);
            var response = await context.Client.SendPromptAsync(
                session.SessionId,
                [new AcpTextContent { Text = "hello" }]);

            Assert.Equal(AcpStopReason.EndTurn, response.StopReason);
            Assert.True(permissionSeen);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ToolCallsAreMapped()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var script = CreateScript(
                directory,
                "tools",
                [
                    "set /p line=",
                    "echo " + InitLine,
                    "echo " + ToolUseLine,
                    "echo " + ToolResultLine,
                    "echo " + HelloLine,
                    "echo " + ResultLine,
                ],
                [
                    "read line",
                    Print(InitLine),
                    Print(ToolUseLine),
                    Print(ToolResultLine),
                    Print(HelloLine),
                    Print(ResultLine),
                ]);

            await using var context = await AgentTestContext.StartAsync(script, directory);

            var updates = new List<AcpSessionUpdate>();
            context.Client.OnSessionUpdate(notification =>
            {
                lock (updates)
                {
                    updates.Add(notification.Update);
                }
            });

            var session = await context.Client.NewSessionAsync(directory);
            var response = await context.Client.SendPromptAsync(
                session.SessionId,
                [new AcpTextContent { Text = "hello" }]);

            Assert.Equal(AcpStopReason.EndTurn, response.StopReason);

            lock (updates)
            {
                Assert.Contains(
                    updates,
                    update => update is AcpToolCallNotification call
                        && call.ToolCallId == "tool-1"
                        && call.Status == AcpToolCallStatus.InProgress);

                Assert.Contains(
                    updates,
                    update => update is AcpToolCallUpdateNotification call
                        && call.ToolCallId == "tool-1"
                        && call.Status == AcpToolCallStatus.Completed);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task CancelReturnsCancelled()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var script = CreateScript(
                directory,
                "cancel",
                ["set /p line=", "echo " + InitLine, "echo " + WorkingLine, "ping -n 30 127.0.0.1 >nul"],
                ["read line", Print(InitLine), Print(WorkingLine), "sleep 30"]);

            await using var context = await AgentTestContext.StartAsync(script, directory);

            var working = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            context.Client.OnSessionUpdate(notification =>
            {
                if (notification.Update is AcpAgentMessageChunk chunk
                    && chunk.Content is AcpTextContent text
                    && text.Text == "working")
                {
                    working.TrySetResult(true);
                }
            });

            var session = await context.Client.NewSessionAsync(directory);
            var promptTask = context.Client.SendPromptAsync(
                session.SessionId,
                [new AcpTextContent { Text = "hello" }]).AsTask();

            await working.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await context.Client.CancelAsync(session.SessionId);

            var response = await promptTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(AcpStopReason.Cancelled, response.StopReason);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string Print(string line) => $"printf '%s\\n' '{line}'";

    private static string CreateScript(
        string directory,
        string name,
        IReadOnlyList<string> windowsLines,
        IReadOnlyList<string> unixLines)
    {
        var path = Path.Combine(
            directory,
            OperatingSystem.IsWindows() ? name + ".cmd" : name + ".sh");

        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(
                path,
                "@echo off\r\n" + string.Join("\r\n", windowsLines) + "\r\n");
        }
        else
        {
            File.WriteAllText(
                path,
                "#!/bin/sh\n" + string.Join("\n", unixLines) + "\n");

            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "capastrum-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class AgentTestContext : IAsyncDisposable
    {
        private readonly CancellationTokenSource _timeout;

        private AgentTestContext(
            ClaudeCodeAgent agent,
            AcpAgentClient client,
            CancellationTokenSource timeout)
        {
            Agent = agent;
            Client = client;
            _timeout = timeout;
        }

        public ClaudeCodeAgent Agent { get; }

        public AcpAgentClient Client { get; }

        public static async Task<AgentTestContext> StartAsync(string script, string directory)
        {
            var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var agent = new ClaudeCodeAgent(new ClaudeCodeAgentOptions
            {
                Executable = script,
            });

            var clientToServer = new Pipe();
            var serverToClient = new Pipe();

            _ = agent.RunAsync(
                clientToServer.Reader.AsStream(),
                serverToClient.Writer.AsStream(),
                timeout.Token);

            var client = await AcpAgentClient.ConnectAsync(
                new NewlineJsonTransport(
                    serverToClient.Reader.AsStream(),
                    clientToServer.Writer.AsStream()),
                new AcpClientOptions { WorkspaceRoot = directory },
                timeout.Token);

            return new AgentTestContext(agent, client, timeout);
        }

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            await Agent.DisposeAsync();
            await _timeout.CancelAsync();
            _timeout.Dispose();
        }
    }
}
