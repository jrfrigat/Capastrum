using Capastrum.Mcp.Client;
using Xunit;

namespace Capastrum.Mcp.Client.Tests;

public sealed class ProcessLaunchTests
{
    [Fact]
    public async Task StartsServerProcessAndDiscovers()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var script = OperatingSystem.IsWindows()
                ? CreateWindowsServer(directory)
                : CreateUnixServer(directory);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

            await using var client = await McpClient.ConnectAsync(
                new StdioMcpClientOptions { Command = script },
                timeout.Token);

            Assert.Equal("fake-process", client.ServerInfo?.Name);
            Assert.Equal("1.0.0", client.ServerInfo?.Version);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateWindowsServer(string directory)
    {
        var path = Path.Combine(directory, "fake-mcp.cmd");
        File.WriteAllText(
            path,
            "@echo off\r\n"
            + "set /p line=\r\n"
            + "echo {\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"supportedVersions\":[\"2026-07-28\"],"
            + "\"capabilities\":{},\"_meta\":{\"io.modelcontextprotocol/serverInfo\":{\"name\":\"fake-process\","
            + "\"version\":\"1.0.0\"}}}}\r\n");

        return path;
    }

    private static string CreateUnixServer(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        var path = Path.Combine(directory, "fake-mcp.sh");
        File.WriteAllText(
            path,
            "#!/bin/sh\n"
            + "read line\n"
            + "printf '%s\\n' '{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{\"supportedVersions\":[\"2026-07-28\"],"
            + "\"capabilities\":{},\"_meta\":{\"io.modelcontextprotocol/serverInfo\":{\"name\":\"fake-process\","
            + "\"version\":\"1.0.0\"}}}}'\n");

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
