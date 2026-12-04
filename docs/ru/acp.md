# Capastrum - ACP

> [English ->](../en/acp.md) - [README](https://github.com/jrfrigat/Capastrum/blob/main/README.ru.md) - [Документация](../README.md)

---

## Обзор

| Пакет | Роль |
| :-- | :-- |
| `Capastrum.Acp.Protocol` | Контракты и source-generated сериализатор ACP v1 |
| `Capastrum.Acp` | Хост: запускает агента, обслуживает его запросы, применяет разрешения |
| `Capastrum.Acp.Server` | Агент: сессии, промпты, обновления, исходящие запросы |
| `Capastrum.Acp.ClaudeCode` | Мост: нативный агент Claude Code и помощник запуска native/npx |

ACP соединяет редактор или другой хост с агентом через stdio. Хост владеет процессом, рабочим пространством и границей безопасности; агент запрашивает разрешение перед запуском команды или записью файла. Capastrum реализует обе стороны на одних и тех же типизированных контрактах.

---

## Хост

```csharp
using Capastrum.Acp;
using Capastrum.Acp.ClaudeCode;

// Нативно: опубликованный ClaudeCodeAgentSample (или любой ACP-агент).
var options = ClaudeCodeLaunch.Native("/path/to/ClaudeCodeAgentSample", "/path/to/project");

// npx: адаптер @zed-industries/claude-code-acp.
// var options = ClaudeCodeLaunch.Npx("/path/to/project");

await using var agent = await AcpAgentClient.StartAsync(options);
```

`StartAsync` запускает процесс, подключается через stdio с разделением строк и выполняет `initialize`. Используйте `ConnectAsync` с готовым `IJsonRpcTransport` для тестов, пользовательских транспортов или уже запущенного агента.

`ClaudeCodeLaunch` только собирает `AcpClientOptions`; сам хост остаётся универсальным. `samples/AcpHostSample` принимает `--native <path>` или `--npx`, а `samples/ClaudeCodeAgentSample` - исполняемый нативный мост, который можно опубликовать self-contained.

## Запуск Claude Code без ACP

`ClaudeCodeRunner` запускает процесс Claude Code напрямую - без ACP-соединения и без исполняемого моста. Он проверяет CLI, запускает его в фоне и отдаёт нейтральные обновления:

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
    Prompt = "Найди устаревшие зависимости.",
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
    // ClaudeCodeTextUpdate, ClaudeCodeThinkingUpdate, обновления tool call/result.
}

var result = await run.Completion;
```

`StartAsync` возвращается сразу после старта процесса; промпт и вывод обрабатываются в фоне. `CancelAsync` прерывает ход. ACP-мост остаётся для хостов, говорящих по ACP.

### Жизненный цикл сессии

```csharp
var session = await agent.NewSessionAsync("/path/to/project");

var response = await agent.SendPromptAsync(
    session.SessionId,
    [new AcpTextContent { Text = "Find outdated dependencies." }]);

await agent.CloseSessionAsync(session.SessionId);
```

Хост также предоставляет `LoadSessionAsync`, `ResumeSessionAsync`, `ListSessionsAsync`, `DeleteSessionAsync`, `SetModeAsync` и `SetConfigOptionAsync`. `AuthenticateAsync` и `LogoutAsync` покрывают методы аутентификации, которые объявляет агент.

### Human-in-the-loop

`OnActionConfirm` вызывается для каждого `session/request_permission`:

```csharp
agent.OnActionConfirm((request, _) => ValueTask.FromResult(
    request.Command?.Contains("rm -rf", StringComparison.Ordinal) == true
        ? ConfirmationResult.Denied
        : ConfirmationResult.Allowed));
```

`AcpPermissionRequest` предоставляет сессию, вызов инструмента, его заголовок, имя, вид, сырой ввод и команду терминала, когда её удаётся извлечь. Верните один из результатов:

| Результат | Итог |
| :-- | :-- |
| `ConfirmationResult.Allowed` | Выбирает первую опцию `allow_once`; при её отсутствии возвращает `cancelled` |
| `ConfirmationResult.Denied` | Выбирает первую опцию `reject_once`; при её отсутствии возвращает `cancelled` |
| `ConfirmationResult.Selected(optionId)` | Выбирает указанную опцию |

Если обработчик не зарегистрирован, каждый запрос разрешения отклоняется. Разрешение никогда не выдаётся по умолчанию.

### Файловая система

```csharp
agent.OnReadTextFile((request, _) => ValueTask.FromResult(
    new AcpReadTextFileResponse { Content = File.ReadAllText(request.Path) }));

agent.OnWriteTextFile((request, _) =>
{
    File.WriteAllText(request.Path, request.Content);
    return ValueTask.FromResult(new AcpWriteTextFileResponse());
});
```

Без соответствующего обработчика агент получает ошибку JSON-RPC "метод не найден". Хост решает, какие пути допустимы; Capastrum не добавляет неявную песочницу.

### Терминалы

`AcpTerminalHost` запускает процессы, запрошенные агентом, буферизует их вывод до указанного предела и реализует `terminal/output`, `terminal/wait_for_exit`, `terminal/kill` и `terminal/release`. `AcpAgentClient` создаёт его по умолчанию и владеет его временем жизни. Собственный хост можно передать через `AcpClientOptions.TerminalHost`.

### Обновления и отмена

```csharp
agent.OnSessionUpdate(update => Console.WriteLine(update.Text));
```

Уведомления `session/update` вызывают `SessionUpdated`; `update.Text` возвращает текст обновлений с текстовыми фрагментами. `CancelAsync(sessionId)` отправляет `session/cancel`. Отмена токена, переданного в `SendPromptAsync`, делает то же самое, а агент должен ответить `stopReason=cancelled`.

---

## Нативный мост к Claude Code

`Capastrum.Acp.ClaudeCode` даёт нативного ACP-агента для Claude Code. `ClaudeCodeAgent` запускает локальный `claude` с `--print`, потоковым JSON на вход и выход, частичными сообщениями и `--permission-prompt-tool stdio`, транслирует его поток в ACP-обновления и отвечает на control-запросы CLI.

```csharp
using Capastrum.Acp.ClaudeCode;

