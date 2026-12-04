using System.Text.Json;
using Capastrum.Acp.Protocol;

namespace Capastrum.Acp.ClaudeCode;

internal static class ClaudeCodeToolMapper
{
    private const int MaxTitleLength = 120;

    public static AcpToolKind GetKind(string toolName)
    {
        ArgumentNullException.ThrowIfNull(toolName);

        return toolName switch
        {
            "Bash" or "PowerShell" => AcpToolKind.Execute,
            "Read" => AcpToolKind.Read,
            "Edit" or "Write" or "NotebookEdit" or "MultiEdit" => AcpToolKind.Edit,
            "Glob" or "Grep" => AcpToolKind.Search,
            "WebFetch" or "WebSearch" => AcpToolKind.Fetch,
            "Task" or "Agent" => AcpToolKind.Think,
            _ => AcpToolKind.Other,
        };
    }

    public static string GetTitle(string toolName, JsonElement input)
    {
        ArgumentNullException.ThrowIfNull(toolName);

        var detail = toolName switch
        {
            "Bash" or "PowerShell" => GetString(input, "command"),
            "Read" or "Edit" or "Write" or "NotebookEdit" or "MultiEdit" => GetString(input, "file_path")
                ?? GetString(input, "path"),
            "Glob" or "Grep" => GetString(input, "pattern"),
            "WebFetch" => GetString(input, "url"),
            "WebSearch" => GetString(input, "query"),
            "Task" or "Agent" => GetString(input, "description"),
            _ => null,
        };

        if (string.IsNullOrWhiteSpace(detail))
        {
            return toolName;
        }

        var title = $"{toolName}: {detail}";
        return title.Length <= MaxTitleLength
            ? title
            : title[..MaxTitleLength] + "...";
    }

    public static IReadOnlyList<AcpToolCallLocation>? GetLocations(
        string toolName,
        JsonElement input)
    {
        ArgumentNullException.ThrowIfNull(toolName);

        if (toolName is not ("Read" or "Edit" or "Write" or "NotebookEdit" or "MultiEdit"))
        {
            return null;
        }

        var path = GetString(input, "file_path") ?? GetString(input, "path");

        return string.IsNullOrWhiteSpace(path)
            ? null
            : [new AcpToolCallLocation { Path = path }];
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName, out var property)
            && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
    }
}
