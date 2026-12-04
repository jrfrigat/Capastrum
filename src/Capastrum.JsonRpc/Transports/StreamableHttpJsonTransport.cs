using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Capastrum.JsonRpc.Serialization;

namespace Capastrum.JsonRpc.Transports;

/// <summary>
/// Carries JSON-RPC messages over the Streamable HTTP transport: POST requests with protocol
/// headers, JSON or server-sent event responses, and an optional standalone GET stream.
/// </summary>
public sealed class StreamableHttpJsonTransport : IStartableJsonRpcTransport
{
    private const string SessionIdHeader = "Mcp-Session-Id";
    private const string ProtocolVersionHeader = "MCP-Protocol-Version";

    private readonly HttpClient _client;
    private readonly Uri _endpoint;
    private readonly StreamableHttpTransportOptions _options;
    private readonly bool _ownsClient;
    private readonly Channel<JsonRpcMessage> _incoming = Channel.CreateUnbounded<JsonRpcMessage>();
    private readonly ConcurrentDictionary<JsonRpcId, TaskCompletionSource<bool>> _waiters = new();
    private readonly ConcurrentDictionary<Task, byte> _pumps = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private string? _sessionId;
    private int _standaloneGetStarted;
    private int _disposed;

    /// <summary>
    /// Creates a transport that posts messages to the given endpoint.
    /// </summary>
    /// <param name="client">The HTTP client.</param>
    /// <param name="endpoint">The absolute MCP endpoint.</param>
    /// <param name="options">The transport options.</param>
    /// <param name="ownsClient">Whether disposing the transport disposes the HTTP client.</param>
    public StreamableHttpJsonTransport(
        HttpClient client,
        Uri endpoint,
        StreamableHttpTransportOptions? options = null,
        bool ownsClient = false)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(endpoint);

        if (!endpoint.IsAbsoluteUri)
        {
            throw new ArgumentException("The endpoint must be absolute.", nameof(endpoint));
        }

        options ??= new StreamableHttpTransportOptions();
        if (options.Timeout is { } timeout
            && timeout != Timeout.InfiniteTimeSpan
            && timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The timeout must be positive or infinite.");
        }

