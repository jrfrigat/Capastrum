using System.Collections.Concurrent;
using System.Text.Json;
using Capastrum.Acp.Protocol;
using Capastrum.Acp.Server;

namespace Capastrum.Acp.ClaudeCode;

/// <summary>
/// A native ACP agent that drives a local Claude Code process.
/// </summary>
public sealed class ClaudeCodeAgent : IAsyncDisposable, IDisposable
{
    private readonly ClaudeCodeAgentOptions _options;
    private readonly ConcurrentDictionary<string, ClaudeCodeSession> _sessions =
        new(StringComparer.Ordinal);
    private readonly AcpAgentServer _server;
    private int _disposed;

    /// <summary>Creates an agent with the given options.</summary>
    /// <param name="options">The agent options; defaults are used when null.</param>
    public ClaudeCodeAgent(ClaudeCodeAgentOptions? options = null)
    {
        _options = options ?? new ClaudeCodeAgentOptions();

        _server = new AcpAgentServer(new AcpAgentServerOptions
        {
            AgentInfo = new AcpImplementation
            {
                Name = "Capastrum.Acp.ClaudeCode",
                Version = "1.0.0",
            },
            AgentCapabilities = new AcpAgentCapabilities
            {
                // Session replay is not implemented yet; session/resume still works
                // by launching Claude Code with --resume.
                LoadSession = false,
                PromptCapabilities = new AcpPromptCapabilities
                {
                    Image = true,
                    EmbeddedContext = true,
                },
                McpCapabilities = new AcpMcpCapabilities
                {
                    Http = true,
                    Sse = true,
                },
            },
            NewSessionHandler = HandleNewSessionAsync,
            LoadSessionHandler = HandleLoadSessionAsync,
            ResumeSessionHandler = HandleResumeSessionAsync,
            PromptHandler = HandlePromptAsync,
            CloseSessionHandler = HandleCloseSessionAsync,
            DeleteSessionHandler = HandleDeleteSessionAsync,
            SetModeHandler = HandleSetModeAsync,
            SetConfigOptionHandler = HandleSetConfigOptionAsync,
            AuthenticateHandler = HandleAuthenticateAsync,
        });
    }

