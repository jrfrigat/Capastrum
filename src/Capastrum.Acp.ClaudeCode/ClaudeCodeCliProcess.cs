using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Capastrum.JsonRpc.Transports;

namespace Capastrum.Acp.ClaudeCode;

internal sealed class ClaudeCodeCliProcess : IAsyncDisposable, IDisposable
{
    private static readonly ReadOnlyMemory<byte> NewLine = new byte[] { (byte)'\n' };
    private static readonly TimeSpan DefaultControlTimeout = TimeSpan.FromSeconds(30);

    private readonly Process _process;
    private readonly Stream _input;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> _controlRequests =
        new(StringComparer.Ordinal);
    private readonly Func<JsonElement, CancellationToken, ValueTask> _handler;
    private readonly Action<string>? _standardErrorReceived;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly TaskCompletionSource _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Task _readLoop;
    private readonly Task _stderrLoop;
    private int _disposed;
    private string _sessionId;

    private ClaudeCodeCliProcess(
        Process process,
        string sessionId,
        Func<JsonElement, CancellationToken, ValueTask> handler,
        Action<string>? standardErrorReceived)
    {
        _process = process;
        _sessionId = sessionId;
        _handler = handler;
        _standardErrorReceived = standardErrorReceived;
        _input = process.StandardInput.BaseStream;
        _readLoop = Task.Run(ReadLoopAsync);
        _stderrLoop = Task.Run(ReadStandardErrorAsync);
    }

    public string SessionId => _sessionId;

    public Task Completion => _completion.Task;

    public static ClaudeCodeCliProcess Start(
        ClaudeCodeAgentOptions options,
        ClaudeCodeSessionParameters parameters,
        Func<JsonElement, CancellationToken, ValueTask> handler)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(handler);

        var arguments = ClaudeCodeArguments.Build(options, parameters);
        var startInfo = StdioProcessLauncher.CreateStartInfo(
            options.Executable,
            arguments,
            parameters.WorkingDirectory,
            options.Environment,
            redirectStandardInput: true,
            redirectStandardOutput: true,
            redirectStandardError: true);

        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Could not start '{options.Executable}'.");

