using System.Diagnostics;
using Capastrum.JsonRpc.Transports;
using Xunit;

namespace Capastrum.JsonRpc.Tests;

public sealed class StdioProcessLauncherTests
{
    private static readonly string[] FlagArguments = ["--flag", "value"];
    private static readonly string[] ShellArguments = ["-c", "echo hi"];
    private static readonly string[] NpxVersionArguments = ["--version"];

    [Fact]
    public void ResolveExecutableFindsCmdThroughPathExtensions()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = CreateTemporaryDirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory, "capastrum-tool.cmd"), "@echo off");

            var resolved = StdioProcessLauncher.ResolveExecutable(
                "capastrum-tool",
                directory,
                ".EXE;.CMD");

            Assert.Equal(
                Path.GetFullPath(Path.Combine(directory, "capastrum-tool.cmd")),
                resolved,
                ignoreCase: true);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ResolveExecutableRespectsPathExtensionOrder()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = CreateTemporaryDirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory, "capastrum-tool.exe"), string.Empty);
            File.WriteAllText(Path.Combine(directory, "capastrum-tool.cmd"), "@echo off");

            Assert.Equal(
                Path.GetFullPath(Path.Combine(directory, "capastrum-tool.exe")),
                StdioProcessLauncher.ResolveExecutable("capastrum-tool", directory, ".EXE;.CMD"),
                ignoreCase: true);

            Assert.Equal(
                Path.GetFullPath(Path.Combine(directory, "capastrum-tool.cmd")),
                StdioProcessLauncher.ResolveExecutable("capastrum-tool", directory, ".CMD;.EXE"),
                ignoreCase: true);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ResolveExecutableReturnsInputWhenNothingMatches()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = CreateTemporaryDirectory();
        try
        {
            var resolved = StdioProcessLauncher.ResolveExecutable(
                "capastrum-tool-that-does-not-exist",
                directory,
                ".EXE");

            Assert.Equal("capastrum-tool-that-does-not-exist", resolved);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CreateStartInfoUsesCommandInterpreterForBatchFile()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = CreateTemporaryDirectory();
        try
        {
            var script = Path.Combine(directory, "capastrum-tool.cmd");
            File.WriteAllText(script, "@echo off");

            var startInfo = StdioProcessLauncher.CreateStartInfo(
                script,
                ["one", "two words"],
                redirectStandardInput: true,
                redirectStandardOutput: true,
                redirectStandardError: true);

            var interpreter = Environment.GetEnvironmentVariable("COMSPEC");
            if (string.IsNullOrWhiteSpace(interpreter))
            {
                interpreter = "cmd.exe";
            }

            Assert.Equal(interpreter, startInfo.FileName);
            Assert.Contains(script, startInfo.Arguments, StringComparison.OrdinalIgnoreCase);
            Assert.True(startInfo.RedirectStandardInput);
            Assert.True(startInfo.RedirectStandardOutput);
            Assert.True(startInfo.RedirectStandardError);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CreateStartInfoKeepsDirectExecutable()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var executable = Path.Combine(directory, "capastrum-tool.exe");
            File.WriteAllText(executable, string.Empty);

            var startInfo = StdioProcessLauncher.CreateStartInfo(
                executable,
                ["--flag", "value"]);

            Assert.Equal(executable, startInfo.FileName);
            Assert.Equal(FlagArguments, startInfo.ArgumentList);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CreateStartInfoDoesNotWrapOnUnix()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var startInfo = StdioProcessLauncher.CreateStartInfo(
            "/bin/sh",
            ["-c", "echo hi"],
            redirectStandardOutput: true);

        Assert.Equal("/bin/sh", startInfo.FileName);
        Assert.Equal(ShellArguments, startInfo.ArgumentList);
    }

    [Fact]
    public async Task LaunchingNpxThroughPathKeepsStandardOutput()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (StdioProcessLauncher.ResolveExecutable("npx") == "npx")
        {
            return;
        }

        var startInfo = StdioProcessLauncher.CreateStartInfo(
            "npx",
            NpxVersionArguments,
            redirectStandardInput: true,
            redirectStandardOutput: true,
            redirectStandardError: true);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("npx did not start.");

        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();

        Assert.Equal(0, process.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(output));
    }

    [Fact]
    public async Task LaunchingBatchWrapperKeepsStandardOutput()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var directory = CreateTemporaryDirectory();
        try
        {
            var script = Path.Combine(directory, "capastrum-echo.cmd");
            await File.WriteAllTextAsync(
                script,
                "@echo off\r\necho \"[%~1]\" \"[%~2]\"\r\n");

            var startInfo = StdioProcessLauncher.CreateStartInfo(
                script,
                ["hello world", "a&b"],
                workingDirectory: directory,
                redirectStandardInput: true,
                redirectStandardOutput: true,
                redirectStandardError: true);

            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException("The batch wrapper did not start.");

            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();

            Assert.Equal(0, process.ExitCode);
            Assert.Contains("\"[hello world]\" \"[a&b]\"", output, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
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
