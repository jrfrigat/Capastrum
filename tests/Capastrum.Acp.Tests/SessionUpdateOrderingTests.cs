using System.Text.Json;
using Capastrum.Acp.Protocol;
using Capastrum.Acp.Protocol.Serialization;
using Xunit;

namespace Capastrum.Acp.Tests;

/// <summary>
/// ACP messages are matched by property names, not by their order. The Claude Code adapter puts
/// <c>_meta</c> before the discriminator in tool call updates, and such payloads must be read.
/// </summary>
public sealed class SessionUpdateOrderingTests
{
    [Fact]
    public void ToolCallWithMetaBeforeDiscriminatorIsRead()
    {
        // Captured from @zed-industries/claude-code-acp 0.16.2.
        var notification = Read(
            """
            {"_meta":{"claudeCode":{"toolName":"Bash"}},"toolCallId":"call_00_Jzwm2J9EZJQiiT97AMbM8912","sessionUpdate":"tool_call","rawInput":{"command":"echo hello","description":"Print hello"},"status":"pending","title":"`echo hello`","kind":"execute","content":[{"type":"content","content":{"type":"text","text":"Print hello"}}]}
            """);

        var update = Assert.IsType<AcpToolCallNotification>(notification.Update);
        Assert.Equal("call_00_Jzwm2J9EZJQiiT97AMbM8912", update.ToolCallId);
        Assert.Equal("`echo hello`", update.Title);
        Assert.Equal(AcpToolKind.Execute, update.Kind);
        Assert.Equal(AcpToolCallStatus.Pending, update.Status);
        Assert.Equal(
            "Bash",
            update.Meta!["claudeCode"].GetProperty("toolName").GetString());

        var content = Assert.IsType<AcpContentToolCallContent>(Assert.Single(update.Content!));
        Assert.Equal("Print hello", Assert.IsType<AcpTextContent>(content.Content).Text);
    }

    [Fact]
    public void ToolCallUpdateWithMetaBeforeDiscriminatorIsRead()
    {
        var notification = Read(
            """
            {"_meta":{"claudeCode":{"toolResponse":{"stdout":"hello\r","stderr":"","interrupted":false}}},"toolCallId":"call_00_Jzwm2J9EZJQiiT97AMbM8912","sessionUpdate":"tool_call_update","status":"completed","rawOutput":"hello","content":[{"type":"content","content":{"type":"text","text":"hello"}}]}
            """);

        var update = Assert.IsType<AcpToolCallUpdateNotification>(notification.Update);
        Assert.Equal("call_00_Jzwm2J9EZJQiiT97AMbM8912", update.ToolCallId);
        Assert.Equal(AcpToolCallStatus.Completed, update.Status);
        Assert.Equal("hello", update.RawOutput?.GetString());
        var content = Assert.IsType<AcpContentToolCallContent>(Assert.Single(update.Content!));
        Assert.Equal("hello", Assert.IsType<AcpTextContent>(content.Content).Text);
    }

    [Fact]
    public void ToolCallUpdateWithOnlyMetaAndDiscriminatorIsRead()
    {
        var notification = Read(
            """
            {"_meta":{"claudeCode":{"toolResponse":{"stdout":"hello\r"},"toolName":"Bash"}},"toolCallId":"call_1","sessionUpdate":"tool_call_update"}
            """);

        var update = Assert.IsType<AcpToolCallUpdateNotification>(notification.Update);
        Assert.Equal("call_1", update.ToolCallId);
        Assert.Null(update.Status);
        Assert.Null(update.Content);
    }

    [Fact]
    public void MessageChunkWithDiscriminatorFirstIsStillRead()
    {
        var notification = Read(
            """
            {"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"Ready"}}
            """);

        Assert.IsType<AcpAgentMessageChunk>(notification.Update);
        Assert.Equal("Ready", notification.Text);
    }

    private static AcpSessionNotification Read(string update)
    {
        var payload = $$"""{"sessionId":"session-1","update":{{update}}}""";
        return JsonSerializer.Deserialize(payload, AcpJsonContext.Default.AcpSessionNotification)!;
    }
}
