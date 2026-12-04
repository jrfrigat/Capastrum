using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Capastrum.Mcp.Protocol;
using Microsoft.Extensions.DependencyInjection;

namespace Capastrum.Mcp.AspNetCore;

/// <summary>
/// Configures the MCP server registered in ASP.NET Core dependency injection.
/// </summary>
public interface IMcpServerBuilder
{
    /// <summary>The application services.</summary>
    IServiceCollection Services { get; }
}

/// <summary>
/// Registers tools and filters on the ASP.NET Core MCP server.
/// </summary>
public static class McpServerBuilderExtensions
{
    /// <summary>Registers a tool with a generated empty object input schema.</summary>
    /// <param name="builder">The server builder.</param>
    /// <param name="name">The tool name.</param>
    /// <param name="description">The tool description.</param>
    /// <param name="handler">The tool handler.</param>
    /// <param name="inputSchema">The input schema; an empty object schema is used when null.</param>
    /// <param name="outputSchema">The optional output schema.</param>
    /// <param name="annotations">Optional tool annotations.</param>
    /// <returns>The same builder.</returns>
    public static IMcpServerBuilder AddTool(
        this IMcpServerBuilder builder,
        string name,
        string? description,
        McpToolHandler handler,
        JsonElement? inputSchema = null,
        JsonElement? outputSchema = null,
        McpToolAnnotations? annotations = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(handler);

        AddTool(
            builder,
            new McpTool
            {
                Name = name,
                Description = description,
                InputSchema = inputSchema ?? McpServerBuilder.DefaultInputSchema,
                OutputSchema = outputSchema,
                Annotations = annotations,
            },
            handler);

        return builder;
    }

    /// <summary>Registers a tool.</summary>
    /// <param name="builder">The server builder.</param>
    /// <param name="tool">The tool metadata.</param>
    /// <param name="handler">The tool handler.</param>
    /// <returns>The same builder.</returns>
    public static IMcpServerBuilder AddTool(
        this IMcpServerBuilder builder,
        McpTool tool,
        McpToolHandler handler)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentException.ThrowIfNullOrWhiteSpace(tool.Name);

        if (builder is not McpServerBuilder typedBuilder)
        {
            throw new InvalidOperationException(
                "The MCP server builder was not created by AddCapastrumMcpServer.");
        }

        typedBuilder.Services.AddSingleton(new McpToolRegistrationDescriptor(tool, handler));
        return builder;
    }

    /// <summary>Adds a tool call filter.</summary>
    /// <typeparam name="TFilter">The filter type.</typeparam>
    /// <param name="builder">The server builder.</param>
    /// <returns>The same builder.</returns>
    public static IMcpServerBuilder AddToolCallFilter<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TFilter>(
        this IMcpServerBuilder builder)
        where TFilter : class, IMcpToolCallFilter
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (builder is not McpServerBuilder typedBuilder)
        {
            throw new InvalidOperationException(
                "The MCP server builder was not created by AddCapastrumMcpServer.");
        }

        typedBuilder.Services.AddSingleton<IMcpToolCallFilter, TFilter>();
        return builder;
    }
}

internal sealed record McpToolRegistrationDescriptor(McpTool Tool, McpToolHandler Handler);

internal sealed class McpServerBuilder : IMcpServerBuilder
{
    internal static readonly JsonElement DefaultInputSchema =
        JsonElement.Parse("{\"type\":\"object\"}");

    public McpServerBuilder(IServiceCollection services)
    {
        Services = services;
    }

    public IServiceCollection Services { get; }
}