        return new ClaudeCodeCliProcess(
            process,
            parameters.SessionId,
            handler,
            options.StandardErrorReceived);
    }

    public ValueTask SendUserMessageAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);

        return SendUserMessageAsync(
            [new ClaudeCodeWireContentBlock { Type = "text", Text = text }],
            cancellationToken);
    }

    public ValueTask SendUserMessageAsync(
        IReadOnlyList<ClaudeCodeWireContentBlock> content,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        var message = new ClaudeCodeWireUserMessage
        {
            Message = new ClaudeCodeWireMessageBody
            {
                Content = content,
            },
        };

        return WriteAsync(
            message,
            ClaudeCodeJsonContext.Default.ClaudeCodeWireUserMessage,
            cancellationToken);
    }

    public async ValueTask<JsonElement> SendControlRequestAsync(
        string subtype,
        JsonElement? payload = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subtype);

        var requestId = Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<JsonElement>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        _controlRequests[requestId] = completion;

        try
        {
            var request = new ClaudeCodeWireControlRequest
            {
                RequestId = requestId,
                Request = CreateControlRequestPayload(subtype, payload),
            };

            await WriteAsync(
                request,
                ClaudeCodeJsonContext.Default.ClaudeCodeWireControlRequest,
                cancellationToken).ConfigureAwait(false);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(DefaultControlTimeout);

            return await completion.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
        }
        finally
        {
            _controlRequests.TryRemove(requestId, out _);
        }
    }

    public ValueTask SendControlResponseAsync(
        string requestId,
        JsonElement response,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);

        var message = new ClaudeCodeWireControlResponse
        {
            Response = new ClaudeCodeWireControlResponseBody
            {
                RequestId = requestId,
                Response = response,
            },
        };

        return WriteAsync(
            message,
            ClaudeCodeJsonContext.Default.ClaudeCodeWireControlResponse,
            cancellationToken);
    }

    public ValueTask SendControlErrorAsync(
        string requestId,
        string error,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(requestId);
        ArgumentException.ThrowIfNullOrWhiteSpace(error);

        var message = new ClaudeCodeWireControlResponse
        {
            Response = new ClaudeCodeWireControlResponseBody
            {
                Subtype = "error",
                RequestId = requestId,
                Error = error,
            },
        };

        return WriteAsync(
            message,
            ClaudeCodeJsonContext.Default.ClaudeCodeWireControlResponse,
            cancellationToken);
    }

    public async ValueTask InterruptAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var request = new ClaudeCodeWireControlRequest
            {
                RequestId = Guid.NewGuid().ToString("N"),
                Request = CreateControlRequestPayload("interrupt", payload: null),
            };

            await WriteAsync(
                request,
                ClaudeCodeJsonContext.Default.ClaudeCodeWireControlRequest,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (InvalidOperationException)
        {
        }
        catch (IOException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        TryKill();

        await _disposeCts.CancelAsync().ConfigureAwait(false);

        try
        {
            await _readLoop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        try
        {
            await _stderrLoop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        _input.Dispose();
        _process.Dispose();
        _writeLock.Dispose();
        _disposeCts.Dispose();
    }

    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
        GC.SuppressFinalize(this);
    }

    private async Task ReadLoopAsync()
    {
        Exception? failure = null;

        try
        {
            while (!_disposeCts.IsCancellationRequested)
            {
                var line = await _process.StandardOutput
                    .ReadLineAsync(_disposeCts.Token)
                    .ConfigureAwait(false);

                if (line is null)
                {
                    break;
                }

                if (line.Length == 0)
                {
                    continue;
                }

                JsonElement message;
                using (var document = JsonDocument.Parse(line))
                {
                    message = document.RootElement.Clone();
                }

                if (TryCompleteControlResponse(message))
                {
                    continue;
                }

                if (ClaudeCodeProtocol.TryGetInitSessionId(message, out var sessionId))
                {
                    _sessionId = sessionId;
                    _ = SendInitializeAsync();
                }

                try
                {
                    await _handler(message, _disposeCts.Token).ConfigureAwait(false);
                }
                catch (IOException exception)
                {
                    // The child may close stdin right after reading the last line it needs.
                    // Its stdout can still contain the result, so keep draining it.
                    failure ??= exception;
                }
            }
        }
        catch (OperationCanceledException) when (_disposeCts.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            failure = exception;
        }
        finally
        {
            var error = failure ?? new InvalidOperationException("The Claude Code process stopped.");

            foreach (var pending in _controlRequests)
            {
                pending.Value.TrySetException(error);
            }

            _controlRequests.Clear();
            _completion.TrySetResult();
        }
    }

    private bool TryCompleteControlResponse(JsonElement message)
    {
        if (!ClaudeCodeProtocol.IsType(message, "control_response")
            || !message.TryGetProperty("response", out var body)
            || !ClaudeCodeProtocol.TryGetString(body, "request_id", out var requestId)
            || !_controlRequests.TryRemove(requestId, out var completion))
        {
            return false;
        }

        if (ClaudeCodeProtocol.TryGetString(body, "subtype", out var subtype)
            && string.Equals(subtype, "error", StringComparison.Ordinal))
        {
            var error = ClaudeCodeProtocol.TryGetString(body, "error", out var errorMessage)
                ? errorMessage
                : "The Claude Code control request failed.";

            completion.TrySetException(new InvalidOperationException(error));
            return true;
        }

        var payload = body.TryGetProperty("response", out var response)
            ? response.Clone()
            : default;

        completion.TrySetResult(payload);
        return true;
    }

    private async Task SendInitializeAsync()
    {
        try
        {
            _ = await SendControlRequestAsync("initialize").ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (InvalidOperationException)
        {
        }
        catch (IOException)
        {
        }
    }

    private async Task ReadStandardErrorAsync()
    {
        try
        {
            while (await _process.StandardError
                .ReadLineAsync(_disposeCts.Token)
                .ConfigureAwait(false) is { } line)
            {
                _standardErrorReceived?.Invoke(line);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async ValueTask WriteAsync<T>(
        T message,
        JsonTypeInfo<T> typeInfo,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var payload = JsonSerializer.SerializeToUtf8Bytes(message, typeInfo);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await _input.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await _input.WriteAsync(NewLine, cancellationToken).ConfigureAwait(false);
            await _input.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private static JsonElement CreateControlRequestPayload(string subtype, JsonElement? payload)
    {
        using var stream = new MemoryStream();

        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("subtype", subtype);

            if (payload is { ValueKind: JsonValueKind.Object } value)
            {
                foreach (var property in value.EnumerateObject())
                {
                    property.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        using var document = JsonDocument.Parse(stream.ToArray());
        return document.RootElement.Clone();
    }

    private void TryKill()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}
