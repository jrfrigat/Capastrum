using System.Text.Json;
using Capastrum.Acp.ClaudeCode;
using Capastrum.Acp.Protocol;
using Xunit;

namespace Capastrum.Acp.ClaudeCode.Tests;

public sealed class ClaudeCodeToolMapperTests
{
    [Theory]
    [InlineData("Bash", AcpToolKind.Execute)]
    [InlineData("Read", AcpToolKind.Read)]
    [InlineData("Edit", AcpToolKind.Edit)]
    [InlineData("Glob", AcpToolKind.Search)]
    [InlineData("WebFetch", AcpToolKind.Fetch)]
    [InlineData("Task", AcpToolKind.Think)]
    [InlineData("SomethingElse", AcpToolKind.Other)]
    public void KindIsMapped(string toolName, AcpToolKind expected)
    {
        Assert.Equal(expected, ClaudeCodeToolMapper.GetKind(toolName));
    }

    [Fact]
    public void TitleUsesTheCommand()
    {
        var input = Parse("{\"command\":\"ls -la\"}");

        Assert.Equal("Bash: ls -la", ClaudeCodeToolMapper.GetTitle("Bash", input));
    }

    [Fact]
    public void TitleFallsBackToTheToolName()
    {
        Assert.Equal("SomethingElse", ClaudeCodeToolMapper.GetTitle("SomethingElse", default));
    }

    [Fact]
    public void FileToolsReportLocations()
    {
        var input = Parse("{\"file_path\":\"/tmp/a.txt\"}");

        var location = Assert.Single(ClaudeCodeToolMapper.GetLocations("Edit", input)!);
        Assert.Equal("/tmp/a.txt", location.Path);
    }

    [Fact]
    public void CommandToolsHaveNoLocations()
    {
        Assert.Null(ClaudeCodeToolMapper.GetLocations("Bash", Parse("{\"command\":\"ls\"}")));
    }

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
