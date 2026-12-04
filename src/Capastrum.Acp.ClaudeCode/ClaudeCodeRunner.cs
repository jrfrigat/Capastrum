using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;
using Capastrum.Acp.Protocol;
using Capastrum.JsonRpc.Transports;

namespace Capastrum.Acp.ClaudeCode;

/// <summary>Whether a Claude Code executable can be used.</summary>
/// <param name="Executable">The executable that was probed.</param>
/// <param name="Available">Whether it started and reported its version.</param>
/// <param name="Version">What <c>--version</c> printed, when it ran.</param>
/// <param name="Error">Why the probe failed, when it did.</param>
public sealed record ClaudeCodeAvailability(
    string Executable,
    bool Available,
    string? Version,
    string? Error);

/// <summary>A header sent to an MCP server.</summary>
/// <param name="Name">The header name.</param>
/// <param name="Value">The header value.</param>
public sealed record ClaudeCodeMcpHeader(string Name, string Value);

/// <summary>An MCP server passed to Claude Code for one run.</summary>
public sealed record ClaudeCodeMcpServer
{
    /// <summary>The server name.</summary>
    public required string Name { get; init; }

    /// <summary>The transport type; null means stdio.</summary>
    public string? Type { get; init; }

    /// <summary>The stdio command.</summary>
    public string? Command { get; init; }

    /// <summary>The stdio arguments.</summary>
    public IReadOnlyList<string>? Args { get; init; }

    /// <summary>The stdio environment variables.</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>The HTTP or SSE URL.</summary>
    public string? Url { get; init; }

    /// <summary>The HTTP or SSE headers.</summary>
    public IReadOnlyList<ClaudeCodeMcpHeader>? Headers { get; init; }
}

/// <summary>A tool call Claude Code asks the host to allow.</summary>
/// <param name="ToolName">The programmatic tool name.</param>
/// <param name="ToolUseId">The tool call identifier, when known.</param>
/// <param name="Input">The raw tool input.</param>
/// <param name="Description">A human-readable description, when the agent sent one.</param>
/// <param name="Suggestions">Permission suggestions the agent offered.</param>
public sealed record ClaudeCodePermissionRequest(
    string ToolName,
    string? ToolUseId,
    JsonElement Input,
    string? Description,
    JsonElement? Suggestions);

/// <summary>An update streamed by a Claude Code run.</summary>
public abstract record ClaudeCodeUpdate;

/// <summary>A chunk of the assistant's text.</summary>
/// <param name="Text">The chunk.</param>
public sealed record ClaudeCodeTextUpdate(string Text) : ClaudeCodeUpdate;

/// <summary>A chunk of the assistant's reasoning.</summary>
/// <param name="Text">The chunk.</param>
public sealed record ClaudeCodeThinkingUpdate(string Text) : ClaudeCodeUpdate;

/// <summary>A tool call that started.</summary>
/// <param name="ToolCallId">The tool call identifier.</param>
/// <param name="Name">The programmatic tool name.</param>
/// <param name="Title">A human-readable title.</param>
/// <param name="Input">The raw tool input.</param>
public sealed record ClaudeCodeToolCallUpdate(
    string ToolCallId,
    string Name,
    string Title,
    JsonElement? Input) : ClaudeCodeUpdate;

/// <summary>A tool call that finished.</summary>
/// <param name="ToolCallId">The tool call identifier.</param>
/// <param name="IsError">Whether the tool reported a failure.</param>
/// <param name="Content">The textual output, when it could be read.</param>
public sealed record ClaudeCodeToolResultUpdate(
    string ToolCallId,
    bool IsError,
    string? Content) : ClaudeCodeUpdate;

/// <summary>The run reported a failure outside a result message.</summary>
/// <param name="Message">The failure text.</param>
public sealed record ClaudeCodeErrorUpdate(string Message) : ClaudeCodeUpdate;

/// <summary>How a Claude Code run ended.</summary>
/// <param name="SessionId">The session identifier passed to Claude Code.</param>
/// <param name="Succeeded">Whether the run ended without an error or a cancellation.</param>
/// <param name="StopReason">The stop reason Claude Code reported.</param>
/// <param name="Text">The final result text, when Claude Code reported one.</param>
/// <param name="Error">The failure text, when the run failed.</param>
public sealed record ClaudeCodeRunResult(
    string SessionId,
    bool Succeeded,
    string? StopReason,
    string? Text,
    string? Error);

