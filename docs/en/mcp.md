# Capastrum - MCP

> [Русская версия ->](../ru/mcp.md) - [README](https://github.com/jrfrigat/Capastrum/blob/main/README.md) - [Documentation](../README.md)

---

## Overview

| Package | Role |
| :-- | :-- |
| `Capastrum.Mcp.Protocol` | MCP 2026-07-28 contracts and source-generated serializer |
| `Capastrum.Mcp` | Server: tools, resources, prompts, completion, subscriptions, HTTP |
| `Capastrum.Mcp.AspNetCore` | ASP.NET Core host: DI, endpoint, request context, filters |
| `Capastrum.Mcp.Tooling` | Attribute-based tools and a compile-time source generator |
| `Capastrum.Mcp.Client` | Client: stdio, WebSocket, HTTP, MRTR resolution |

The protocol is stateless at its core. Every request carries its protocol version and client capabilities in `_meta`, servers advertise themselves through `server/discover`, and results declare their kind with `resultType`. Servers can be hosted as a stdio process, behind an HTTP endpoint, or over any duplex `IJsonRpcTransport`.

### Protocol revisions

One server instance and one HTTP endpoint serve both supported revisions:

| Revision | Handshake | Requests | HTTP |
| :-- | :-- | :-- | :-- |
| 2026-07-28 | `server/discover` | `_meta` carries `protocolVersion` and client capabilities | stateless POST with `Mcp-Method` |
| 2025-11-25 | `initialize`, then `notifications/initialized` | no `_meta` | `Mcp-Session-Id` returned by `initialize`; `DELETE` closes the session |

`McpProtocol.SupportedVersions` lists both. A 2025-11-25 client negotiates in `initialize` and shares the same tool, resource and prompt registry with a 2026-07-28 client, which discovers the server and remains stateless. An unknown requested version receives 2025-11-25 in the initialize response. On the stateless path a missing `Mcp-Method` or `_meta` is an error, so a 2026-07-28 request never silently downgrades into a legacy session.

---

## Server

```csharp
var server = new McpServer(new McpServerOptions
{
    Name = "Capastrum-Tools",
    Version = "1.0.0",
});
```

### Tools

```csharp
server.RegisterTool(
    "echo",
    "Echoes a value",
    (context, _) => ValueTask.FromResult<McpResult>(
        McpToolResult.Text(context.Arguments.GetProperty("value").GetString() ?? string.Empty)));
```

`RegisterTool` accepts a full `McpTool` for explicit input and output schemas, or a name, description and handler with a generated permissive input schema. `McpToolResult` creates text, JSON, error and input-required results.

### Resources and templates

```csharp
server.RegisterResource(
    new McpResource { Uri = "file:///readme.txt", Name = "readme" },
    (context, _) => ValueTask.FromResult(new McpReadResourceResult
    {
        Contents = new[] { new McpResourceContents { Uri = context.Uri, Text = "hello" } },
    }));

server.RegisterResourceTemplate(
    new McpResourceTemplate { UriTemplate = "file:///{path}", Name = "files" },
    (context, _) => ReadTextResourceAsync(context.Uri));
```

Exact resources are matched before templates, and templates are matched in registration order.

### Prompts

```csharp
server.RegisterPrompt(
    new McpPrompt { Name = "greet" },
    (_, _) => ValueTask.FromResult(new McpGetPromptResult
    {
        Messages = new[]
        {
            new McpPromptMessage
            {
                Role = McpRole.User,
                Content = new McpTextContent { Text = "Say hello." },
            },
        },
    }));
```

Register `SetCompletionHandler` to answer `completion/complete` for prompt arguments and resource templates.

### Request context

Tool handlers receive `McpToolCallContext` with the tool name, `Arguments`, `Meta`, `InputResponses` and `RequestState`. `Meta` exposes the progress token, protocol version and client information.

```csharp
await context.ReportProgressAsync(0.5, total: 1.0, message: "Halfway there");
await context.LogAsync(McpLoggingLevel.Info, "Indexing complete");
```

Resource and prompt handlers receive their own context types with the same metadata and MRTR state.

### Multi-round-trip requests

A tool can ask the client for input instead of returning a final result:

```csharp
return McpToolResult.InputRequired(
    "sampling-1",
    new McpCreateMessageInputRequest
    {
        Params = new McpCreateMessageRequestParams
        {
            MaxTokens = 100,
            Messages = new[]
            {
                new McpSamplingMessage
                {
                    Role = McpRole.User,
                    Content = JsonSerializer.SerializeToElement(prompt),
                },
            },
        },
    },
    requestState: "tool-state");
```

The result carries `resultType: "input_required"`, the input requests and opaque `requestState`. The client resolves the input and retries the call with `inputResponses` and the same state; the handler reads both from its context. Sampling, roots and elicitation are supported as input requests.

### Subscriptions

```csharp
await server.NotifyToolsChangedAsync();
await server.NotifyResourcesChangedAsync();
await server.NotifyPromptsChangedAsync();
await server.NotifyResourceUpdatedAsync("file:///readme.txt");
```

Notifications are delivered only to `subscriptions/listen` streams whose filters match the change. The server sends `notifications/subscriptions/acknowledged` when it accepts a subscription.

### HTTP

`HandleHttpRequestAsync` accepts a transport-neutral `McpHttpRequest` and returns `McpHttpResponse`:

```csharp
var response = await server.HandleHttpRequestAsync(
    new McpHttpRequest
    {
        Method = "POST",
        Headers = headers,
        Body = body,
    },
    cancellationToken);
```

The server validates `Mcp-Method` and `Mcp-Name` before dispatching. The response is suitable for an ASP.NET Core endpoint or any HTTP host. Long-lived subscriptions need a streaming adapter on top; `HandleHttpRequestAsync` handles single request/response exchanges.

### ASP.NET Core hosting

`Capastrum.Mcp.AspNetCore` registers the server in the application container and maps it as one stateless endpoint:

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services
    .AddCapastrumMcpServer(new McpServerOptions { Name = "MyServer", Version = "1.0.0" })
    .AddTool("echo", "Echoes a value", handler);

var app = builder.Build();
app.MapCapastrumMcp("/mcp");
await app.RunAsync();
```

`McpRequestContextAccessor.CurrentContext` exposes the `HttpContext`, route values and the authenticated `User` to a tool handler. `AddToolCallFilter<TFilter>()` adds a filter around tool calls; the default `McpExceptionToolCallFilter` turns an unhandled exception into an MCP error result.

The 2026-07-28 path is stateless: POST carries one JSON-RPC request or notification (202), other methods receive 405, and subscriptions or streaming are not available. The same endpoint also accepts a 2025-11-25 `initialize` POST without `Mcp-Method`; the response carries `Mcp-Session-Id` and later requests use that header until `DELETE` closes the session. `samples/McpAotHost` shows a Native AOT host with `JsonSerializerIsReflectionEnabledByDefault=false`.

### Attribute-based tools

`Capastrum.Mcp.Tooling` registers tools from annotated methods at build time. The package ships an incremental source generator, so handlers and JSON schemas are compiled into the application without reflection:

```csharp
using Capastrum.Mcp.Tooling;

[McpServerToolType]
public sealed class EchoTools(EchoService service)
{
    [McpServerTool(Name = "echo", Description = "Echoes a value.")]
    public string Echo(string value) => service.Echo(value);
}

builder.Services
    .AddCapastrumMcpServer(new McpServerOptions { Name = "MyServer", Version = "1.0.0" })
    .AddGeneratedMcpTools();
```

Parameters may be `string`, `bool`, `int`, `long`, `double`, `decimal`, `Guid`, `DateTime`, `JsonElement`, an enum or a nullable form of these. `CancellationToken` and `McpRequestContext` are injected and do not appear in the schema. Methods may return `void`, `McpResult`, `string`, `JsonElement` or one of the scalar types, directly or through `Task`/`ValueTask`; unsupported types fail the build with a `CAPMCP` diagnostic.

Instance tool types are registered as scoped services, so constructor injection works. Arguments are validated against the generated schema: a missing required argument or an unknown enum value returns an MCP error result. `Name` defaults to the method name, `Title` defaults to the method name, and `Description` can be set on the attribute or with `System.ComponentModel.DescriptionAttribute`. The generator emits `AddGeneratedMcpTools()` into the `Capastrum.Mcp.Tooling` namespace.

---

## Client

```csharp
await using var client = await McpClient.ConnectAsync(new StdioMcpClientOptions
{
    Command = "my-mcp-server",
});

var tools = await client.ListToolsAsync();
var result = await client.CallToolAsync(
    "echo",
    JsonSerializer.SerializeToElement(new { value = "hello" }));
```

`ConnectAsync` has three entry points:

| Options | Transport |
| :-- | :-- |
| `StdioMcpClientOptions` | Launches a child process and uses newline-delimited stdio |
| `HttpMcpClientOptions` | POSTs to an HTTP endpoint and adds `Mcp-Method` / `Mcp-Name` headers |
| `IJsonRpcTransport` + `McpClientOptions` | Any custom or pre-connected transport, including `WebSocketJsonTransport` |

The client performs `server/discover` during connect and stores `ServerInfo`, `Capabilities` and `SupportedVersions`. A transport that needs a post-handshake stream implements `IStartableJsonRpcTransport`; the client calls `StartAsync` after discovery.

### Streamable HTTP

`HttpMcpClientOptions.Mode = McpHttpTransportMode.Streamable` switches the HTTP connection from a single POST/JSON exchange to the Streamable HTTP transport. It sends `Accept: application/json, text/event-stream`, `MCP-Protocol-Version`, the captured `Mcp-Session-Id`, a bearer token and custom headers, accepts JSON or SSE responses, and keeps reading an SSE response after the matching reply so later notifications are delivered. `EnableStandaloneGet` opens one GET stream after `server/discover` and is off by default. `RequestTimeout` limits response headers only; leave it null for an unbounded stream and set `HttpClient.Timeout` to `Timeout.InfiniteTimeSpan` for long-lived connections.

```csharp
await using var client = await McpClient.ConnectAsync(new HttpMcpClientOptions
{
    Endpoint = new Uri("https://daemon.example/mcp"),
    Mode = McpHttpTransportMode.Streamable,
    BearerToken = token,
    EnableStandaloneGet = false,
    RequestTimeout = null,
});
```

This is the shape a stdio-to-HTTP proxy uses: connect with the streamable transport, then relay JSON-RPC messages between the HTTP peer and the stdio peer. The stateless mode remains the default.

### Operations

| Method | Purpose |
| :-- | :-- |
| `DiscoverAsync` | Re-read server identity and capabilities |
| `ListToolsAsync` / `CallToolAsync` | Tools |
| `ListResourcesAsync` / `ReadResourceAsync` / `ListResourceTemplatesAsync` | Resources |
| `ListPromptsAsync` / `GetPromptAsync` | Prompts |
| `CompleteAsync` | Argument completion |
| `ListenAsync` | Open a subscription stream |

### MRTR handlers

Set `SamplingHandler`, `RootsHandler` and `ElicitationHandler` in the client options. When a tool returns `input_required`, the client invokes the matching handler, collects the responses under their input ids and retries the original call with `inputResponses` and `requestState`. The loop continues until the tool returns a complete result or the client has no handler for a requested input.

### Notifications

`NotificationReceived` exposes every raw notification. Typed events are available for the common cases:

- `ToolsListChanged`
- `ResourcesListChanged`
- `PromptsListChanged`
- `ResourceUpdated`
- `StandardErrorReceived` for a stdio child process

---

## Coverage

Requests:

`server/discover`, `tools/list`, `tools/call`, `resources/list`, `resources/read`, `resources/templates/list`, `prompts/list`, `prompts/get`, `completion/complete`, `subscriptions/listen`, `sampling/createMessage`, `roots/list`, `elicitation/create`.

Notifications:

`notifications/cancelled`, `notifications/progress`, `notifications/message`, `notifications/tools/list_changed`, `notifications/resources/list_changed`, `notifications/resources/updated`, `notifications/prompts/list_changed`, `notifications/subscriptions/acknowledged`.

`arguments`, JSON schemas, structured content and elicitation schemas remain `JsonElement` because their shape belongs to the application.

---

## Related guides

- [JSON-RPC core](json-rpc.md) - envelope, peer and transports
- [ACP](acp.md) - host and agent side
- [Architecture](architecture.md) - package graph and design decisions
