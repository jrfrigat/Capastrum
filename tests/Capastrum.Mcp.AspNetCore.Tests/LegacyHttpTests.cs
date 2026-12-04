using System.Net;
using System.Text;
using System.Text.Json;
using Capastrum.Mcp;
using Capastrum.Mcp.AspNetCore;
using Capastrum.Mcp.Protocol;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Capastrum.Mcp.AspNetCore.Tests;

public sealed class LegacyHttpTests
{
    [Fact]
    public async Task LegacySessionAndCurrentRequestShareOneEndpoint()
    {
        await using var app = await CreateAppAsync();
        var httpClient = app.GetTestClient();

        using var initializeResponse = await httpClient.PostAsync(
            "mcp",
            JsonContent(
                """
                {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"legacy","version":"1.0.0"}}}
                """));

        Assert.Equal(HttpStatusCode.OK, initializeResponse.StatusCode);
        var sessionId = Assert.Single(
            initializeResponse.Headers.GetValues(McpProtocol.Headers.SessionId));

        using var initializeDocument = JsonDocument.Parse(
            await initializeResponse.Content.ReadAsStringAsync());
        Assert.Equal(
            McpProtocol.LegacyVersion,
            initializeDocument.RootElement
                .GetProperty("result")
                .GetProperty("protocolVersion")
                .GetString());

        using var initializedResponse = await SendWithSessionAsync(
            httpClient,
            sessionId,
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        Assert.Equal(HttpStatusCode.Accepted, initializedResponse.StatusCode);

        var listTask = SendWithSessionAsync(
            httpClient,
            sessionId,
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        var callTask = SendWithSessionAsync(
            httpClient,
            sessionId,
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"echo","arguments":{"value":"legacy"}}}""");
        var discoverTask = SendCurrentAsync(
            httpClient,
            """{"jsonrpc":"2.0","id":4,"method":"server/discover","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientCapabilities":{}}}}""",
            McpProtocol.Methods.Discover);

        await Task.WhenAll(listTask, callTask, discoverTask);

        using var listDocument = JsonDocument.Parse(await (await listTask).Content.ReadAsStringAsync());
        Assert.Contains(
            listDocument.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray(),
            static tool => tool.GetProperty("name").GetString() == "echo");

        using var callDocument = JsonDocument.Parse(await (await callTask).Content.ReadAsStringAsync());
        Assert.Equal(
            "legacy",
            callDocument.RootElement
                .GetProperty("result")
                .GetProperty("content")[0]
                .GetProperty("text")
                .GetString());

        using var discoverDocument = JsonDocument.Parse(await (await discoverTask).Content.ReadAsStringAsync());
        var supportedVersions = discoverDocument.RootElement
            .GetProperty("result")
            .GetProperty("supportedVersions")
            .EnumerateArray()
            .Select(static version => version.GetString())
            .ToArray();
        Assert.Contains(McpProtocol.Version, supportedVersions);
        Assert.Contains(McpProtocol.LegacyVersion, supportedVersions);
    }

    [Fact]
    public async Task UnknownSessionReturnsNotFound()
    {
        await using var app = await CreateAppAsync();
        var httpClient = app.GetTestClient();

        using var response = await SendWithSessionAsync(
            httpClient,
            "unknown",
            """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteClosesLegacySession()
    {
        await using var app = await CreateAppAsync();
        var httpClient = app.GetTestClient();

        using var initializeResponse = await httpClient.PostAsync(
            "mcp",
            JsonContent(
                """
                {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"legacy","version":"1.0.0"}}}
                """));
        var sessionId = Assert.Single(
            initializeResponse.Headers.GetValues(McpProtocol.Headers.SessionId));

        using var deleteRequest = new HttpRequestMessage(HttpMethod.Delete, "mcp");
        deleteRequest.Headers.TryAddWithoutValidation(McpProtocol.Headers.SessionId, sessionId);
        using var deleteResponse = await httpClient.SendAsync(deleteRequest);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        using var afterDelete = await SendWithSessionAsync(
            httpClient,
            sessionId,
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        Assert.Equal(HttpStatusCode.NotFound, afterDelete.StatusCode);
    }

    [Fact]
    public async Task CurrentRequestWithoutMethodHeaderIsRejected()
    {
        await using var app = await CreateAppAsync();
        var httpClient = app.GetTestClient();

        using var response = await httpClient.PostAsync(
            "mcp",
            JsonContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}"""));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task<HttpResponseMessage> SendWithSessionAsync(
        HttpClient client,
        string sessionId,
        string body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "mcp")
        {
            Content = JsonContent(body),
        };
        request.Headers.TryAddWithoutValidation(McpProtocol.Headers.SessionId, sessionId);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendCurrentAsync(
        HttpClient client,
        string body,
        string method)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "mcp")
        {
            Content = JsonContent(body),
        };
        request.Headers.TryAddWithoutValidation(McpProtocol.Headers.Method, method);
        return await client.SendAsync(request);
    }

    private static StringContent JsonContent(string body) =>
        new(body, Encoding.UTF8, "application/json");

    private static async Task<WebApplication> CreateAppAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services
            .AddCapastrumMcpServer(new McpServerOptions
            {
                Name = "Capastrum.LegacyHttp.Tests",
                Version = "1.0.0",
            })
            .AddTool(
                "echo",
                "Echoes a value",
                (context, _) => ValueTask.FromResult<McpResult>(
                    McpToolResult.Text(context.Arguments.GetProperty("value").GetString()!)));

        var app = builder.Build();
        app.MapCapastrumMcp("/mcp");
        await app.StartAsync();
        return app;
    }
}