/// <summary>Everything one Claude Code run needs.</summary>
public sealed record ClaudeCodeRunRequest
{
    /// <summary>The prompt sent to Claude Code.</summary>
    public required string Prompt { get; init; }

    /// <summary>The directory Claude Code works in.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>The Claude Code executable; defaults to <c>claude</c>.</summary>
    public string Executable { get; init; } = "claude";

    /// <summary>Extra arguments added after the Claude Code arguments.</summary>
    public IReadOnlyList<string> AdditionalArguments { get; init; } = [];

    /// <summary>Environment variables added to the Claude Code process.</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>The model alias or identifier.</summary>
    public string? Model { get; init; }

    /// <summary>The permission mode.</summary>
    public string? PermissionMode { get; init; }

    /// <summary>A replacement system prompt.</summary>
    public string? SystemPrompt { get; init; }

    /// <summary>Text appended to the default system prompt.</summary>
    public string? AppendSystemPrompt { get; init; }

    /// <summary>Additional directories Claude Code may access.</summary>
    public IReadOnlyList<string> AdditionalDirectories { get; init; } = [];

    /// <summary>Tools allowed without a permission prompt.</summary>
    public IReadOnlyList<string> AllowedTools { get; init; } = [];

    /// <summary>Tools removed from the model's context.</summary>
    public IReadOnlyList<string> DisallowedTools { get; init; } = [];

    /// <summary>The maximum number of agent turns.</summary>
    public int? MaxTurns { get; init; }

    /// <summary>MCP servers passed to Claude Code.</summary>
    public IReadOnlyList<ClaudeCodeMcpServer> McpServers { get; init; } = [];

    /// <summary>
    /// Decides every tool permission request. It returns true to allow the call; a null callback denies
    /// every request.
    /// </summary>
    public Func<ClaudeCodePermissionRequest, CancellationToken, ValueTask<bool>>? OnPermission { get; init; }

    /// <summary>Receives every line Claude Code writes to standard error.</summary>
    public Action<string>? OnStderr { get; init; }

    /// <summary>Whether Claude Code emits partial message events.</summary>
    public bool IncludePartialMessages { get; init; } = true;

    /// <summary>Whether the run's MCP servers replace the local MCP configuration.</summary>
    public bool StrictMcpConfig { get; init; } = true;
}

/// <summary>
/// Runs Claude Code without the Agent Client Protocol: it launches the CLI directly, streams its
/// output as neutral updates and reports the result when the run ends.
/// </summary>
/// <remarks>
/// <see cref="StartAsync"/> starts the process and returns at once; the prompt is sent and the output
/// is read in the background, so the caller's thread is not held for the length of the run. The
/// run shares the process, stream-json and tool-mapping layers with the ACP bridge.
/// </remarks>
public static class ClaudeCodeRunner
{
    /// <summary>Checks that an executable starts and reports its version.</summary>
    /// <param name="executable">The executable to probe; defaults to <c>claude</c>.</param>
    /// <param name="cancellationToken">Cancels the probe.</param>
    /// <returns>Whether the executable is available, and its version or the error.</returns>
    public static async Task<ClaudeCodeAvailability> ProbeAsync(
        string executable = "claude",
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);

        try
        {
            var startInfo = StdioProcessLauncher.CreateStartInfo(
                executable,
                ["--version"],
                redirectStandardOutput: true,
                redirectStandardError: true);

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                return new ClaudeCodeAvailability(executable, false, null, "The process did not start.");
            }

            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            var error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

            if (process.ExitCode != 0)
            {
                return new ClaudeCodeAvailability(
                    executable,
                    false,
                    null,
                    string.IsNullOrWhiteSpace(error) ? $"Exit code {process.ExitCode}." : error.Trim());
            }

