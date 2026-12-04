using System.Net;
using System.Text;
using System.Text.Json;
using Capastrum.Mcp;
using Capastrum.Mcp.AspNetCore;
using Capastrum.Mcp.Client;
using Capastrum.Mcp.Protocol;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Capastrum.Mcp.Client.Tests;

public sealed class StreamableHttpClientTests
{
    [Fact]
    public async Task StreamableModeCallsTestHostServer()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services
            .AddCapastrumMcpServer(new McpServerOptions
            {
                Name = "Capastrum.Streamable.Tests",
                Version = "1.0.0",
            })
            .AddTool(
                "echo",
                "Echoes a value",
                (context, _) => ValueTask.FromResult<McpResult>(
                    McpToolResult.Text(context.Arguments.GetProperty("value").GetString()!)));

        var app = builder.Build();
        await using var appLifetime = app;
        app.MapCapastrumMcp("/mcp");
        await app.StartAsync();

        await using var client = await McpClient.ConnectAsync(new HttpMcpClientOptions
        {
            Endpoint = new Uri("http://localhost/mcp"),
            HttpClient = app.GetTestClient(),
            Mode = McpHttpTransportMode.Streamable,
            RequestTimeout = TimeSpan.FromSeconds(5),
        });

        Assert.Equal("Capastrum.Streamable.Tests", client.ServerInfo?.Name);

        var tools = await client.ListToolsAsync();
        Assert.Contains(tools.Tools, static tool => tool.Name == "echo");

        var result = await client.CallToolAsync(
            "echo",
            JsonSerializer.SerializeToElement(new { value = "hello" }));
        Assert.Equal("hello", Assert.IsType<McpTextContent>(result.Content[0]).Text);
    }

    [Fact]
    public async Task StandaloneGetStartsAfterDiscovery()
    {
        var getCalls = 0;
        string? authorization = null;
        string? protocolVersion = null;

        using var httpClient = new HttpClient(new StubHandler(async request =>
        {
            if (request.Method == HttpMethod.Get)
            {
                getCalls++;
                authorization = request.Headers.Authorization?.ToString();
                protocolVersion = request.Headers.TryGetValues("MCP-Protocol-Version", out var versions)
                    ? versions.Single()
                    : null;

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "data: {\"jsonrpc\":\"2.0\",\"method\":\"notifications/tools/list_changed\"}\n\n",
                        Encoding.UTF8,
                        "text/event-stream"),
                };
            }

            var body = await request.Content!.ReadAsStringAsync();
            using var document = JsonDocument.Parse(body);
            var id = document.RootElement.GetProperty("id").GetRawText();
            var json = """
                {"jsonrpc":"2.0","id":__ID__,"result":{"supportedVersions":["2026-07-28"],"capabilities":{"tools":{}},"_meta":{"io.modelcontextprotocol/serverInfo":{"name":"stub","version":"1.0.0"}}}}
                """.Replace("__ID__", id, StringComparison.Ordinal);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        }));

        await using var client = await McpClient.ConnectAsync(new HttpMcpClientOptions
        {
            Endpoint = new Uri("https://example.test/mcp"),
            HttpClient = httpClient,
            Mode = McpHttpTransportMode.Streamable,
            BearerToken = "token",
            EnableStandaloneGet = true,
            RequestTimeout = TimeSpan.FromSeconds(5),
        });

        Assert.Equal("stub", client.ServerInfo?.Name);
        Assert.Equal(1, getCalls);
        Assert.Equal("Bearer token", authorization);
        Assert.Equal("2026-07-28", protocolVersion);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => handler(request);
    }
}
