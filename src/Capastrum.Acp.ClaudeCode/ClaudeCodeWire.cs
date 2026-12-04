using System.Text.Json;
using System.Text.Json.Serialization;

namespace Capastrum.Acp.ClaudeCode;

internal sealed record ClaudeCodeWireUserMessage
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "user";

    [JsonPropertyName("session_id")]
    public string SessionId { get; init; } = string.Empty;

    [JsonPropertyName("message")]
    public required ClaudeCodeWireMessageBody Message { get; init; }

    [JsonPropertyName("parent_tool_use_id")]
    public string? ParentToolUseId { get; init; }
}

internal sealed record ClaudeCodeWireMessageBody
{
    [JsonPropertyName("role")]
    public string Role { get; init; } = "user";

    [JsonPropertyName("content")]
    public required IReadOnlyList<ClaudeCodeWireContentBlock> Content { get; init; }
}

internal sealed record ClaudeCodeWireContentBlock
{
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; init; }

    [JsonPropertyName("source")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ClaudeCodeWireImageSource? Source { get; init; }
}

internal sealed record ClaudeCodeWireImageSource
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "base64";

    [JsonPropertyName("media_type")]
    public required string MediaType { get; init; }

    [JsonPropertyName("data")]
    public required string Data { get; init; }
}

internal sealed record ClaudeCodeWireControlRequest
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "control_request";

    [JsonPropertyName("request_id")]
    public required string RequestId { get; init; }

    [JsonPropertyName("request")]
    public required JsonElement Request { get; init; }
}

internal sealed record ClaudeCodeWireControlResponse
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "control_response";

    [JsonPropertyName("response")]
    public required ClaudeCodeWireControlResponseBody Response { get; init; }
}

internal sealed record ClaudeCodeWireControlResponseBody
{
    [JsonPropertyName("subtype")]
    public string Subtype { get; init; } = "success";

    [JsonPropertyName("request_id")]
    public required string RequestId { get; init; }

    [JsonPropertyName("response")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Response { get; init; }

    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; init; }
}

internal sealed record ClaudeCodeSetModePayload
{
    [JsonPropertyName("mode")]
    public required string Mode { get; init; }
}

internal sealed record ClaudeCodeSetModelPayload
{
    [JsonPropertyName("model")]
    public required string Model { get; init; }
}

internal sealed record ClaudeCodePermissionResponse
{
    [JsonPropertyName("behavior")]
    public required string Behavior { get; init; }

    [JsonPropertyName("message")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; init; }

    [JsonPropertyName("updatedInput")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? UpdatedInput { get; init; }

    [JsonPropertyName("updatedPermissions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? UpdatedPermissions { get; init; }
}

[JsonSerializable(typeof(ClaudeCodeWireUserMessage))]
[JsonSerializable(typeof(ClaudeCodeWireImageSource))]
[JsonSerializable(typeof(ClaudeCodeWireControlRequest))]
[JsonSerializable(typeof(ClaudeCodeWireControlResponse))]
[JsonSerializable(typeof(ClaudeCodeSetModePayload))]
[JsonSerializable(typeof(ClaudeCodeSetModelPayload))]
[JsonSerializable(typeof(ClaudeCodePermissionResponse))]
internal partial class ClaudeCodeJsonContext : JsonSerializerContext
{
}
