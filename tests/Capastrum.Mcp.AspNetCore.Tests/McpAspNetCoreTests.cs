using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Capastrum.Mcp;
using Capastrum.Mcp.AspNetCore;
using Capastrum.Mcp.Client;
using Capastrum.Mcp.Protocol;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Capastrum.Mcp.AspNetCore.Tests;

public sealed class McpAspNetCoreTests
{
    [Fact]
    public async Task DiscoversAndCallsToolWithRouteAndUser()
    {
        await using var app = await CreateAppAsync(
            services =>
            {
                services.AddCapastrumMcpServer(CreateOptions())
                    .AddTool(
                        "whoami",
                        "Returns the route tenant and the authenticated user",
                        (_, _) =>
                        {
                            var request = McpRequestContextAccessor.CurrentContext;
                            var tenant = request?.RouteValues.GetValueOrDefault("tenant")?.ToString()
                                ?? "none";
                            var user = request?.User.Identity?.Name ?? "anonymous";

                            return ValueTask.FromResult<McpResult>(
                                McpToolResult.Text($"{tenant}:{user}"));
                        });
            },
            endpoints => endpoints.MapCapastrumMcp("/mcp/{tenant}"));

        var httpClient = app.GetTestClient();

        await using var client = await McpClient.ConnectAsync(new HttpMcpClientOptions
        {
            Endpoint = new Uri("http://localhost/mcp/acme"),
            HttpClient = httpClient,
        });

        var tools = await client.ListToolsAsync();
        Assert.Contains(tools.Tools, tool => tool.Name == "whoami");

        var result = await client.CallToolAsync(
            "whoami",
            JsonSerializer.SerializeToElement(new { }));

        Assert.NotEqual(true, result.IsError);
        var content = Assert.IsType<McpTextContent>(Assert.Single(result.Content));
        Assert.Equal("acme:tester", content.Text);
    }

    [Fact]
    public async Task ExceptionFilterReturnsMcpError()
    {
        await using var app = await CreateAppAsync(
            services =>
            {
                services.AddCapastrumMcpServer(CreateOptions())
                    .AddTool(
                        "boom",
                        "Throws",
                        (_, _) => throw new InvalidOperationException("boom"));
            },
            endpoints => endpoints.MapCapastrumMcp("/mcp"));

        await using var client = await ConnectAsync(app, "/mcp");

        var result = await client.CallToolAsync("boom");

        Assert.True(result.IsError);
        var content = Assert.IsType<McpTextContent>(Assert.Single(result.Content));
        Assert.Equal("boom", content.Text);
    }

    [Fact]
    public async Task NotificationsReturnAcceptedAndOtherMethodsAreRejected()
    {
        await using var app = await CreateAppAsync(
            services => services.AddCapastrumMcpServer(CreateOptions()),
            endpoints => endpoints.MapCapastrumMcp("/mcp"));

        var httpClient = app.GetTestClient();

        using var notification = new StringContent(
            "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",
            Encoding.UTF8,
            "application/json");

        var accepted = await httpClient.PostAsync("mcp", notification);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

        var rejected = await httpClient.GetAsync("mcp");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, rejected.StatusCode);
    }

    private static McpServerOptions CreateOptions() => new()
    {
        Name = "Capastrum.AspNetCore.Tests",
        Version = "1.0.0",
    };

    private static async Task<McpClient> ConnectAsync(
        WebApplication app,
        string path)
    {
        return await McpClient.ConnectAsync(new HttpMcpClientOptions
        {
            Endpoint = new Uri("http://localhost" + path),
            HttpClient = app.GetTestClient(),
        });
    }

    private static async Task<WebApplication> CreateAppAsync(
        Action<IServiceCollection> configureServices,
        Action<IEndpointRouteBuilder> map)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        configureServices(builder.Services);

        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            context.User = new ClaimsPrincipal(
                new ClaimsIdentity(
                    [new Claim(ClaimTypes.Name, "tester")],
                    authenticationType: "test"));

            await next(context);
        });

        map(app);
        await app.StartAsync();
        return app;
    }
}
