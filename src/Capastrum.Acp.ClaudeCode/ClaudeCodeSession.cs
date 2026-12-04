using System.Text.Json;
using Capastrum.Acp.Protocol;
using Capastrum.Acp.Server;
using Capastrum.JsonRpc;

namespace Capastrum.Acp.ClaudeCode;

internal sealed class ClaudeCodeSession : IAsyncDisposable, IDisposable
{
    private readonly ClaudeCodeAgentOptions _options;
    private readonly ClaudeCodeSessionParameters _parameters;
    private readonly ClaudeCodeCliProcess _process;
    private readonly SemaphoreSlim _promptLock = new(1, 1);
    private AcpPromptContext? _context;
    private TaskCompletionSource<ClaudeResult>? _turn;
    private int _disposed;

    private ClaudeCodeSession(
        ClaudeCodeAgentOptions options,
        ClaudeCodeSessionParameters parameters)
    {
        _options = options;
        _parameters = parameters;
        _process = ClaudeCodeCliProcess.Start(options, parameters, HandleMessageAsync);
    }

    public string SessionId => _parameters.SessionId;

    public string CurrentMode => _parameters.PermissionMode ?? _options.PermissionMode ?? "default";

    public static ClaudeCodeSession Start(
        ClaudeCodeAgentOptions options,
        ClaudeCodeSessionParameters parameters) =>
        new(options, parameters);

    public async ValueTask<AcpPromptResponse> PromptAsync(
        AcpPromptContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _promptLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var turn = new TaskCompletionSource<ClaudeResult>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            _context = context;
            _turn = turn;

            var content = ClaudeCodePromptConverter.Convert(context.Prompt);
            await _process.SendUserMessageAsync(content, cancellationToken).ConfigureAwait(false);

            var completed = await Task.WhenAny(turn.Task, _process.Completion)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);

            if (ReferenceEquals(completed, _process.Completion) && !turn.Task.IsCompleted)
            {
                throw new InvalidOperationException(
                    "The Claude Code process stopped before the prompt completed.");
            }

