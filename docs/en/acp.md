# Capastrum - ACP

> [Русская версия ->](../ru/acp.md) - [README](https://github.com/jrfrigat/Capastrum/blob/main/README.md) - [Documentation](../README.md)

---

## Overview

| Package | Role |
| :-- | :-- |
| `Capastrum.Acp.Protocol` | ACP v1 contracts and source-generated serializer |
| `Capastrum.Acp` | Host: launches an agent, serves its requests, enforces permissions |
| `Capastrum.Acp.Server` | Agent: sessions, prompts, updates, outbound requests |
| `Capastrum.Acp.ClaudeCode` | Bridge: native Claude Code agent and native/npx launch helper |

ACP connects an editor or another host to an agent over stdio. The host owns the process, the workspace and the security boundary; the agent asks for permission before it runs a command or writes a file. Capastrum implements both sides with the same typed contracts.

---

## Host

```csharp
using Capastrum.Acp;
using Capastrum.Acp.ClaudeCode;

// Native: a published ClaudeCodeAgentSample (or any ACP agent executable).
var options = ClaudeCodeLaunch.Native("/path/to/ClaudeCodeAgentSample", "/path/to/project");

// npx: the @zed-industries/claude-code-acp adapter.
// var options = ClaudeCodeLaunch.Npx("/path/to/project");

await using var agent = await AcpAgentClient.StartAsync(options);
```

`StartAsync` launches the process, connects over newline-delimited stdio and performs `initialize`. Use `ConnectAsync` with an existing `IJsonRpcTransport` for tests, custom transports or an agent that is already running.

`ClaudeCodeLaunch` only builds `AcpClientOptions`; the host stays protocol-generic. `samples/AcpHostSample` accepts `--native <path>` or `--npx`, and `samples/ClaudeCodeAgentSample` is the native bridge executable and can be published self-contained.

## Running Claude Code without ACP

`ClaudeCodeRunner` starts a Claude Code process directly - no ACP connection and no bridge executable. It probes the CLI, launches it in the background and streams neutral updates:

```csharp
using Capastrum.Acp.ClaudeCode;

var availability = await ClaudeCodeRunner.ProbeAsync("claude");
if (!availability.Available)
{
    Console.Error.WriteLine(availability.Error);
    return;
}

await using var run = await ClaudeCodeRunner.StartAsync(new ClaudeCodeRunRequest
{
    Prompt = "Find outdated dependencies.",
    WorkingDirectory = "/path/to/project",
    Environment = new Dictionary<string, string> { ["ANTHROPIC_MODEL"] = "..." },
    McpServers =
    [
        new ClaudeCodeMcpServer
        {
            Name = "host",
            Type = "http",
            Url = "http://127.0.0.1:24560/mcp",
        },
    ],
    OnPermission = (request, cancellationToken) => ValueTask.FromResult(true),
});

await foreach (var update in run.Updates.ReadAllAsync())
{
    // ClaudeCodeTextUpdate, ClaudeCodeThinkingUpdate, tool call/result updates.
}

var result = await run.Completion;
```

`StartAsync` returns as soon as the process starts; the prompt and the output are handled in the background. `CancelAsync` interrupts the turn. The ACP bridge remains available for hosts that speak ACP.

### Session lifecycle

```csharp
var session = await agent.NewSessionAsync("/path/to/project");

var response = await agent.SendPromptAsync(
    session.SessionId,
    [new AcpTextContent { Text = "Find outdated dependencies." }]);

await agent.CloseSessionAsync(session.SessionId);
```

The host also exposes `LoadSessionAsync`, `ResumeSessionAsync`, `ListSessionsAsync`, `DeleteSessionAsync`, `SetModeAsync` and `SetConfigOptionAsync`. `AuthenticateAsync` and `LogoutAsync` cover the authentication methods the agent advertises.

### Human-in-the-loop

`OnActionConfirm` is called for every `session/request_permission`:

```csharp
agent.OnActionConfirm((request, _) => ValueTask.FromResult(
    request.Command?.Contains("rm -rf", StringComparison.Ordinal) == true
        ? ConfirmationResult.Denied
        : ConfirmationResult.Allowed));
```

`AcpPermissionRequest` exposes the session, the tool call, its title, name, kind, raw input and the terminal command when one can be extracted. Return one of:

| Result | Outcome |
| :-- | :-- |
| `ConfirmationResult.Allowed` | Selects the first `allow_once` option; falls back to `cancelled` if none exists |
| `ConfirmationResult.Denied` | Selects the first `reject_once` option; falls back to `cancelled` if none exists |
| `ConfirmationResult.Selected(optionId)` | Selects that exact option |

If no handler is registered, every permission request is denied. An allow decision is never the default.

### File system

```csharp
agent.OnReadTextFile((request, _) => ValueTask.FromResult(
    new AcpReadTextFileResponse { Content = File.ReadAllText(request.Path) }));

agent.OnWriteTextFile((request, _) =>
{
    File.WriteAllText(request.Path, request.Content);
    return ValueTask.FromResult(new AcpWriteTextFileResponse());
});
```

Without the matching handler, the agent receives a JSON-RPC method-not-found error. The host decides which paths are legal; Capastrum does not add an implicit sandbox.

### Terminals

`AcpTerminalHost` starts processes requested by the agent, buffers their output up to the requested limit and implements `terminal/output`, `terminal/wait_for_exit`, `terminal/kill` and `terminal/release`. `AcpAgentClient` creates one by default and owns its lifetime. A custom host can be supplied through `AcpClientOptions.TerminalHost`.

### Updates and cancellation

```csharp
agent.OnSessionUpdate(update => Console.WriteLine(update.Text));
```

`session/update` notifications raise `SessionUpdated`; `update.Text` returns the text of content-chunk updates. `CancelAsync(sessionId)` sends `session/cancel`. Cancelling the token passed to `SendPromptAsync` does the same, and the agent is expected to answer with `stopReason=cancelled`.

---

## Native Claude Code bridge

`Capastrum.Acp.ClaudeCode` provides a native ACP agent for Claude Code. `ClaudeCodeAgent` launches the local `claude` executable with `--print`, stream-json input and output, partial messages and `--permission-prompt-tool stdio`, then translates the CLI stream into ACP updates and answers its control requests.

```csharp
using Capastrum.Acp.ClaudeCode;

await using var agent = new ClaudeCodeAgent(new ClaudeCodeAgentOptions
{
    Model = "sonnet",
    PermissionMode = "acceptEdits",
});

await agent.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
```

The bridge maps text and thinking deltas to `agent_message_chunk` and `agent_thought_chunk`, tool calls and results to tool call updates, `can_use_tool` to `session/request_permission`, and cancellation to the CLI interrupt request. MCP servers from `session/new` are passed to Claude Code through `--mcp-config`.

`ClaudeCodeAgentOptions` configures the executable, model, permission mode, system prompts, additional directories, allowed and disallowed tools, max turns, partial messages and the stderr callback.

Limitations: `session/load` does not replay history, so the `loadSession` capability is off; `session/resume` starts Claude Code with `--resume`; authentication belongs to the Claude Code CLI (`claude /login`); `session/close` stops the process but does not delete Claude Code history on disk.

`samples/ClaudeCodeAgentSample` is the native agent executable. Publish it self-contained and pass its path to `ClaudeCodeLaunch.Native`; `samples/AcpHostSample --npx` uses the npm adapter instead.

---

## Agent

```csharp
var server = new AcpAgentServer(new AcpAgentServerOptions
{
    AgentInfo = new AcpImplementation { Name = "MyAgent", Version = "1.0.0" },
    NewSessionHandler = (_, _) => ValueTask.FromResult(new AcpNewSessionResponse
    {
        SessionId = Guid.NewGuid().ToString("N"),
    }),
    PromptHandler = async (context, cancellationToken) =>
    {
        await context.SendUpdateAsync(
            new AcpAgentMessageChunk
            {
                Content = new AcpTextContent { Text = "Hello from C#." },
            },
            cancellationToken);

        return new AcpPromptResponse { StopReason = AcpStopReason.EndTurn };
    },
});

await server.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
```

`AgentInfo` and `PromptHandler` are required. Every other handler is optional; a request for an unconfigured method returns JSON-RPC method-not-found.

### Prompt context

`AcpPromptContext` is the agent's view of the host:

| Member | Purpose |
| :-- | :-- |
| `SendUpdateAsync` | Stream a `session/update` notification |
| `RequestPermissionAsync` | Ask the host to authorize a tool call |
| `ReadTextFileAsync` / `WriteTextFileAsync` | Access the workspace |
| `CreateTerminalAsync` / `GetTerminalOutputAsync` / `WaitForTerminalExitAsync` / `KillTerminalAsync` / `ReleaseTerminalAsync` | Run and manage terminals |
| `ElicitAsync` | Ask the user for structured input |

The permission response contains the host's selected option or a cancellation outcome. The agent must honour it before executing the tool call.

### Session handlers

`AcpAgentServerOptions` provides handlers for `Authenticate`, `Logout`, `NewSession`, `LoadSession`, `ResumeSession`, `ListSessions`, `CloseSession`, `DeleteSession`, `SetMode`, `SetConfigOption` and `Prompt`. State belongs to your application; the server routes requests and owns the protocol connection.

### Cancellation

The server observes `session/cancel`. The cancellation token passed to `PromptHandler` is cancelled when the host cancels the turn. A handler that cannot stop immediately should still return `AcpPromptResponse` with `StopReason = AcpStopReason.Cancelled`.

---

## Coverage

Requests:

`initialize`, `authenticate`, `logout`, `session/new`, `session/load`, `session/resume`, `session/list`, `session/close`, `session/delete`, `session/set_mode`, `session/set_config_option`, `session/prompt`, `session/request_permission`, `fs/read_text_file`, `fs/write_text_file`, `terminal/create`, `terminal/output`, `terminal/wait_for_exit`, `terminal/kill`, `terminal/release`, `elicitation/create`.

Notifications:

`session/update`, `session/cancel`, `elicitation/complete`.

`rawInput`, `rawOutput`, elicitation schemas, select options and extension payloads remain `JsonElement`.

---

## Security notes

- No permission handler means deny. Register one before starting a session in an untrusted workspace.
- The native Claude Code bridge keeps that boundary: every `can_use_tool` becomes `session/request_permission`; an allow decision is never implicit.
- File handlers are explicit. A missing handler is an error, not unrestricted access.
- Terminal processes run with the host's identity. Restrict the workspace and inspect permission requests before allowing them.
- `ConfirmationResult.Allowed` maps to `allow_once`; it does not grant a session-wide or permanent permission.

---

## Related guides

- [JSON-RPC core](json-rpc.md) - envelope, peer and transports
- [MCP](mcp.md) - tools, resources and prompts
- [Architecture](architecture.md) - package graph and design decisions
