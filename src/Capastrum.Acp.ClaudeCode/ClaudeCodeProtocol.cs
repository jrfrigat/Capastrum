using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using Capastrum.Acp.Protocol;

namespace Capastrum.Acp.ClaudeCode;

internal sealed record ClaudeToolUse(
    string ToolUseId,
    string Name,
    JsonElement Input,
    string? ParentToolUseId);

internal sealed record ClaudeToolResult(
    string ToolUseId,
    bool IsError,
    JsonElement Content);

internal sealed record ClaudePermissionRequest(
    string RequestId,
    string ToolName,
    JsonElement Input,
    string? ToolUseId,
    string? Description,
    JsonElement? PermissionSuggestions);

internal sealed record ClaudeResult(
    string? Subtype,
    string? StopReason,
    bool IsError,
    string? Text);

internal static class ClaudeCodeProtocol
{
    public static bool IsType(JsonElement element, string type) =>
        TryGetString(element, "type", out var value)
        && string.Equals(value, type, StringComparison.Ordinal);

    public static bool TryGetString(
        JsonElement element,
        string propertyName,
        [NotNullWhen(true)] out string? value)
    {
        value = null;

        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName, out var property)
            && property.ValueKind == JsonValueKind.String)
        {
            value = property.GetString();
        }

        return value is not null;
    }

    public static bool TryGetTextDelta(JsonElement message, [NotNullWhen(true)] out string? text)
    {
        text = null;

        return IsType(message, "stream_event")
            && message.TryGetProperty("event", out var streamEvent)
            && IsType(streamEvent, "content_block_delta")
            && streamEvent.TryGetProperty("delta", out var delta)
            && IsType(delta, "text_delta")
            && TryGetString(delta, "text", out text);
    }

    public static bool TryGetThinkingDelta(JsonElement message, [NotNullWhen(true)] out string? thinking)
    {
        thinking = null;

        return IsType(message, "stream_event")
            && message.TryGetProperty("event", out var streamEvent)
            && IsType(streamEvent, "content_block_delta")
            && streamEvent.TryGetProperty("delta", out var delta)
            && IsType(delta, "thinking_delta")
            && TryGetString(delta, "thinking", out thinking);
    }

    public static IEnumerable<ClaudeToolUse> EnumerateToolUses(JsonElement message)
    {
        if (!IsType(message, "assistant")
            || !message.TryGetProperty("message", out var body)
            || !body.TryGetProperty("content", out var content)
            || content.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        var parentToolUseId = TryGetString(message, "parent_tool_use_id", out var parent)
            ? parent
            : null;

        foreach (var block in content.EnumerateArray())
        {
            if (!IsType(block, "tool_use")
                || !TryGetString(block, "id", out var toolUseId)
                || !TryGetString(block, "name", out var name))
            {
                continue;
            }

            var input = block.TryGetProperty("input", out var inputElement)
                ? inputElement.Clone()
                : default;

            yield return new ClaudeToolUse(toolUseId, name, input, parentToolUseId);
        }
    }

    public static IEnumerable<ClaudeToolResult> EnumerateToolResults(JsonElement message)
    {
        if (!IsType(message, "user")
            || !message.TryGetProperty("message", out var body)
            || !body.TryGetProperty("content", out var content)
            || content.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var block in content.EnumerateArray())
        {
            if (!IsType(block, "tool_result")
                || !TryGetString(block, "tool_use_id", out var toolUseId))
            {
                continue;
            }

            var isError = block.TryGetProperty("is_error", out var error)
                && error.ValueKind == JsonValueKind.True;

            var resultContent = block.TryGetProperty("content", out var resultElement)
                ? resultElement.Clone()
                : default;

            yield return new ClaudeToolResult(toolUseId, isError, resultContent);
        }
    }

    public static bool TryGetPermissionRequest(
        JsonElement message,
        [NotNullWhen(true)] out ClaudePermissionRequest? request)
    {
        request = null;

        if (!IsType(message, "control_request")
            || !message.TryGetProperty("request", out var inner)
            || !TryGetString(inner, "subtype", out var subtype)
            || !string.Equals(subtype, "can_use_tool", StringComparison.Ordinal)
            || !TryGetString(message, "request_id", out var requestId)
            || !TryGetString(inner, "tool_name", out var toolName))
        {
            return false;
        }

        var input = inner.TryGetProperty("input", out var inputElement)
            ? inputElement.Clone()
            : default;

        var toolUseId = TryGetString(inner, "tool_use_id", out var id) ? id : null;
        var description = TryGetString(inner, "description", out var descriptionValue)
            ? descriptionValue
            : null;

        JsonElement? suggestions = inner.TryGetProperty("permission_suggestions", out var suggestionElement)
            ? suggestionElement.Clone()
            : null;

        request = new ClaudePermissionRequest(
            requestId,
            toolName,
            input,
            toolUseId,
            description,
            suggestions);

        return true;
    }

    public static bool TryGetResult(
        JsonElement message,
        [NotNullWhen(true)] out ClaudeResult? result)
    {
        result = null;

        if (!IsType(message, "result"))
        {
            return false;
        }

        var subtype = TryGetString(message, "subtype", out var subtypeValue)
            ? subtypeValue
            : null;

        var stopReason = TryGetString(message, "stop_reason", out var stopReasonValue)
            ? stopReasonValue
            : null;

        var isError = message.TryGetProperty("is_error", out var error)
            && error.ValueKind == JsonValueKind.True;

        var text = TryGetString(message, "result", out var textValue)
            ? textValue
            : null;

        result = new ClaudeResult(subtype, stopReason, isError, text);
        return true;
    }

    public static bool TryGetInitSessionId(
        JsonElement message,
        [NotNullWhen(true)] out string? sessionId)
    {
        sessionId = null;

        return IsType(message, "system")
            && TryGetString(message, "subtype", out var subtype)
            && string.Equals(subtype, "init", StringComparison.Ordinal)
            && TryGetString(message, "session_id", out sessionId);
    }

    public static string? CreateMcpConfig(IReadOnlyList<AcpMcpServer> servers)
    {
        ArgumentNullException.ThrowIfNull(servers);

        if (servers.Count == 0)
        {
            return null;
        }

        using var stream = new MemoryStream();

        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("mcpServers");
            writer.WriteStartObject();

            foreach (var server in servers)
            {
                var hasCommand = !string.IsNullOrWhiteSpace(server.Command);
                var hasUrl = !string.IsNullOrWhiteSpace(server.Url);

                if (!hasCommand && !hasUrl)
                {
                    continue;
                }

                writer.WritePropertyName(server.Name);
                writer.WriteStartObject();

                if (hasCommand)
                {
                    writer.WriteString("command", server.Command);

                    if (server.Args is { Count: > 0 })
                    {
                        writer.WritePropertyName("args");
                        writer.WriteStartArray();

                        foreach (var argument in server.Args)
                        {
                            writer.WriteStringValue(argument);
                        }

                        writer.WriteEndArray();
                    }

                    WriteEnvironment(writer, server.Environment);
                }
                else
                {
                    var type = string.Equals(server.Type, "sse", StringComparison.OrdinalIgnoreCase)
                        ? "sse"
                        : "http";

                    writer.WriteString("type", type);
                    writer.WriteString("url", server.Url);

                    if (server.Headers is { Count: > 0 })
                    {
                        writer.WritePropertyName("headers");
                        writer.WriteStartObject();

                        foreach (var header in server.Headers)
                        {
                            writer.WriteString(header.Name, header.Value);
                        }

                        writer.WriteEndObject();
                    }
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.Flush();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteEnvironment(
        Utf8JsonWriter writer,
        IReadOnlyDictionary<string, string>? environment)
    {
        if (environment is not { Count: > 0 })
        {
            return;
        }

        writer.WritePropertyName("env");
        writer.WriteStartObject();

        foreach (var variable in environment)
        {
            writer.WriteString(variable.Key, variable.Value);
        }

        writer.WriteEndObject();
    }
}