            var result = await turn.Task.ConfigureAwait(false);
            return new AcpPromptResponse { StopReason = MapStopReason(result) };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await _process.InterruptAsync(CancellationToken.None).ConfigureAwait(false);
            return new AcpPromptResponse { StopReason = AcpStopReason.Cancelled };
        }
        finally
        {
            _context = null;
            _turn = null;
            _promptLock.Release();
        }
    }

    public async ValueTask SetModeAsync(string modeId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modeId);

        var payload = JsonSerializer.SerializeToElement(
            new ClaudeCodeSetModePayload { Mode = modeId },
            ClaudeCodeJsonContext.Default.ClaudeCodeSetModePayload);

        _ = await _process.SendControlRequestAsync(
            "set_permission_mode",
            payload,
            cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask SetModelAsync(string model, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        var payload = JsonSerializer.SerializeToElement(
            new ClaudeCodeSetModelPayload { Model = model },
            ClaudeCodeJsonContext.Default.ClaudeCodeSetModelPayload);

        _ = await _process.SendControlRequestAsync(
            "set_model",
            payload,
            cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _turn?.TrySetException(new ObjectDisposedException(nameof(ClaudeCodeSession)));

        await _process.DisposeAsync().ConfigureAwait(false);
        _promptLock.Dispose();
    }

    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
        GC.SuppressFinalize(this);
    }

    private async ValueTask HandleMessageAsync(
        JsonElement message,
        CancellationToken cancellationToken)
    {
        if (ClaudeCodeProtocol.TryGetTextDelta(message, out var text))
        {
            if (text.Length > 0)
            {
                await SendUpdateAsync(
                    new AcpAgentMessageChunk
                    {
                        Content = new AcpTextContent { Text = text },
                    },
                    cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        if (ClaudeCodeProtocol.TryGetThinkingDelta(message, out var thinking))
        {
            if (thinking.Length > 0)
            {
                await SendUpdateAsync(
                    new AcpAgentThoughtChunk
                    {
                        Content = new AcpTextContent { Text = thinking },
                    },
                    cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        if (ClaudeCodeProtocol.TryGetPermissionRequest(message, out var permission))
        {
            await HandlePermissionAsync(permission, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (ClaudeCodeProtocol.TryGetResult(message, out var result))
        {
            _turn?.TrySetResult(result);
            return;
        }

        if (ClaudeCodeProtocol.IsType(message, "control_request")
            && ClaudeCodeProtocol.TryGetString(message, "request_id", out var requestId))
        {
            await _process.SendControlErrorAsync(
                requestId,
                "This control request is not supported by the Capastrum bridge.",
                cancellationToken).ConfigureAwait(false);

            return;
        }

        foreach (var toolUse in ClaudeCodeProtocol.EnumerateToolUses(message))
        {
            await SendToolUseAsync(toolUse, cancellationToken).ConfigureAwait(false);
        }

        foreach (var toolResult in ClaudeCodeProtocol.EnumerateToolResults(message))
        {
            await SendToolResultAsync(toolResult, cancellationToken).ConfigureAwait(false);
        }
    }

    private ValueTask SendUpdateAsync(
        AcpSessionUpdate update,
        CancellationToken cancellationToken)
    {
        var context = _context;

        return context is null
            ? ValueTask.CompletedTask
            : context.SendUpdateAsync(update, cancellationToken);
    }

    private ValueTask SendToolUseAsync(
        ClaudeToolUse toolUse,
        CancellationToken cancellationToken)
    {
        var notification = new AcpToolCallNotification
        {
            ToolCallId = toolUse.ToolUseId,
            Title = ClaudeCodeToolMapper.GetTitle(toolUse.Name, toolUse.Input),
            Name = toolUse.Name,
            Kind = ClaudeCodeToolMapper.GetKind(toolUse.Name),
            Status = AcpToolCallStatus.InProgress,
            Locations = ClaudeCodeToolMapper.GetLocations(toolUse.Name, toolUse.Input),
            RawInput = toolUse.Input.ValueKind == JsonValueKind.Undefined
                ? null
                : toolUse.Input,
        };

        return SendUpdateAsync(notification, cancellationToken);
    }

    private ValueTask SendToolResultAsync(
        ClaudeToolResult toolResult,
        CancellationToken cancellationToken)
    {
        var notification = new AcpToolCallUpdateNotification
        {
            ToolCallId = toolResult.ToolUseId,
            Status = toolResult.IsError
                ? AcpToolCallStatus.Failed
                : AcpToolCallStatus.Completed,
            Content = CreateToolCallContent(toolResult.Content),
            RawOutput = toolResult.Content.ValueKind == JsonValueKind.Undefined
                ? null
                : toolResult.Content,
        };

        return SendUpdateAsync(notification, cancellationToken);
    }

    private async ValueTask HandlePermissionAsync(
        ClaudePermissionRequest permission,
        CancellationToken cancellationToken)
    {
        var context = _context;

        if (context is null)
        {
            await DenyAsync(
                permission.RequestId,
                "There is no active ACP prompt.",
                cancellationToken).ConfigureAwait(false);

            return;
        }

        var toolCall = new AcpToolCallUpdate
        {
            ToolCallId = permission.ToolUseId ?? permission.RequestId,
            Title = permission.Description
                ?? ClaudeCodeToolMapper.GetTitle(permission.ToolName, permission.Input),
            Name = permission.ToolName,
            Kind = ClaudeCodeToolMapper.GetKind(permission.ToolName),
            Status = AcpToolCallStatus.Pending,
            Locations = ClaudeCodeToolMapper.GetLocations(permission.ToolName, permission.Input),
            RawInput = permission.Input.ValueKind == JsonValueKind.Undefined
                ? null
                : permission.Input,
        };

        AcpPermissionOption[] options =
        [
            new()
            {
                OptionId = "allow-once",
                Name = "Allow once",
                Kind = AcpPermissionOptionKind.AllowOnce,
            },
            new()
            {
                OptionId = "allow-always",
                Name = "Allow for this session",
                Kind = AcpPermissionOptionKind.AllowAlways,
            },
            new()
            {
                OptionId = "reject-once",
                Name = "Reject once",
                Kind = AcpPermissionOptionKind.RejectOnce,
            },
            new()
            {
                OptionId = "reject-always",
                Name = "Reject for this session",
                Kind = AcpPermissionOptionKind.RejectAlways,
            },
        ];

        AcpRequestPermissionResponse response;

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                context.CancellationToken);

            response = await context.RequestPermissionAsync(toolCall, options, linked.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            await DenyAsync(
                permission.RequestId,
                "The prompt was cancelled.",
                CancellationToken.None).ConfigureAwait(false);

            return;
        }
        catch (JsonRpcException)
        {
            await DenyAsync(
                permission.RequestId,
                "The permission request failed.",
                cancellationToken).ConfigureAwait(false);

            return;
        }
        catch (InvalidOperationException)
        {
            await DenyAsync(
                permission.RequestId,
                "The permission request failed.",
                cancellationToken).ConfigureAwait(false);

            return;
        }

        if (response.Outcome is not AcpSelectedPermissionOutcome selected)
        {
            await DenyAsync(
                permission.RequestId,
                "The permission request was cancelled.",
                cancellationToken).ConfigureAwait(false);

            return;
        }

        var allow = selected.OptionId is "allow-once" or "allow-always";

        var permissionResponse = new ClaudeCodePermissionResponse
        {
            Behavior = allow ? "allow" : "deny",
            Message = allow ? null : "The user denied the tool call.",
            UpdatedInput = allow && permission.Input.ValueKind != JsonValueKind.Undefined
                ? permission.Input
                : null,
            UpdatedPermissions = allow && selected.OptionId == "allow-always"
                ? permission.PermissionSuggestions
                : null,
        };

        var payload = JsonSerializer.SerializeToElement(
            permissionResponse,
            ClaudeCodeJsonContext.Default.ClaudeCodePermissionResponse);

        await _process.SendControlResponseAsync(permission.RequestId, payload, cancellationToken)
            .ConfigureAwait(false);
    }

    private ValueTask DenyAsync(
        string requestId,
        string message,
        CancellationToken cancellationToken)
    {
        var response = new ClaudeCodePermissionResponse
        {
            Behavior = "deny",
            Message = message,
        };

        var payload = JsonSerializer.SerializeToElement(
            response,
            ClaudeCodeJsonContext.Default.ClaudeCodePermissionResponse);

        return _process.SendControlResponseAsync(requestId, payload, cancellationToken);
    }

    private static IReadOnlyList<AcpToolCallContent>? CreateToolCallContent(JsonElement content)
    {
        var text = content.ValueKind switch
        {
            JsonValueKind.String => content.GetString(),
            JsonValueKind.Array => JoinTextBlocks(content),
            _ => null,
        };

        return string.IsNullOrEmpty(text)
            ? null
            : [new AcpContentToolCallContent { Content = new AcpTextContent { Text = text } }];
    }

    private static string? JoinTextBlocks(JsonElement content)
    {
        var parts = new List<string>();

        foreach (var block in content.EnumerateArray())
        {
            if (ClaudeCodeProtocol.IsType(block, "text")
                && ClaudeCodeProtocol.TryGetString(block, "text", out var text))
            {
                parts.Add(text);
            }
        }

        return parts.Count == 0 ? null : string.Join('\n', parts);
    }

    private static AcpStopReason MapStopReason(ClaudeResult result)
    {
        if (string.Equals(result.StopReason, "max_tokens", StringComparison.Ordinal))
        {
            return AcpStopReason.MaxTokens;
        }

        if (string.Equals(result.StopReason, "refusal", StringComparison.Ordinal))
        {
            return AcpStopReason.Refusal;
        }

        if (string.Equals(result.StopReason, "cancelled", StringComparison.Ordinal)
            || string.Equals(result.StopReason, "interrupted", StringComparison.Ordinal))
        {
            return AcpStopReason.Cancelled;
        }

        if (string.Equals(result.Subtype, "error_max_turns", StringComparison.Ordinal))
        {
            return AcpStopReason.MaxTurnRequests;
        }

        return AcpStopReason.EndTurn;
    }
}