            return new ClaudeCodeAvailability(executable, true, output.Trim(), null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new ClaudeCodeAvailability(executable, false, null, exception.Message);
        }
    }

    /// <summary>Starts one Claude Code run and returns while it runs in the background.</summary>
    /// <param name="request">The prompt, workspace and options of the run.</param>
    /// <param name="cancellationToken">Cancels starting the run.</param>
    /// <returns>The handle that streams updates and reports the result.</returns>
    public static Task<ClaudeCodeRun> StartAsync(
        ClaudeCodeRunRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.WorkingDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Executable);
        cancellationToken.ThrowIfCancellationRequested();

        var options = new ClaudeCodeAgentOptions
        {
            Executable = request.Executable,
            Arguments = request.AdditionalArguments,
            Environment = request.Environment,
            Model = request.Model,
            PermissionMode = request.PermissionMode,
            SystemPrompt = request.SystemPrompt,
            AppendSystemPrompt = request.AppendSystemPrompt,
            AdditionalDirectories = request.AdditionalDirectories,
            AllowedTools = request.AllowedTools,
            DisallowedTools = request.DisallowedTools,
            MaxTurns = request.MaxTurns,
            IncludePartialMessages = request.IncludePartialMessages,
            StrictMcpConfig = request.StrictMcpConfig,
            StandardErrorReceived = request.OnStderr,
        };

        var parameters = new ClaudeCodeSessionParameters
        {
            SessionId = Guid.NewGuid().ToString(),
            WorkingDirectory = request.WorkingDirectory,
            Model = request.Model,
            PermissionMode = request.PermissionMode,
            McpServers = ConvertMcpServers(request.McpServers),
            AdditionalDirectories = [],
        };

        var runReady = new TaskCompletionSource<ClaudeCodeRun>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var process = ClaudeCodeCliProcess.Start(
            options,
            parameters,
            async (message, token) =>
            {
                var run = await runReady.Task.WaitAsync(token).ConfigureAwait(false);
                await run.HandleMessageAsync(message, token).ConfigureAwait(false);
            });

        var run = new ClaudeCodeRun(process, request);
        runReady.SetResult(run);
        run.Start();
        return Task.FromResult(run);
    }

    private static AcpMcpServer[] ConvertMcpServers(
        IReadOnlyList<ClaudeCodeMcpServer> servers) =>
        servers.Select(server => new AcpMcpServer
        {
            Name = server.Name,
            Type = server.Type,
            Command = server.Command,
            Args = server.Args,
            Environment = server.Environment,
            Url = server.Url,
            Headers = server.Headers?
                .Select(header => new AcpHttpHeader { Name = header.Name, Value = header.Value })
                .ToArray(),
        }).ToArray();
}

/// <summary>One running Claude Code process.</summary>
public sealed class ClaudeCodeRun : IAsyncDisposable, IDisposable
{
    private readonly ClaudeCodeCliProcess _process;
    private readonly ClaudeCodeRunRequest _request;
    private readonly Channel<ClaudeCodeUpdate> _updates = Channel.CreateUnbounded<ClaudeCodeUpdate>(
        new UnboundedChannelOptions
        {
            SingleReader = false,
            SingleWriter = false,
        });
    private readonly TaskCompletionSource<ClaudeCodeRunResult> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _cancelled;
    private int _disposed;

    internal ClaudeCodeRun(ClaudeCodeCliProcess process, ClaudeCodeRunRequest request)
    {
        _process = process;
        _request = request;
    }

    /// <summary>The session identifier passed to Claude Code.</summary>
    public string SessionId => _process.SessionId;

    /// <summary>The updates the run streams, in order.</summary>
    public ChannelReader<ClaudeCodeUpdate> Updates => _updates.Reader;

    /// <summary>Completes when the run ends.</summary>
    public Task<ClaudeCodeRunResult> Completion => _completion.Task;

    /// <summary>Asks Claude Code to stop the current turn.</summary>
    public async ValueTask CancelAsync()
    {
        Interlocked.Exchange(ref _cancelled, 1);
        await _process.InterruptAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _process.DisposeAsync().ConfigureAwait(false);
        _updates.Writer.TryComplete();
        _completion.TrySetResult(CreateResult(null, null));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
        GC.SuppressFinalize(this);
    }

    internal void Start() => _ = PumpAsync();

