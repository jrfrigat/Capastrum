using System.Text.Json;
using Capastrum.Acp.ClaudeCode;
using Xunit;

namespace Capastrum.Acp.ClaudeCode.Tests;

public sealed class ClaudeCodeProtocolTests
{
    [Fact]
    public void TextDeltaIsRecognized()
    {
        var message = Parse(
            "{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_delta\","
            + "\"delta\":{\"type\":\"text_delta\",\"text\":\"hello\"}}}");

        Assert.True(ClaudeCodeProtocol.TryGetTextDelta(message, out var text));
        Assert.Equal("hello", text);
    }

    [Fact]
    public void ThinkingDeltaIsRecognized()
    {
        var message = Parse(
            "{\"type\":\"stream_event\",\"event\":{\"type\":\"content_block_delta\","
            + "\"delta\":{\"type\":\"thinking_delta\",\"thinking\":\"thinking\"}}}");

        Assert.True(ClaudeCodeProtocol.TryGetThinkingDelta(message, out var thinking));
        Assert.Equal("thinking", thinking);
    }

    [Fact]
    public void ToolUsesAreRecognized()
    {
        var message = Parse(
            "{\"type\":\"assistant\",\"parent_tool_use_id\":null,"
            + "\"message\":{\"content\":[{\"type\":\"tool_use\",\"id\":\"tool-1\","
            + "\"name\":\"Bash\",\"input\":{\"command\":\"ls\"}}]}}");

        var toolUse = Assert.Single(ClaudeCodeProtocol.EnumerateToolUses(message));
        Assert.Equal("tool-1", toolUse.ToolUseId);
        Assert.Equal("Bash", toolUse.Name);
        Assert.Equal("ls", toolUse.Input.GetProperty("command").GetString());
        Assert.Null(toolUse.ParentToolUseId);
    }

    [Fact]
    public void ToolResultsAreRecognized()
    {
        var message = Parse(
            "{\"type\":\"user\",\"message\":{\"content\":[{\"type\":\"tool_result\","
            + "\"tool_use_id\":\"tool-1\",\"is_error\":true,\"content\":\"failed\"}]}}");

        var result = Assert.Single(ClaudeCodeProtocol.EnumerateToolResults(message));
        Assert.Equal("tool-1", result.ToolUseId);
        Assert.True(result.IsError);
        Assert.Equal("failed", result.Content.GetString());
    }

    [Fact]
    public void PermissionRequestIsRecognized()
    {
        var message = Parse(
            "{\"type\":\"control_request\",\"request_id\":\"request-1\","
            + "\"request\":{\"subtype\":\"can_use_tool\",\"tool_name\":\"Bash\","
            + "\"input\":{\"command\":\"rm -rf /\"},\"tool_use_id\":\"tool-1\","
            + "\"description\":\"Run a command\"}}");

        Assert.True(ClaudeCodeProtocol.TryGetPermissionRequest(message, out var request));
        Assert.Equal("request-1", request.RequestId);
        Assert.Equal("Bash", request.ToolName);
        Assert.Equal("tool-1", request.ToolUseId);
        Assert.Equal("Run a command", request.Description);
        Assert.Equal("rm -rf /", request.Input.GetProperty("command").GetString());
    }

    [Fact]
    public void ResultIsRecognized()
    {
        var message = Parse(
            "{\"type\":\"result\",\"subtype\":\"success\",\"is_error\":false,"
            + "\"result\":\"OK\",\"stop_reason\":\"end_turn\"}");

        Assert.True(ClaudeCodeProtocol.TryGetResult(message, out var result));
        Assert.Equal("success", result.Subtype);
        Assert.Equal("end_turn", result.StopReason);
        Assert.False(result.IsError);
        Assert.Equal("OK", result.Text);
    }

    [Fact]
    public void InitSessionIdIsRecognized()
    {
        var message = Parse(
            "{\"type\":\"system\",\"subtype\":\"init\",\"session_id\":\"session-1\"}");

        Assert.True(ClaudeCodeProtocol.TryGetInitSessionId(message, out var sessionId));
        Assert.Equal("session-1", sessionId);
    }

    [Fact]
    public void UnknownMessagesAreIgnored()
    {
        var message = Parse("{\"type\":\"system\",\"subtype\":\"status\"}");

        Assert.False(ClaudeCodeProtocol.TryGetTextDelta(message, out _));
        Assert.False(ClaudeCodeProtocol.TryGetThinkingDelta(message, out _));
        Assert.False(ClaudeCodeProtocol.TryGetPermissionRequest(message, out _));
        Assert.False(ClaudeCodeProtocol.TryGetResult(message, out _));
        Assert.Empty(ClaudeCodeProtocol.EnumerateToolUses(message));
        Assert.Empty(ClaudeCodeProtocol.EnumerateToolResults(message));
    }

    [Fact]
    public void EmptyMcpServersProduceNoConfig()
    {
        Assert.Null(ClaudeCodeProtocol.CreateMcpConfig([]));
    }

    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