    /// <summary>
    /// Serves ACP over the given streams until the input closes or the token is cancelled.
    /// </summary>
    public async Task RunAsync(
        Stream input,
        Stream output,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        try
        {
            await _server.RunAsync(input, output, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await DisposeSessionsAsync().ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await DisposeSessionsAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
        GC.SuppressFinalize(this);
    }

    private async ValueTask<AcpNewSessionResponse> HandleNewSessionAsync(
        AcpNewSessionRequest request,
        CancellationToken cancellationToken)
    {
        var sessionId = Guid.NewGuid().ToString();
        var session = await StartSessionAsync(
            new ClaudeCodeSessionParameters
            {
                SessionId = sessionId,
                WorkingDirectory = request.Cwd,
                Model = _options.Model,
                PermissionMode = _options.PermissionMode,
                McpServers = request.McpServers,
                AdditionalDirectories = request.AdditionalDirectories ?? [],
            },
            cancellationToken).ConfigureAwait(false);

        return new AcpNewSessionResponse
        {
            SessionId = sessionId,
            Modes = CreateModes(session.CurrentMode),
        };
    }

    private async ValueTask<AcpLoadSessionResponse> HandleLoadSessionAsync(
        AcpLoadSessionRequest request,
        CancellationToken cancellationToken)
    {
        var session = await StartSessionAsync(
            new ClaudeCodeSessionParameters
            {
                SessionId = request.SessionId,
                WorkingDirectory = request.Cwd,
                Model = _options.Model,
                PermissionMode = _options.PermissionMode,
                Resume = true,
                McpServers = request.McpServers,
                AdditionalDirectories = request.AdditionalDirectories ?? [],
            },
            cancellationToken).ConfigureAwait(false);

        return new AcpLoadSessionResponse { Modes = CreateModes(session.CurrentMode) };
    }

    private async ValueTask<AcpResumeSessionResponse> HandleResumeSessionAsync(
        AcpResumeSessionRequest request,
        CancellationToken cancellationToken)
    {
        var session = await StartSessionAsync(
            new ClaudeCodeSessionParameters
            {
                SessionId = request.SessionId,
                WorkingDirectory = request.Cwd,
                Model = _options.Model,
                PermissionMode = _options.PermissionMode,
                Resume = true,
                McpServers = request.McpServers ?? [],
                AdditionalDirectories = request.AdditionalDirectories ?? [],
            },
            cancellationToken).ConfigureAwait(false);

        return new AcpResumeSessionResponse { Modes = CreateModes(session.CurrentMode) };
    }

    private async ValueTask<AcpPromptResponse> HandlePromptAsync(
        AcpPromptContext context,
        CancellationToken cancellationToken)
    {
        var session = GetSession(context.SessionId);
        return await session.PromptAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<AcpCloseSessionResponse> HandleCloseSessionAsync(
        AcpCloseSessionRequest request,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        await RemoveSessionAsync(request.SessionId).ConfigureAwait(false);
        return new AcpCloseSessionResponse();
    }

    private async ValueTask<AcpDeleteSessionResponse> HandleDeleteSessionAsync(
        AcpDeleteSessionRequest request,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        await RemoveSessionAsync(request.SessionId).ConfigureAwait(false);
        return new AcpDeleteSessionResponse();
    }

    private async ValueTask<AcpSetSessionModeResponse> HandleSetModeAsync(
        AcpSetSessionModeRequest request,
        CancellationToken cancellationToken)
    {
        var session = GetSession(request.SessionId);
        await session.SetModeAsync(request.ModeId, cancellationToken).ConfigureAwait(false);
        return new AcpSetSessionModeResponse();
    }

    private async ValueTask<AcpSetSessionConfigOptionResponse> HandleSetConfigOptionAsync(
        AcpSetSessionConfigOptionRequest request,
        CancellationToken cancellationToken)
    {
        if (string.Equals(request.ConfigId, "model", StringComparison.Ordinal)
            && request.Value is { ValueKind: JsonValueKind.String } value)
        {
            var session = GetSession(request.SessionId);
            await session.SetModelAsync(value.GetString()!, cancellationToken).ConfigureAwait(false);
        }

        return new AcpSetSessionConfigOptionResponse();
    }

    private static ValueTask<AcpAuthenticateResponse> HandleAuthenticateAsync(
        AcpAuthenticateRequest request,
        CancellationToken cancellationToken)
    {
        _ = request;
        _ = cancellationToken;
        return ValueTask.FromResult(new AcpAuthenticateResponse());
    }

    private async ValueTask<ClaudeCodeSession> StartSessionAsync(
        ClaudeCodeSessionParameters parameters,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken;

        if (_sessions.TryRemove(parameters.SessionId, out var existing))
        {
            await existing.DisposeAsync().ConfigureAwait(false);
        }

        var session = ClaudeCodeSession.Start(_options, parameters);
        _sessions[parameters.SessionId] = session;
        return session;
    }

    private async ValueTask RemoveSessionAsync(string sessionId)
    {
        if (_sessions.TryRemove(sessionId, out var session))
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask DisposeSessionsAsync()
    {
        foreach (var session in _sessions.Values)
        {
            await session.DisposeAsync().ConfigureAwait(false);
        }

        _sessions.Clear();
    }

    private ClaudeCodeSession GetSession(string sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);

        return _sessions.TryGetValue(sessionId, out var session)
            ? session
            : throw new InvalidOperationException($"Unknown ACP session '{sessionId}'.");
    }

    private static AcpSessionModeState CreateModes(string currentModeId) => new()
    {
        CurrentModeId = currentModeId,
        AvailableModes =
        [
            new AcpSessionMode { Id = "default", Name = "Default" },
            new AcpSessionMode { Id = "acceptEdits", Name = "Accept edits" },
            new AcpSessionMode { Id = "plan", Name = "Plan" },
        ],
    };
}
