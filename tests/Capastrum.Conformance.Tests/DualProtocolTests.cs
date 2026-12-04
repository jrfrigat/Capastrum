using System.Text.Json;
using Capastrum.JsonRpc;
using Capastrum.Mcp;
using Capastrum.Mcp.Client;
using Capastrum.Mcp.Protocol;
using Capastrum.Mcp.Protocol.Serialization;
using Xunit;

namespace Capastrum.Conformance.Tests;

public sealed class DualProtocolTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task LegacyAndCurrentClientsShareOneServer()
    {
        var server = CreateServer();

        var (legacyClientTransport, legacyServerTransport) = InMemoryJsonRpcTransport.CreatePair();
        var legacyClient = new JsonRpcPeer(legacyClientTransport);
        var legacyServerPeer = new JsonRpcPeer(legacyServerTransport);
        var legacySession = server.CreateSession(
            (notification, cancellationToken) => legacyServerPeer.NotifyAsync(
                notification.Method,
                notification.Params,
                cancellationToken));
        legacyServerPeer.RequestHandler = legacySession.HandleRequestAsync;
        legacyServerPeer.NotificationReceived += legacySession.HandleNotification;

        var (currentClientTransport, currentServerTransport) = InMemoryJsonRpcTransport.CreatePair();
        var currentServerPeer = new JsonRpcPeer(currentServerTransport);
        var currentSession = server.CreateSession(
            (notification, cancellationToken) => currentServerPeer.NotifyAsync(
                notification.Method,
                notification.Params,
                cancellationToken));
        currentServerPeer.RequestHandler = currentSession.HandleRequestAsync;
        currentServerPeer.NotificationReceived += currentSession.HandleNotification;

        await using var legacyClientLifetime = legacyClient;
        await using var legacyServerPeerLifetime = legacyServerPeer;
        await using var legacySessionLifetime = legacySession;
        await using var currentServerPeerLifetime = currentServerPeer;
        await using var currentSessionLifetime = currentSession;
        await using var currentClient = await McpClient.ConnectAsync(
            currentClientTransport,
            new McpClientOptions());

        var initialize = new McpInitializeRequestParams
        {
            ProtocolVersion = McpProtocol.LegacyVersion,
            Capabilities = new McpClientCapabilities(),
            ClientInfo = new McpImplementation { Name = "legacy-client", Version = "1.0.0" },
        };

        var initializeResult = await legacyClient
            .InvokeAsync(
                McpProtocol.Methods.Initialize,
                JsonSerializer.SerializeToElement(initialize, McpJsonContext.Default.McpInitializeRequestParams))
            .AsTask()
            .WaitAsync(Timeout);
        var initialized = initializeResult.Deserialize(McpJsonContext.Default.McpInitializeResult);
        Assert.Equal(McpProtocol.LegacyVersion, initialized!.ProtocolVersion);

        var legacyListResult = await legacyClient
            .InvokeAsync(McpProtocol.Methods.ListTools)
            .AsTask()
            .WaitAsync(Timeout);
        var legacyTools = legacyListResult.Deserialize(McpJsonContext.Default.McpListToolsResult);
        Assert.Contains(legacyTools!.Tools, static tool => tool.Name == "echo");

        var legacyCallParameters = new McpCallToolRequestParams
        {
            Name = "echo",
            Arguments = JsonSerializer.SerializeToElement(new { value = "legacy" }),
        };

        var legacyCallResult = await legacyClient
            .InvokeAsync(
                McpProtocol.Methods.CallTool,
                JsonSerializer.SerializeToElement(
                    legacyCallParameters,
                    McpJsonContext.Default.McpCallToolRequestParams))
            .AsTask()
            .WaitAsync(Timeout);
        var legacyCall = legacyCallResult.Deserialize(McpJsonContext.Default.McpCallToolResult);
        Assert.Equal("legacy", Assert.IsType<McpTextContent>(legacyCall!.Content[0]).Text);

        Assert.Contains(McpProtocol.LegacyVersion, currentClient.SupportedVersions);
        var currentTools = await currentClient.ListToolsAsync();
        Assert.Contains(currentTools.Tools, static tool => tool.Name == "echo");

        var currentCall = await currentClient.CallToolAsync(
            "echo",
            JsonSerializer.SerializeToElement(new { value = "current" }));
        Assert.Equal("current", Assert.IsType<McpTextContent>(currentCall.Content[0]).Text);
    }

    private static McpServer CreateServer()
    {
        var server = new McpServer(new McpServerOptions { Name = "dual", Version = "1.0.0" });
        server.RegisterTool(
            "echo",
            "Echoes a value",
            (context, _) => ValueTask.FromResult<McpResult>(
                McpToolResult.Text(context.Arguments.GetProperty("value").GetString()!)));

        return server;
    }
}
