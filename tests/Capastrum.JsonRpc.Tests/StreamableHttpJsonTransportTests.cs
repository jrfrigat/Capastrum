using System.Net;
using System.Text;
using System.Text.Json;
using Capastrum.JsonRpc.Transports;
using Xunit;

namespace Capastrum.JsonRpc.Tests;

public sealed class StreamableHttpJsonTransportTests
{
    private static readonly Uri Endpoint = new("https://example.test/mcp");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task PostsJsonResponseAndEchoesSessionId()
    {
        var call = 0;
        string? firstAccept = null;
        string? firstMethod = null;
        string? firstAuthorization = null;
        string? firstProtocolVersion = null;
        string? firstSessionId = null;
        string? secondSessionId = null;
        string? customHeader = null;

        using var client = new HttpClient(new StubHandler(async request =>
        {
            call++;
            var accept = string.Join(",", request.Headers.Accept.Select(static value => value.MediaType));
            var method = request.Headers.TryGetValues("Mcp-Method", out var methods) ? methods.Single() : null;
            var authorization = request.Headers.Authorization?.ToString();
            var protocolVersion = request.Headers.TryGetValues("MCP-Protocol-Version", out var versions)
                ? versions.Single()
                : null;
            var session = request.Headers.TryGetValues("Mcp-Session-Id", out var sessions)
                ? sessions.Single()
                : null;
            var header = request.Headers.TryGetValues("X-Test", out var headers) ? headers.Single() : null;

            if (call == 1)
            {
                firstAccept = accept;
                firstMethod = method;
                firstAuthorization = authorization;
                firstProtocolVersion = protocolVersion;
                firstSessionId = session;
                customHeader = header;
            }
            else
            {
                secondSessionId = session;
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"jsonrpc":"2.0","id":1,"result":{"ok":true}}""",
                    Encoding.UTF8,
                    "application/json"),
            };
            if (call == 1)
            {
                response.Headers.TryAddWithoutValidation("Mcp-Session-Id", "session-1");
            }

            await Task.Yield();
            return response;
        }));

        await using var transport = new StreamableHttpJsonTransport(
            client,
            Endpoint,
            new StreamableHttpTransportOptions
            {
                ProtocolVersion = "2026-07-28",
                BearerToken = "token",
                Headers = new Dictionary<string, string> { ["X-Test"] = "value" },
            })
        {
            ConfigureRequest = static (request, message) =>
            {
                if (message is JsonRpcRequest rpcRequest)
                {
                    request.Headers.TryAddWithoutValidation("Mcp-Method", rpcRequest.Method);
                }
            },
        };

        await transport.SendAsync(new JsonRpcRequest { Id = new JsonRpcId(1), Method = "tools/list" });
        var first = Assert.IsType<JsonRpcResponse>(await ReadOneAsync(transport));
        Assert.True(first.Result?.GetProperty("ok").GetBoolean());

        await transport.SendAsync(new JsonRpcRequest { Id = new JsonRpcId(2), Method = "tools/list" });
        _ = await ReadOneAsync(transport);

        Assert.Contains("application/json", firstAccept);
        Assert.Contains("text/event-stream", firstAccept);
        Assert.Equal("tools/list", firstMethod);
        Assert.Equal("Bearer token", firstAuthorization);
        Assert.Equal("2026-07-28", firstProtocolVersion);
        Assert.Null(firstSessionId);
        Assert.Equal("value", customHeader);
        Assert.Equal("session-1", secondSessionId);
        Assert.Equal("session-1", transport.SessionId);
    }

    [Fact]
    public async Task StreamsSseResponseAndLaterNotifications()
    {
        using var client = new HttpClient(new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """
                data: {"jsonrpc":"2.0","id":7,"result":{"ok":true}}

                data: {"jsonrpc":"2.0","method":"notifications/message","params":{"level":"info"}}

                """,
                Encoding.UTF8,
                "text/event-stream"),
        })));

        await using var transport = new StreamableHttpJsonTransport(client, Endpoint);

        await transport.SendAsync(
            new JsonRpcRequest { Id = new JsonRpcId(7), Method = "tools/call" },
            CancellationToken.None);

        var response = Assert.IsType<JsonRpcResponse>(await ReadOneAsync(transport));
        Assert.Equal(new JsonRpcId(7), response.Id);

        var notification = Assert.IsType<JsonRpcNotification>(await ReadOneAsync(transport));
        Assert.Equal("notifications/message", notification.Method);
    }

    [Fact]
    public async Task StandaloneGetIsDisabledByDefault()
    {
        var getCalls = 0;
        using var client = new HttpClient(new StubHandler(request =>
        {
            if (request.Method == HttpMethod.Get)
            {
                getCalls++;
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
        }));

        await using var transport = new StreamableHttpJsonTransport(client, Endpoint);
        await transport.StartAsync();

        Assert.Equal(0, getCalls);
    }

    [Fact]
    public async Task StandaloneGetDeliversServerMessages()
    {
        string? authorization = null;
        string? protocolVersion = null;
        var getCalls = 0;

        using var client = new HttpClient(new StubHandler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            getCalls++;
            authorization = request.Headers.Authorization?.ToString();
            protocolVersion = request.Headers.TryGetValues("MCP-Protocol-Version", out var versions)
                ? versions.Single()
                : null;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    data: {"jsonrpc":"2.0","id":"server-1","method":"sampling/createMessage","params":{}}

                    """,
                    Encoding.UTF8,
                    "text/event-stream"),
            });
        }));

        await using var transport = new StreamableHttpJsonTransport(
            client,
            Endpoint,
            new StreamableHttpTransportOptions
            {
                EnableStandaloneGet = true,
                BearerToken = "token",
                ProtocolVersion = "2026-07-28",
            });

        await transport.StartAsync();
        await transport.StartAsync();

        var request = Assert.IsType<JsonRpcRequest>(await ReadOneAsync(transport));
        Assert.Equal("sampling/createMessage", request.Method);
        Assert.Equal("Bearer token", authorization);
        Assert.Equal("2026-07-28", protocolVersion);
        Assert.Equal(1, getCalls);
    }

    [Fact]
    public async Task NonSuccessStatusThrows()
    {
        using var client = new HttpClient(new StubHandler(_ =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError))));

        await using var transport = new StreamableHttpJsonTransport(client, Endpoint);

        await Assert.ThrowsAsync<HttpRequestException>(() => transport
            .SendAsync(new JsonRpcRequest { Id = new JsonRpcId(1), Method = "tools/list" })
            .AsTask());
    }

    private static async Task<JsonRpcMessage> ReadOneAsync(StreamableHttpJsonTransport transport)
    {
        await using var enumerator = transport.ReadAsync().GetAsyncEnumerator();
        Assert.True(await enumerator.MoveNextAsync().AsTask().WaitAsync(Timeout));
        return enumerator.Current;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => handler(request);
    }
}
