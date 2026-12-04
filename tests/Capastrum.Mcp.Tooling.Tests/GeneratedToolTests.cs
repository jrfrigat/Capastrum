using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Capastrum.Mcp;
using Capastrum.Mcp.AspNetCore;
using Capastrum.Mcp.Client;
using Capastrum.Mcp.Protocol;
using Capastrum.Mcp.Tooling;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Capastrum.Mcp.Tooling.Tests;

public sealed class GeneratedToolTests
{
    [Fact]
    public async Task GeneratedToolsAreDiscoveredWithSchemas()
    {
        await using var app = await CreateAppAsync();

        await using var client = await ConnectAsync(app);

        var tools = await client.ListToolsAsync();
        var byName = tools.Tools.ToDictionary(static tool => tool.Name, StringComparer.Ordinal);

        Assert.Contains("echo", byName.Keys);
        Assert.Contains("Greet", byName.Keys);
        Assert.Contains("Add", byName.Keys);
        Assert.Contains("Choose", byName.Keys);
        Assert.Contains("Whoami", byName.Keys);
        Assert.Contains("Raw", byName.Keys);

        var echo = byName["echo"];
        Assert.Equal("Echo", echo.Title);
        Assert.Equal("Echoes a value.", echo.Description);
        var echoProperties = echo.InputSchema.GetProperty("properties");
        Assert.Equal("string", echoProperties.GetProperty("value").GetProperty("type").GetString());
        Assert.Equal(["value"], ReadRequired(echo.InputSchema));

        var add = byName["Add"];
        var addProperties = add.InputSchema.GetProperty("properties");
        Assert.Equal("integer", addProperties.GetProperty("left").GetProperty("type").GetString());
        Assert.Equal("integer", addProperties.GetProperty("right").GetProperty("type").GetString());
        Assert.Equal(["left"], ReadRequired(add.InputSchema));

        var choose = byName["Choose"];
        var enumValues = choose.InputSchema
            .GetProperty("properties")
            .GetProperty("kind")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(static value => value.GetString())
            .ToArray();
        Assert.Equal("Alpha,Beta", string.Join(",", enumValues));

        var whoami = byName["Whoami"];
        Assert.False(whoami.InputSchema.TryGetProperty("properties", out _));
        Assert.False(whoami.InputSchema.TryGetProperty("required", out _));

        var raw = byName["Raw"];
        Assert.False(raw.InputSchema.GetProperty("properties").GetProperty("element").TryGetProperty("type", out _));
    }

    [Fact]
    public async Task StaticAndInstanceToolsAreInvoked()
    {
        await using var app = await CreateAppAsync();
        await using var client = await ConnectAsync(app);

        Assert.Equal("hello", await CallTextAsync(client, "echo", new { value = "hello" }));
        Assert.Equal("Hello, Ada!", await CallTextAsync(client, "Greet", new { name = "Ada" }));
        Assert.Equal("3", await CallTextAsync(client, "Add", new { left = 2 }));
        Assert.Equal("7", await CallTextAsync(client, "Add", new { left = 2, right = 5 }));
        Assert.Equal("beta", await CallTextAsync(client, "Choose", new { kind = "Beta" }));
        Assert.Equal("none", await CallTextAsync(client, "Maybe", new { }));
        Assert.Equal("5", await CallTextAsync(client, "Maybe", new { value = 5 }));
    }

    [Fact]
    public async Task RequestContextAndCancellationAreInjected()
    {
        await using var app = await CreateAppAsync();
        await using var client = await ConnectAsync(app);

        Assert.Equal("acme:tester", await CallTextAsync(client, "Whoami", new { }));
        Assert.Equal("cancellable", await CallTextAsync(client, "Ping", new { }));
    }

    [Fact]
    public async Task JsonArgumentsAreForwarded()
    {
        await using var app = await CreateAppAsync();
        await using var client = await ConnectAsync(app);

        var text = await CallTextAsync(
            client,
            "Raw",
            new { element = new { nested = Enumerable.Range(1, 2).ToArray() } });

        using var document = JsonDocument.Parse(text);
        Assert.Equal(2, document.RootElement.GetProperty("nested").GetArrayLength());
    }