await using var agent = new ClaudeCodeAgent(new ClaudeCodeAgentOptions
{
    Model = "sonnet",
    PermissionMode = "acceptEdits",
});

await agent.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
```

Мост преобразует текстовые и thinking-дельты в `agent_message_chunk` и `agent_thought_chunk`, вызовы инструментов и их результаты - в обновления tool call, `can_use_tool` - в `session/request_permission`, а отмену - в interrupt-запрос CLI. MCP-серверы из `session/new` передаются Claude Code через `--mcp-config`.

`ClaudeCodeAgentOptions` настраивает executable, модель, режим разрешений, системные промпты, дополнительные каталоги, разрешённые и запрещённые инструменты, максимум ходов, частичные сообщения и callback stderr.

Ограничения: `session/load` не воспроизводит историю, поэтому capability `loadSession` выключена; `session/resume` запускает Claude Code с `--resume`; аутентификация остаётся у CLI (`claude /login`); `session/close` останавливает процесс, но не удаляет историю Claude Code на диске.

`samples/ClaudeCodeAgentSample` - исполняемый нативный агент. Опубликуйте его self-contained и передайте путь в `ClaudeCodeLaunch.Native`; `samples/AcpHostSample --npx` использует npm-адаптер.

---

## Агент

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

`AgentInfo` и `PromptHandler` обязательны. Все остальные обработчики необязательны; запрос к ненастроенному методу возвращает ошибку JSON-RPC "метод не найден".

### Контекст промпта

`AcpPromptContext` - это представление хоста со стороны агента:

| Элемент | Назначение |
| :-- | :-- |
| `SendUpdateAsync` | Отправить уведомление `session/update` |
| `RequestPermissionAsync` | Попросить хост разрешить вызов инструмента |
| `ReadTextFileAsync` / `WriteTextFileAsync` | Доступ к рабочему пространству |
| `CreateTerminalAsync` / `GetTerminalOutputAsync` / `WaitForTerminalExitAsync` / `KillTerminalAsync` / `ReleaseTerminalAsync` | Запуск и управление терминалами |
| `ElicitAsync` | Запросить у пользователя структурированный ввод |

Ответ на запрос разрешения содержит выбранную хостом опцию или результат отмены. Агент обязан соблюдать его до выполнения вызова инструмента.

### Обработчики сессий

`AcpAgentServerOptions` предоставляет обработчики для `Authenticate`, `Logout`, `NewSession`, `LoadSession`, `ResumeSession`, `ListSessions`, `CloseSession`, `DeleteSession`, `SetMode`, `SetConfigOption` и `Prompt`. Состояние принадлежит вашему приложению; сервер маршрутизирует запросы и владеет протокольным соединением.

### Отмена

Сервер наблюдает `session/cancel`. Токен, переданный в `PromptHandler`, отменяется, когда хост отменяет ход. Обработчик, который не может остановиться немедленно, всё равно должен вернуть `AcpPromptResponse` с `StopReason = AcpStopReason.Cancelled`.

---

## Покрытие

Запросы:

`initialize`, `authenticate`, `logout`, `session/new`, `session/load`, `session/resume`, `session/list`, `session/close`, `session/delete`, `session/set_mode`, `session/set_config_option`, `session/prompt`, `session/request_permission`, `fs/read_text_file`, `fs/write_text_file`, `terminal/create`, `terminal/output`, `terminal/wait_for_exit`, `terminal/kill`, `terminal/release`, `elicitation/create`.

Уведомления:

`session/update`, `session/cancel`, `elicitation/complete`.

`rawInput`, `rawOutput`, схемы elicitation, варианты выбора и payload расширений остаются `JsonElement`.

---

## Безопасность

- Нет обработчика разрешений - значит, запрещено. Зарегистрируйте его до запуска сессии в недоверенном рабочем пространстве.
- Нативный мост к Claude Code сохраняет эту границу: каждый `can_use_tool` превращается в `session/request_permission`; неявного разрешения нет.
- Обработчики файлов явные. Отсутствующий обработчик - это ошибка, а не неограниченный доступ.
- Процессы терминалов работают с идентичностью хоста. Ограничьте рабочее пространство и проверяйте запросы разрешений перед одобрением.
- `ConfirmationResult.Allowed` соответствует `allow_once`; он не выдаёт разрешение на всю сессию или навсегда.

---

## Связанные руководства

- [Ядро JSON-RPC](json-rpc.md) - конверт, peer и транспорты
- [MCP](mcp.md) - инструменты, ресурсы и промпты
- [Архитектура](architecture.md) - граф пакетов и проектные решения
