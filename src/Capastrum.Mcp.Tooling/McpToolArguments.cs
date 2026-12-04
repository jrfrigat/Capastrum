using System.Globalization;
using System.Text.Json;

namespace Capastrum.Mcp.Tooling;

/// <summary>
/// Reads typed tool arguments from the JSON element a generated handler receives.
/// </summary>
public static class McpToolArguments
{
    /// <summary>Reads a required string argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a string.</returns>
    public static bool TryGetRequiredString(JsonElement arguments, string name, out string value)
    {
        value = string.Empty;
        return TryGetString(arguments, name, out value);
    }

    /// <summary>Reads an optional string argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <returns>The string value, or null when absent.</returns>
    public static string? GetOptionalString(JsonElement arguments, string name) =>
        TryGetString(arguments, name, out var value)
            ? value
            : null;

    /// <summary>Reads a string argument when it is present.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a string.</returns>
    public static bool TryGetString(JsonElement arguments, string name, out string value)
    {
        value = string.Empty;

        if (!TryGetPresent(arguments, name, out var element) ||
            element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = element.GetString() ?? string.Empty;
        return true;
    }

    /// <summary>Reads a required boolean argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a boolean.</returns>
    public static bool TryGetRequiredBoolean(JsonElement arguments, string name, out bool value)
    {
        value = default;
        return TryGetBoolean(arguments, name, out value);
    }

    /// <summary>Reads a boolean argument when it is present.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a boolean.</returns>
    public static bool TryGetBoolean(JsonElement arguments, string name, out bool value)
    {
        value = default;

        if (!TryGetPresent(arguments, name, out var element))
        {
            return false;
        }

        if (element.ValueKind == JsonValueKind.True)
        {
            value = true;
            return true;
        }

        if (element.ValueKind == JsonValueKind.False)
        {
            return true;
        }

        return false;
    }

    /// <summary>Reads a required 32-bit integer argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a 32-bit integer.</returns>
    public static bool TryGetRequiredInt32(JsonElement arguments, string name, out int value)
    {
        value = default;
        return TryGetInt32(arguments, name, out value);
    }

    /// <summary>Reads a 32-bit integer argument when it is present.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a 32-bit integer.</returns>
    public static bool TryGetInt32(JsonElement arguments, string name, out int value)
    {
        value = default;
        return TryGetPresent(arguments, name, out var element) &&
            element.ValueKind == JsonValueKind.Number &&
            element.TryGetInt32(out value);
    }

    /// <summary>Reads a required 64-bit integer argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a 64-bit integer.</returns>
    public static bool TryGetRequiredInt64(JsonElement arguments, string name, out long value)
    {
        value = default;
        return TryGetInt64(arguments, name, out value);
    }

    /// <summary>Reads a 64-bit integer argument when it is present.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a 64-bit integer.</returns>
    public static bool TryGetInt64(JsonElement arguments, string name, out long value)
    {
        value = default;
        return TryGetPresent(arguments, name, out var element) &&
            element.ValueKind == JsonValueKind.Number &&
            element.TryGetInt64(out value);
    }

    /// <summary>Reads a required double argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a number.</returns>
    public static bool TryGetRequiredDouble(JsonElement arguments, string name, out double value)
    {
        value = default;
        return TryGetDouble(arguments, name, out value);
    }

    /// <summary>Reads a double argument when it is present.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a number.</returns>
    public static bool TryGetDouble(JsonElement arguments, string name, out double value)
    {
        value = default;
        return TryGetPresent(arguments, name, out var element) &&
            element.ValueKind == JsonValueKind.Number &&
            element.TryGetDouble(out value);
    }

    /// <summary>Reads a required decimal argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a number.</returns>
    public static bool TryGetRequiredDecimal(JsonElement arguments, string name, out decimal value)
    {
        value = default;
        return TryGetDecimal(arguments, name, out value);
    }

    /// <summary>Reads a decimal argument when it is present.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a number.</returns>
    public static bool TryGetDecimal(JsonElement arguments, string name, out decimal value)
    {
        value = default;
        return TryGetPresent(arguments, name, out var element) &&
            element.ValueKind == JsonValueKind.Number &&
            element.TryGetDecimal(out value);
    }

    /// <summary>Reads an optional 32-bit integer argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <returns>The value, or null when absent.</returns>
    public static int? GetOptionalInt32(JsonElement arguments, string name) =>
        TryGetInt32(arguments, name, out var value) ? value : null;

    /// <summary>Reads an optional 64-bit integer argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <returns>The value, or null when absent.</returns>
    public static long? GetOptionalInt64(JsonElement arguments, string name) =>
        TryGetInt64(arguments, name, out var value) ? value : null;

    /// <summary>Reads an optional double argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <returns>The value, or null when absent.</returns>
    public static double? GetOptionalDouble(JsonElement arguments, string name) =>
        TryGetDouble(arguments, name, out var value) ? value : null;

    /// <summary>Reads an optional decimal argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <returns>The value, or null when absent.</returns>
    public static decimal? GetOptionalDecimal(JsonElement arguments, string name) =>
        TryGetDecimal(arguments, name, out var value) ? value : null;

    /// <summary>Reads an optional boolean argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <returns>The value, or null when absent.</returns>
    public static bool? GetOptionalBoolean(JsonElement arguments, string name) =>
        TryGetBoolean(arguments, name, out var value) ? value : null;

    /// <summary>Reads a required GUID argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a GUID string.</returns>
    public static bool TryGetRequiredGuid(JsonElement arguments, string name, out Guid value)
    {
        value = default;
        return TryGetGuid(arguments, name, out value);
    }

    /// <summary>Reads a GUID argument when it is present.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is a GUID string.</returns>
    public static bool TryGetGuid(JsonElement arguments, string name, out Guid value)
    {
        value = default;
        return TryGetString(arguments, name, out var text) &&
            Guid.TryParse(text, out value);
    }

    /// <summary>Reads a required date and time argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is an ISO 8601 date and time.</returns>
    public static bool TryGetRequiredDateTime(JsonElement arguments, string name, out DateTime value)
    {
        value = default;
        return TryGetDateTime(arguments, name, out value);
    }

    /// <summary>Reads a date and time argument when it is present.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The parsed value.</param>
    /// <returns>True when the argument is present and is an ISO 8601 date and time.</returns>
    public static bool TryGetDateTime(JsonElement arguments, string name, out DateTime value)
    {
        value = default;
        return TryGetString(arguments, name, out var text) &&
            DateTime.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out value);
    }

