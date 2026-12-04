using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Capastrum.Mcp.AspNetCore;

/// <summary>
/// Registers a Capastrum MCP server in ASP.NET Core dependency injection.
/// </summary>
public static class McpServerServiceCollectionExtensions
{
    /// <summary>
    /// Registers the MCP server, its options, the request context accessor and the default
    /// exception filter.
    /// </summary>
    /// <param name="services">The application services.</param>
    /// <param name="options">The server options.</param>
    /// <returns>A builder for tools and filters.</returns>
    public static IMcpServerBuilder AddCapastrumMcpServer(
        this IServiceCollection services,
        McpServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.AddSingleton(options);
        services.AddHttpContextAccessor();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IMcpToolCallFilter, McpExceptionToolCallFilter>());
        services.TryAddSingleton<McpServer>(static provider => BuildServer(provider));

        return new McpServerBuilder(services);
    }

    private static McpServer BuildServer(IServiceProvider provider)
    {
        var server = new McpServer(provider.GetRequiredService<McpServerOptions>());
        var filters = provider.GetServices<IMcpToolCallFilter>().ToArray();

        foreach (var descriptor in provider.GetServices<McpToolRegistrationDescriptor>())
        {
            server.RegisterTool(descriptor.Tool, Wrap(descriptor.Handler, filters));
        }

        return server;
    }

    private static McpToolHandler Wrap(
        McpToolHandler handler,
        IMcpToolCallFilter[] filters)
    {
        if (filters.Length == 0)
        {
            return handler;
        }

        return async (context, cancellationToken) =>
        {
            McpToolCallContinuation continuation = ct => handler(context, ct);

            for (var index = filters.Length - 1; index >= 0; index--)
            {
                var filter = filters[index];
                var current = continuation;
                continuation = ct => filter.InvokeAsync(context, current, ct);
            }

            return await continuation(cancellationToken).ConfigureAwait(false);
        };
    }
}
