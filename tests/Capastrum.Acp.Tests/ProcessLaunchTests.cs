using Capastrum.Acp;
using Xunit;

namespace Capastrum.Acp.Tests;

public sealed class ProcessLaunchTests
{
    [Fact]
    public async Task StartsAgentProcessAndInitializes()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var script = OperatingSystem.IsWindows()
                ? CreateWindowsAgent(directory)
                : CreateUnixAgent(directory);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

            await using var client = await AcpAgentClient.StartAsync(
                new AcpClientOptions
                {
                    Executable = script,
                    WorkspaceRoot = directory,
                },
                timeout.Token);

            Assert.Equal("fake-process", client.AgentInfo?.Name);
            Assert.Equal("1.0.0", client.AgentInfo?.Version);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateWindowsAgent(string directory)
    {
        var path = Path.Combine(directory, "fake-acp.cmd");
        File.WriteAllText(
            path,
            "@echo off\r\n"
            + "set /p line=\r\n"
            + "echo {\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"protocolVersion\":1,"
            + "\"agentCapabilities\":{},\"agentInfo\":{\"name\":\"fake-process\","
            + "\"version\":\"1.0.0\"},\"authMethods\":[]}}\r\n");

        return path;
    }

    private static string CreateUnixAgent(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        var path = Path.Combine(directory, "fake-acp.sh");
        File.WriteAllText(
            path,
            "#!/bin/sh\n"
            + "read line\n"
            + "printf '%s\\n' '{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"protocolVersion\":1,"
            + "\"agentCapabilities\":{},\"agentInfo\":{\"name\":\"fake-process\","
            + "\"version\":\"1.0.0\"},\"authMethods\":[]}}'\n");

        File.SetUnixFileMode(
            path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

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
}