    /// <summary>Reads an optional GUID argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <returns>The value, or null when absent.</returns>
    public static Guid? GetOptionalGuid(JsonElement arguments, string name) =>
        TryGetGuid(arguments, name, out var value) ? value : null;

    /// <summary>Reads an optional date and time argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <returns>The value, or null when absent.</returns>
    public static DateTime? GetOptionalDateTime(JsonElement arguments, string name) =>
        TryGetDateTime(arguments, name, out var value) ? value : null;

    /// <summary>Reads a required JSON argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <param name="value">The cloned value.</param>
    /// <returns>True when the argument is present and is not null.</returns>
    public static bool TryGetRequiredElement(JsonElement arguments, string name, out JsonElement value)
    {
        value = default;
        return TryGetPresent(arguments, name, out var element)
            ? SetClone(element, out value)
            : false;
    }

    /// <summary>Reads an optional JSON argument.</summary>
    /// <param name="arguments">The tool arguments.</param>
    /// <param name="name">The argument name.</param>
    /// <returns>The cloned value, or null when absent.</returns>
    public static JsonElement? GetOptionalElement(JsonElement arguments, string name) =>
        TryGetPresent(arguments, name, out var element)
            ? element.Clone()
            : null;

    private static bool TryGetPresent(JsonElement arguments, string name, out JsonElement element)
    {
        element = default;

        return arguments.ValueKind == JsonValueKind.Object &&
            arguments.TryGetProperty(name, out element) &&
            element.ValueKind != JsonValueKind.Null;
    }

    private static bool SetClone(JsonElement element, out JsonElement value)
    {
        value = element.Clone();
        return true;
    }
}