        _client = client;
        _endpoint = endpoint;
        _options = options;
        _ownsClient = ownsClient;
    }

    /// <summary>
    /// Allows the owner to add protocol headers to every outgoing request.
    /// The message is null for the standalone GET.
    /// </summary>
    public Action<HttpRequestMessage, JsonRpcMessage?>? ConfigureRequest { get; set; }

    /// <summary>The session id assigned by the server, when one was returned.</summary>
    public string? SessionId => Volatile.Read(ref _sessionId);

    /// <inheritdoc />
    public async ValueTask StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (!_options.EnableStandaloneGet
            || Interlocked.Exchange(ref _standaloneGetStarted, 1) != 0)
        {
            return;
        }

        using var timeoutCts = CreateRequestSource(cancellationToken);
        HttpResponseMessage? response = null;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _endpoint);
            ApplyHeaders(request, message: null, includeJsonAccept: false);

            response = await _client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token).ConfigureAwait(false);

            CaptureSession(response);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"The standalone GET returned {(int)response.StatusCode} ({response.ReasonPhrase}).",
                    inner: null,
                    response.StatusCode);
            }

            if (!IsEventStream(response))
            {
                throw new HttpRequestException(
                    "The standalone GET response is not an event stream.",
                    inner: null,
                    response.StatusCode);
            }

            var pump = PumpAsync(response, expectedId: null, waiter: null);
            response = null;
            Track(pump);
        }
        catch
        {
            response?.Dispose();
            Volatile.Write(ref _standaloneGetStarted, 0);
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask SendAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(message);

        using var timeoutCts = CreateRequestSource(cancellationToken);
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, JsonRpcJsonContext.Default.JsonRpcMessage);
        using var content = new ByteArrayContent(payload);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
        {
            Content = content,
        };
        ApplyHeaders(request, message, includeJsonAccept: true);

        var response = await _client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            timeoutCts.Token).ConfigureAwait(false);

        var handedToPump = false;

        try
        {
            CaptureSession(response);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"The JSON-RPC endpoint returned {(int)response.StatusCode} ({response.ReasonPhrase}).",
                    inner: null,
                    response.StatusCode);
            }

            if (IsEventStream(response))
            {
                if (message is JsonRpcRequest rpcRequest)
                {
                    var waiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    if (!_waiters.TryAdd(rpcRequest.Id, waiter))
                    {
                        throw new InvalidOperationException(
                            $"A request with id '{rpcRequest.Id}' is already waiting.");
                    }

                    try
                    {
                        handedToPump = true;
                        Track(PumpAsync(response, rpcRequest.Id, waiter));
                        await waiter.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        _waiters.TryRemove(rpcRequest.Id, out _);
                    }

                    return;
                }

                handedToPump = true;
                Track(PumpAsync(response, expectedId: null, waiter: null));
                return;
            }

            await ReadJsonResponseAsync(response, timeoutCts.Token).ConfigureAwait(false);
        }
        finally
        {
            if (!handedToPump)
            {
                response.Dispose();
            }
        }
    }

    /// <inheritdoc />
    public IAsyncEnumerable<JsonRpcMessage> ReadAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _incoming.Reader.ReadAllAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _disposeCts.CancelAsync().ConfigureAwait(false);
        _incoming.Writer.TryComplete();

        foreach (var waiter in _waiters.Values)
        {
            waiter.TrySetCanceled();
        }

        _waiters.Clear();

        if (!_pumps.IsEmpty)
        {
            try
            {
                await Task.WhenAll(_pumps.Keys).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }
        }

        _disposeCts.Dispose();

        if (_ownsClient)
        {
            _client.Dispose();
        }
    }

    private async Task ReadJsonResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.Content is null)
        {
            return;
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (bytes.Length == 0)
        {
            return;
        }

        var reply = JsonSerializer.Deserialize(bytes, JsonRpcJsonContext.Default.JsonRpcMessage);
        if (reply is not null)
        {
            await _incoming.Writer.WriteAsync(reply, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task PumpAsync(
        HttpResponseMessage response,
        JsonRpcId? expectedId,
        TaskCompletionSource<bool>? waiter)
    {
        try
        {
            await using var stream = await response.Content
                .ReadAsStreamAsync(_disposeCts.Token)
                .ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            await foreach (var message in ReadEventsAsync(reader, _disposeCts.Token).ConfigureAwait(false))
            {
                await _incoming.Writer.WriteAsync(message, _disposeCts.Token).ConfigureAwait(false);

                if (expectedId is { } id
                    && message is JsonRpcResponse rpcResponse
                    && rpcResponse.Id is { } responseId
                    && responseId.Equals(id))
                {
                    waiter?.TrySetResult(true);
                }
            }

            waiter?.TrySetException(
                new InvalidOperationException("The event stream ended before the JSON-RPC response arrived."));
        }
        catch (OperationCanceledException) when (_disposeCts.IsCancellationRequested)
        {
            waiter?.TrySetCanceled();
        }
        catch (Exception exception)
        {
            waiter?.TrySetException(exception);
            _incoming.Writer.TryComplete(exception);
        }
        finally
        {
            response.Dispose();
        }
    }

    private static async IAsyncEnumerable<JsonRpcMessage> ReadEventsAsync(
        StreamReader reader,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var data = new StringBuilder();

        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0)
            {
                if (data.Length == 0)
                {
                    continue;
                }

                var payload = data.ToString();
                data.Clear();
                var message = JsonSerializer.Deserialize(payload, JsonRpcJsonContext.Default.JsonRpcMessage);
                if (message is not null)
                {
                    yield return message;
                }

                continue;
            }

            if (line[0] == ':'
                || !line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var value = line.AsSpan(5);
            if (!value.IsEmpty && value[0] == ' ')
            {
                value = value[1..];
            }

            if (data.Length > 0)
            {
                data.Append('\n');
            }

            data.Append(value);
        }

        if (data.Length > 0)
        {
            var message = JsonSerializer.Deserialize(
                data.ToString(),
                JsonRpcJsonContext.Default.JsonRpcMessage);
            if (message is not null)
            {
                yield return message;
            }
        }
    }

    private void ApplyHeaders(HttpRequestMessage request, JsonRpcMessage? message, bool includeJsonAccept)
    {
        if (includeJsonAccept)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        if (!string.IsNullOrEmpty(_options.ProtocolVersion))
        {
            request.Headers.TryAddWithoutValidation(ProtocolVersionHeader, _options.ProtocolVersion);
        }

        if (Volatile.Read(ref _sessionId) is { Length: > 0 } sessionId)
        {
            request.Headers.TryAddWithoutValidation(SessionIdHeader, sessionId);
        }

        if (!string.IsNullOrEmpty(_options.BearerToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.BearerToken);
        }

        if (_options.Headers is { } headers)
        {
            foreach (var header in headers)
            {
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        ConfigureRequest?.Invoke(request, message);
    }

    private CancellationTokenSource CreateRequestSource(CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCts.Token);
        if (_options.Timeout is { } timeout && timeout != Timeout.InfiniteTimeSpan)
        {
            source.CancelAfter(timeout);
        }

        return source;
    }

    private void CaptureSession(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues(SessionIdHeader, out var values)
            && values.FirstOrDefault() is { Length: > 0 } sessionId)
        {
            Volatile.Write(ref _sessionId, sessionId);
        }
    }

    private static bool IsEventStream(HttpResponseMessage response) =>
        string.Equals(
            response.Content?.Headers.ContentType?.MediaType,
            "text/event-stream",
            StringComparison.OrdinalIgnoreCase);

    private void Track(Task pump)
    {
        _pumps[pump] = 0;
        _ = pump.ContinueWith(
            static (task, state) => ((ConcurrentDictionary<Task, byte>)state!).TryRemove(task, out _),
            _pumps,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