    [Fact]
    public async Task MissingRequiredArgumentReturnsError()
    {
        await using var app = await CreateAppAsync();
        await using var client = await ConnectAsync(app);

        var result = await client.CallToolAsync("echo", JsonSerializer.SerializeToElement(new { }));

        Assert.True(result.IsError);
        var content = Assert.IsType<McpTextContent>(Assert.Single(result.Content));
        Assert.Equal("Missing or invalid required argument 'value'.", content.Text);
    }

    [Fact]
    public async Task UnknownEnumValueReturnsError()
    {
        await using var app = await CreateAppAsync();
        await using var client = await ConnectAsync(app);

        var result = await client.CallToolAsync("Choose", JsonSerializer.SerializeToElement(new { kind = "Gamma" }));

        Assert.True(result.IsError);
        var content = Assert.IsType<McpTextContent>(Assert.Single(result.Content));
        Assert.Equal("Unknown value for argument 'kind'.", content.Text);
    }

    private static string[] ReadRequired(JsonElement schema) =>
        schema.GetProperty("required")
            .EnumerateArray()
            .Select(static value => value.GetString() ?? string.Empty)
            .ToArray();

    private static async Task<string> CallTextAsync(McpClient client, string name, object arguments)
    {
        var result = await client.CallToolAsync(name, JsonSerializer.SerializeToElement(arguments));
        Assert.NotEqual(true, result.IsError);

        var content = Assert.IsType<McpTextContent>(Assert.Single(result.Content));
        return content.Text;
    }

    private static async Task<McpClient> ConnectAsync(WebApplication app) =>
        await McpClient.ConnectAsync(new HttpMcpClientOptions
        {
            Endpoint = new Uri("http://localhost/mcp/acme"),
            HttpClient = app.GetTestClient(),
        });

    private static async Task<WebApplication> CreateAppAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddScoped<GreetingService>();
        builder.Services
            .AddCapastrumMcpServer(new McpServerOptions
            {
                Name = "Capastrum.Mcp.Tooling.Tests",
                Version = "1.0.0",
            })
            .AddGeneratedMcpTools();

        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            context.User = new ClaimsPrincipal(
                new ClaimsIdentity(
                    [new Claim(ClaimTypes.Name, "tester")],
                    authenticationType: "test"));

            await next(context);
        });

        app.MapCapastrumMcp("/mcp/{tenant}");
        await app.StartAsync();
        return app;
    }
}

public sealed class GreetingService
{
    private readonly string _salutation = "Hello";

    public string Greet(string name) => string.Create(CultureInfo.InvariantCulture, $"{_salutation}, {name}!");
}

public enum ToolKind
{
    Alpha,
    Beta,
}

[McpServerToolType]
public sealed class SampleTools(GreetingService greetings)
{
    private readonly GreetingService _greetings = greetings;

    [McpServerTool(Name = "echo", Title = "Echo", Description = "Echoes a value.")]
    public static string Echo(string value) => value;

    [McpServerTool]
    public string Greet(string name) => _greetings.Greet(name);

    [McpServerTool]
    public static int Add(int left, int right = 1) => left + right;

    [McpServerTool]
    public static string Maybe(int? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "none";

    [McpServerTool]
    public static string Choose(ToolKind kind) => kind == ToolKind.Alpha ? "alpha" : "beta";

    [McpServerTool]
    public static string Whoami(McpRequestContext request)
    {
        var tenant = request.RouteValues.GetValueOrDefault("tenant")?.ToString() ?? "none";
        var user = request.User.Identity?.Name ?? "anonymous";
        return $"{tenant}:{user}";
    }

    [McpServerTool]
    public static string Raw(JsonElement element) => element.GetRawText();

    [McpServerTool]
    public static string Ping(CancellationToken cancellationToken) =>
        cancellationToken.CanBeCanceled ? "cancellable" : "none";
}