    internal async ValueTask HandleMessageAsync(
        JsonElement message,
        CancellationToken cancellationToken)
    {
        if (ClaudeCodeProtocol.TryGetTextDelta(message, out var text))
        {
            if (text.Length > 0)
            {
                _updates.Writer.TryWrite(new ClaudeCodeTextUpdate(text));
            }

            return;
        }

        if (ClaudeCodeProtocol.TryGetThinkingDelta(message, out var thinking))
        {
            if (thinking.Length > 0)
            {
                _updates.Writer.TryWrite(new ClaudeCodeThinkingUpdate(thinking));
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
            _completion.TrySetResult(CreateResult(result.StopReason, result.IsError ? result.Text : null, result));
            return;
        }

        if (ClaudeCodeProtocol.IsType(message, "control_request")
            && ClaudeCodeProtocol.TryGetString(message, "request_id", out var requestId))
        {
            await _process.SendControlErrorAsync(
                requestId,
                "This control request is not supported by the Capastrum runner.",
                cancellationToken).ConfigureAwait(false);

            return;
        }

        foreach (var toolUse in ClaudeCodeProtocol.EnumerateToolUses(message))
        {
            _updates.Writer.TryWrite(new ClaudeCodeToolCallUpdate(
                toolUse.ToolUseId,
                toolUse.Name,
                ClaudeCodeToolMapper.GetTitle(toolUse.Name, toolUse.Input),
                toolUse.Input.ValueKind == JsonValueKind.Undefined ? null : toolUse.Input));
        }

        foreach (var toolResult in ClaudeCodeProtocol.EnumerateToolResults(message))
        {
            _updates.Writer.TryWrite(new ClaudeCodeToolResultUpdate(
                toolResult.ToolUseId,
                toolResult.IsError,
                ReadText(toolResult.Content)));
        }
    }

    private async Task PumpAsync()
    {
        try
        {
            await _process.SendUserMessageAsync(_request.Prompt).ConfigureAwait(false);

            var finished = await Task.WhenAny(_completion.Task, _process.Completion)
                .ConfigureAwait(false);

            if (ReferenceEquals(finished, _process.Completion) && !_completion.Task.IsCompleted)
            {
                _completion.TrySetResult(Volatile.Read(ref _cancelled) != 0
                    ? CreateResult("cancelled", null)
                    : CreateResult(
                        null,
                        null,
                        error: "The Claude Code process stopped before the run completed."));
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _updates.Writer.TryWrite(new ClaudeCodeErrorUpdate(exception.Message));
            _completion.TrySetResult(CreateResult(null, null, error: exception.Message));
        }
        finally
        {
            _updates.Writer.TryComplete();
        }
    }

    private async ValueTask HandlePermissionAsync(
        ClaudePermissionRequest permission,
        CancellationToken cancellationToken)
    {
        var allowed = false;

        if (_request.OnPermission is { } callback)
        {
            var request = new ClaudeCodePermissionRequest(
                permission.ToolName,
                permission.ToolUseId,
                permission.Input,
                permission.Description,
                permission.PermissionSuggestions);

            try
            {
                allowed = await callback(request, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                allowed = false;
            }
        }

        var response = new ClaudeCodePermissionResponse
        {
            Behavior = allowed ? "allow" : "deny",
            Message = allowed ? null : "The host denied the tool call.",
            UpdatedInput = allowed && permission.Input.ValueKind != JsonValueKind.Undefined
                ? permission.Input
                : null,
        };

        var payload = JsonSerializer.SerializeToElement(
            response,
            ClaudeCodeJsonContext.Default.ClaudeCodePermissionResponse);

        await _process.SendControlResponseAsync(permission.RequestId, payload, cancellationToken)
            .ConfigureAwait(false);
    }

    private ClaudeCodeRunResult CreateResult(
        string? stopReason,
        string? errorText,
        ClaudeResult? result = null,
        string? error = null)
    {
        if (result is not null)
        {
            return new ClaudeCodeRunResult(
                _process.SessionId,
                !result.IsError
                    && Volatile.Read(ref _cancelled) == 0
                    && !string.Equals(result.StopReason, "cancelled", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(result.StopReason, "interrupted", StringComparison.OrdinalIgnoreCase),
                result.StopReason,
                result.Text,
                result.IsError ? result.Text ?? errorText : error);
        }

        return new ClaudeCodeRunResult(
            _process.SessionId,
            false,
            stopReason,
            null,
            error ?? errorText);
    }

    private static string? ReadText(JsonElement content)
    {
        return content.ValueKind switch
        {
            JsonValueKind.String => content.GetString(),
            JsonValueKind.Array => JoinTextBlocks(content),
            _ => null,
        };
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
}
