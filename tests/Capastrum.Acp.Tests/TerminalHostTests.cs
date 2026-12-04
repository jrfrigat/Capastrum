using Capastrum.Acp;
using Capastrum.Acp.Protocol;
using Xunit;

namespace Capastrum.Acp.Tests;

public sealed class TerminalHostTests
{
    [Fact]
    public async Task RunsACommandLineWithoutSeparateArguments()
    {
        await using var host = new AcpTerminalHost();
        var terminal = await host.CreateAsync(new AcpCreateTerminalRequest
        {
            SessionId = "session-1",
            Command = "echo hello",
        });

        var exit = await host.WaitForExitAsync(new AcpWaitForTerminalExitRequest
        {
            SessionId = "session-1",
            TerminalId = terminal.TerminalId,
        });
        var output = await host.GetOutputAsync(new AcpTerminalOutputRequest
        {
            SessionId = "session-1",
            TerminalId = terminal.TerminalId,
        });

        Assert.Equal(0, exit.ExitStatus?.ExitCode);
        Assert.Contains("hello", output.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunsSeparateArgumentsWithoutAShell()
    {
        var (command, arguments) = OperatingSystem.IsWindows()
            ? ("cmd", new[] { "/d", "/s", "/c", "echo hello" })
            : ("/bin/sh", new[] { "-c", "echo hello" });

        await using var host = new AcpTerminalHost();
        var terminal = await host.CreateAsync(new AcpCreateTerminalRequest
        {
            SessionId = "session-1",
            Command = command,
            Args = arguments,
        });

        var exit = await host.WaitForExitAsync(new AcpWaitForTerminalExitRequest
        {
            SessionId = "session-1",
            TerminalId = terminal.TerminalId,
        });
        var output = await host.GetOutputAsync(new AcpTerminalOutputRequest
        {
            SessionId = "session-1",
            TerminalId = terminal.TerminalId,
        });

        Assert.Equal(0, exit.ExitStatus?.ExitCode);
        Assert.Contains("hello", output.Output, StringComparison.Ordinal);
    }
}
