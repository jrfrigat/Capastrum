using Capastrum.Acp.ClaudeCode;
using Xunit;

namespace Capastrum.Acp.ClaudeCode.Tests;

public sealed class ClaudeCodeLaunchTests
{
    private static readonly string[] NpxArguments =
        ["-y", "@zed-industries/claude-code-acp"];

    private static readonly string[] CustomNpxArguments =
        ["-y", "@scope/custom"];

    private static readonly string[] NativeArguments = ["--flag", "value"];

    [Fact]
    public void NpxUsesTheDefaultPackage()
    {
        var options = ClaudeCodeLaunch.Npx("/work");

        Assert.Equal("npx", options.Executable);
        Assert.Equal(NpxArguments, options.Arguments);
        Assert.Equal("/work", options.WorkspaceRoot);
        Assert.Null(options.Environment);
    }

    [Fact]
    public void NpxAcceptsACustomPackageAndEnvironment()
    {
        var environment = new Dictionary<string, string> { ["TOKEN"] = "value" };

        var options = ClaudeCodeLaunch.Npx("/work", "@scope/custom", environment);

        Assert.Equal(CustomNpxArguments, options.Arguments);
        Assert.Same(environment, options.Environment);
    }

    [Fact]
    public void NativeUsesTheGivenExecutable()
    {
        var options = ClaudeCodeLaunch.Native("/path/agent", "/work", NativeArguments);

        Assert.Equal("/path/agent", options.Executable);
        Assert.Equal(NativeArguments, options.Arguments);
        Assert.Equal("/work", options.WorkspaceRoot);
    }

    [Fact]
    public void NativeDefaultsToNoArguments()
    {
        var options = ClaudeCodeLaunch.Native("/path/agent", "/work");

        Assert.Empty(options.Arguments);
    }
}
