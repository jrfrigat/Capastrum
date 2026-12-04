using Capastrum.Acp.ClaudeCode;
using Xunit;

namespace Capastrum.Acp.ClaudeCode.Tests;

public sealed class ClaudeCodeRunnerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task ProbeFindsAnInstalledExecutable()
    {
        using var cancellation = new CancellationTokenSource(Timeout);

        var availability = await ClaudeCodeRunner.ProbeAsync("node", cancellation.Token);

        Assert.True(availability.Available, availability.Error);
        Assert.False(string.IsNullOrWhiteSpace(availability.Version));
    }

    [Fact]
    public async Task ProbeReportsAMissingExecutable()
    {
        using var cancellation = new CancellationTokenSource(Timeout);

        var availability = await ClaudeCodeRunner.ProbeAsync(
            $"missing-{Guid.NewGuid():N}",
            cancellation.Token);

        Assert.False(availability.Available);
        Assert.False(string.IsNullOrWhiteSpace(availability.Error));
    }

    [Fact]
    public async Task RunStreamsTextAndCompletes()
    {
        using var directory = new TemporaryDirectory();
        var executable = directory.WriteFakeClaude(
            """
            const readline = require('readline');
            const rl = readline.createInterface({ input: process.stdin });
            const send = value => process.stdout.write(JSON.stringify(value) + '\n');
            send({ type: 'system', subtype: 'init', session_id: 'fake-session' });
            rl.on('line', line => {
              const message = JSON.parse(line);
              if (message.type === 'user') {
                send({ type: 'stream_event', event: { type: 'content_block_delta', delta: { type: 'text_delta', text: 'hello' } } });
                send({ type: 'result', subtype: 'success', is_error: false, result: 'hello', stop_reason: 'end_turn' });
              }
            });
            """);

        await using var run = await StartAsync(directory, executable);
        var updates = await ReadUpdatesAsync(run);

        var result = await run.Completion.WaitAsync(Timeout);

        Assert.True(result.Succeeded, result.Error);
        Assert.Contains(updates, update => update is ClaudeCodeTextUpdate { Text: "hello" });
        Assert.Equal("end_turn", result.StopReason);
        Assert.Equal("hello", result.Text);
        Assert.False(string.IsNullOrWhiteSpace(result.SessionId));
    }

    [Fact]
    public async Task PermissionRequestIsAnswered()
    {
        using var directory = new TemporaryDirectory();
        var executable = directory.WriteFakeClaude(
            """
            const readline = require('readline');
            const rl = readline.createInterface({ input: process.stdin });
            const send = value => process.stdout.write(JSON.stringify(value) + '\n');
            send({ type: 'system', subtype: 'init', session_id: 'fake-session' });
            rl.on('line', line => {
              const message = JSON.parse(line);
              if (message.type === 'user') {
                send({
                  type: 'control_request',
                  request_id: 'permission-1',
                  request: {
                    subtype: 'can_use_tool',
                    tool_name: 'Bash',
                    input: { command: 'echo hi' },
                    description: 'Run echo',
                  },
                });
              } else if (message.type === 'control_response') {
                send({ type: 'result', subtype: 'success', is_error: false, result: 'done', stop_reason: 'end_turn' });
              }
            });
            """);

        string? toolName = null;
        var request = new ClaudeCodeRunRequest
        {
            Prompt = "work",
            WorkingDirectory = directory.Path,
            Executable = executable,
            OnPermission = (permission, _) =>
            {
                toolName = permission.ToolName;
                return ValueTask.FromResult(true);
            },
        };

        await using var run = await ClaudeCodeRunner.StartAsync(request);
        var updates = await ReadUpdatesAsync(run);
        var result = await run.Completion.WaitAsync(Timeout);

        Assert.Equal("Bash", toolName);
        Assert.True(result.Succeeded, result.Error);
        Assert.DoesNotContain(updates, update => update is ClaudeCodeErrorUpdate);
    }

    [Fact]
    public async Task CancelEndsTheRun()
    {
        using var directory = new TemporaryDirectory();
        var executable = directory.WriteFakeClaude(
            """
            const readline = require('readline');
            const rl = readline.createInterface({ input: process.stdin });
            const send = value => process.stdout.write(JSON.stringify(value) + '\n');
            send({ type: 'system', subtype: 'init', session_id: 'fake-session' });
            rl.on('line', line => {
              const message = JSON.parse(line);
              if (message.type === 'user') {
                send({ type: 'stream_event', event: { type: 'content_block_delta', delta: { type: 'text_delta', text: 'working' } } });
              } else if (message.type === 'control_request' && message.request && message.request.subtype === 'interrupt') {
                send({ type: 'result', subtype: 'success', is_error: false, result: 'stopped', stop_reason: 'cancelled' });
              }
            });
            """);

        await using var run = await StartAsync(directory, executable);
        var updates = new List<ClaudeCodeUpdate>();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = Task.Run(async () =>
        {
            await foreach (var update in run.Updates.ReadAllAsync())
            {
                updates.Add(update);
                if (update is ClaudeCodeTextUpdate)
                {
                    started.TrySetResult(true);
                }
            }
        });

        await started.Task.WaitAsync(Timeout);
        await run.CancelAsync();
        var result = await run.Completion.WaitAsync(Timeout);
        await reading.WaitAsync(Timeout);

        Assert.False(result.Succeeded);
        Assert.Equal("cancelled", result.StopReason);
    }

    private static Task<ClaudeCodeRun> StartAsync(TemporaryDirectory directory, string executable) =>
        ClaudeCodeRunner.StartAsync(new ClaudeCodeRunRequest
        {
            Prompt = "work",
            WorkingDirectory = directory.Path,
            Executable = executable,
        });

    private static async Task<List<ClaudeCodeUpdate>> ReadUpdatesAsync(ClaudeCodeRun run)
    {
        var updates = new List<ClaudeCodeUpdate>();

        await foreach (var update in run.Updates.ReadAllAsync())
        {
            updates.Add(update);
        }

        return updates;
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("capastrum-runner-");

        public string Path => _directory.FullName;

        public string WriteFakeClaude(string content)
        {
            var script = System.IO.Path.Combine(_directory.FullName, "fake-claude.js");
            File.WriteAllText(script, content);

            if (OperatingSystem.IsWindows())
            {
                var command = System.IO.Path.Combine(_directory.FullName, "fake-claude.cmd");
                File.WriteAllText(
                    command,
                    "@echo off\r\nnode \"%~dp0fake-claude.js\" %*\r\n");
                return command;
            }

            var shell = System.IO.Path.Combine(_directory.FullName, "fake-claude.sh");
            File.WriteAllText(
                shell,
                "#!/bin/sh\nexec node \"$(dirname \"$0\")/fake-claude.js\" \"$@\"\n");
            File.SetUnixFileMode(
                shell,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            return shell;
        }

        public void Dispose()
        {
            try
            {
                _directory.Delete(recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
