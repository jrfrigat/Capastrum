using System.Text.Json;
using Capastrum.Mcp;
using Capastrum.Mcp.AspNetCore;
using Capastrum.Mcp.Protocol;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddCapastrumMcpServer(new McpServerOptions
    {
        Name = "Capastrum.McpAotHost",
        Version = "1.0.0",
    })
    .AddTool(
        "echo",
        "Echoes the value argument",
        static (context, _) =>
        {
            var value = context.Arguments.ValueKind == JsonValueKind.Object
                && context.Arguments.TryGetProperty("value", out var property)
                && property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;

            return ValueTask.FromResult<McpResult>(McpToolResult.Text(value ?? "empty"));
        },
        inputSchema: JsonElement.Parse(
            "{\"type\":\"object\",\"properties\":{\"value\":{\"type\":\"string\"}}}"));

var app = builder.Build();
app.MapCapastrumMcp("/mcp");
await app.RunAsync();
