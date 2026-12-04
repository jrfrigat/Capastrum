namespace Capastrum.Mcp.Tooling;

/// <summary>
/// Marks a class whose methods are MCP tools discovered by the source generator.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class McpServerToolTypeAttribute : Attribute
{
}

/// <summary>
/// Marks a method as an MCP tool.
/// </summary>
[AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
public sealed class McpServerToolAttribute : Attribute
{
    /// <summary>The tool name; the method name is used when null.</summary>
    public string? Name { get; set; }

    /// <summary>The human-readable tool title; the method name is used when null.</summary>
    public string? Title { get; set; }

    /// <summary>The tool description; a <see cref="System.ComponentModel.DescriptionAttribute"/> is used when null.</summary>
    public string? Description { get; set; }
}
