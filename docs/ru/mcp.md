# Capastrum - MCP

> [English ->](../en/mcp.md) - [README](https://github.com/jrfrigat/Capastrum/blob/main/README.ru.md) - [Документация](../README.md)

---

## Обзор

| Пакет | Роль |
| :-- | :-- |
| `Capastrum.Mcp.Protocol` | Контракты и source-generated сериализатор MCP 2026-07-28 |
| `Capastrum.Mcp` | Сервер: инструменты, ресурсы, промпты, completion, подписки, HTTP |
| `Capastrum.Mcp.AspNetCore` | ASP.NET Core-хост: DI, эндпоинт, контекст запроса, фильтры |
| `Capastrum.Mcp.Tooling` | Инструменты по атрибутам и source generator |
| `Capastrum.Mcp.Client` | Клиент: stdio, WebSocket, HTTP, разрешение MRTR |

Ядро протокола не хранит состояние. Каждый запрос несёт версию протокола и возможности клиента в `_meta`, серверы представляются через `server/discover`, а результаты объявляют свой вид полем `resultType`. Сервер можно разместить как процесс stdio, за HTTP-эндпоинтом или поверх любого дуплексного `IJsonRpcTransport`.

### Ревизии протокола

Один экземпляр сервера и один HTTP-эндпоинт обслуживают обе поддерживаемые ревизии:

| Ревизия | Рукопожатие | Запросы | HTTP |
| :-- | :-- | :-- | :-- |
| 2026-07-28 | `server/discover` | `_meta` несёт `protocolVersion` и возможности клиента | stateless POST с `Mcp-Method` |
| 2025-11-25 | `initialize`, затем `notifications/initialized` | без `_meta` | `Mcp-Session-Id` из ответа `initialize`; `DELETE` закрывает сессию |

`McpProtocol.SupportedVersions` перечисляет обе. Клиент 2025-11-25 договаривается в `initialize` и использует тот же реестр инструментов, ресурсов и промптов, что и клиент 2026-07-28, который представляется через `server/discover` и остаётся stateless. Неизвестная запрошенная версия получает в ответе `initialize` 2025-11-25. На stateless-пути отсутствие `Mcp-Method` или `_meta` - ошибка, поэтому запрос 2026-07-28 никогда не переходит молча в legacy-сессию.

---

## Сервер

```csharp
var server = new McpServer(new McpServerOptions
{
    Name = "Capastrum-Tools",
    Version = "1.0.0",
});
```

### Инструменты

```csharp
server.RegisterTool(
    "echo",
    "Echoes a value",
    (context, _) => ValueTask.FromResult<McpResult>(
        McpToolResult.Text(context.Arguments.GetProperty("value").GetString() ?? string.Empty)));
```

`RegisterTool` принимает полный `McpTool` с явными схемами входа и выхода либо имя, описание и обработчик со сгенерированной разрешающей схемой входа. `McpToolResult` создаёт текстовые, JSON-, ошибочные результаты и результаты с требованием ввода.

### Ресурсы и шаблоны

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

Точные ресурсы сопоставляются раньше шаблонов, а шаблоны проверяются в порядке регистрации.

### Промпты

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

Зарегистрируйте `SetCompletionHandler`, чтобы отвечать на `completion/complete` для аргументов промптов и шаблонов ресурсов.

### Контекст запроса

Обработчики инструментов получают `McpToolCallContext` с именем инструмента, `Arguments`, `Meta`, `InputResponses` и `RequestState`. `Meta` предоставляет токен прогресса, версию протокола и сведения о клиенте.

```csharp
await context.ReportProgressAsync(0.5, total: 1.0, message: "Halfway there");
await context.LogAsync(McpLoggingLevel.Info, "Indexing complete");
```

Обработчики ресурсов и промптов получают собственные типы контекста с теми же метаданными и состоянием MRTR.

### Запросы с несколькими кругами

Инструмент может запросить у клиента ввод вместо окончательного результата:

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

Результат несёт `resultType: "input_required"`, запросы ввода и непрозрачный `requestState`. Клиент разрешает ввод и повторяет вызов с `inputResponses` и тем же состоянием; обработчик читает и то и другое из своего контекста. Поддерживаются sampling, roots и elicitation.

### Подписки

```csharp
await server.NotifyToolsChangedAsync();
await server.NotifyResourcesChangedAsync();
await server.NotifyPromptsChangedAsync();
await server.NotifyResourceUpdatedAsync("file:///readme.txt");
```

Уведомления доставляются только тем потокам `subscriptions/listen`, чьи фильтры соответствуют изменению. Приняв подписку, сервер отправляет `notifications/subscriptions/acknowledged`.

### HTTP

`HandleHttpRequestAsync` принимает транспортно-нейтральный `McpHttpRequest` и возвращает `McpHttpResponse`:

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

Перед диспетчеризацией сервер проверяет `Mcp-Method` и `Mcp-Name`. Ответ подходит для эндпоинта ASP.NET Core или любого HTTP-хоста. Долгоживущим подпискам нужен потоковый адаптер сверху; `HandleHttpRequestAsync` обслуживает одиночные обмены запрос-ответ.

### ASP.NET Core-хостинг

`Capastrum.Mcp.AspNetCore` регистрирует сервер в контейнере приложения и монтирует его одним stateless-эндпоинтом:

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services
    .AddCapastrumMcpServer(new McpServerOptions { Name = "MyServer", Version = "1.0.0" })
    .AddTool("echo", "Echoes a value", handler);

var app = builder.Build();
app.MapCapastrumMcp("/mcp");
await app.RunAsync();
```

`McpRequestContextAccessor.CurrentContext` даёт обработчику инструмента `HttpContext`, route-значения и аутентифицированного `User`. `AddToolCallFilter<TFilter>()` добавляет фильтр вокруг вызова инструмента; фильтр по умолчанию `McpExceptionToolCallFilter` превращает необработанное исключение в MCP-ошибку.

Путь 2026-07-28 stateless: POST несёт один JSON-RPC запрос или уведомление (202), остальные методы получают 405, подписки и стриминг недоступны. Тот же эндпоинт принимает `initialize` 2025-11-25 без `Mcp-Method`; ответ несёт `Mcp-Session-Id`, и последующие запросы используют этот заголовок, пока `DELETE` не закроет сессию. `samples/McpAotHost` показывает Native AOT-хост с `JsonSerializerIsReflectionEnabledByDefault=false`.

### Инструменты по атрибутам

`Capastrum.Mcp.Tooling` регистрирует инструменты по аннотированным методам во время сборки. Пакет содержит incremental source generator, поэтому обработчики и JSON-схемы попадают в приложение без рефлексии:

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

Параметры могут быть `string`, `bool`, `int`, `long`, `double`, `decimal`, `Guid`, `DateTime`, `JsonElement`, перечислением или nullable-формой этих типов. `CancellationToken` и `McpRequestContext` внедряются и не попадают в схему. Методы могут возвращать `void`, `McpResult`, `string`, `JsonElement` или скалярный тип напрямую либо через `Task`/`ValueTask`; неподдерживаемые типы останавливают сборку диагностикой `CAPMCP`.

Экземпляры классов инструментов регистрируются как scoped-сервисы, поэтому работает внедрение через конструктор. Аргументы проверяются по сгенерированной схеме: отсутствие обязательного аргумента или неизвестное значение перечисления возвращает MCP-ошибку. `Name` по умолчанию равно имени метода, `Title` - имени метода, а `Description` задаётся атрибутом или через `System.ComponentModel.DescriptionAttribute`. Генератор создаёт `AddGeneratedMcpTools()` в пространстве имён `Capastrum.Mcp.Tooling`.

---

## Клиент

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

У `ConnectAsync` три точки входа:

| Параметры | Транспорт |
| :-- | :-- |
| `StdioMcpClientOptions` | Запускает дочерний процесс и использует stdio с разделением строк |
| `HttpMcpClientOptions` | Отправляет POST на HTTP-эндпоинт и добавляет заголовки `Mcp-Method` / `Mcp-Name` |
| `IJsonRpcTransport` + `McpClientOptions` | Любой пользовательский или уже подключённый транспорт, включая `WebSocketJsonTransport` |

При подключении клиент выполняет `server/discover` и сохраняет `ServerInfo`, `Capabilities` и `SupportedVersions`. Транспорт, которому нужен поток после рукопожатия, реализует `IStartableJsonRpcTransport`; клиент вызывает `StartAsync` после discovery.

### Streamable HTTP

`HttpMcpClientOptions.Mode = McpHttpTransportMode.Streamable` переключает HTTP-подключение с одиночного POST/JSON на Streamable HTTP. Он отправляет `Accept: application/json, text/event-stream`, `MCP-Protocol-Version`, полученный `Mcp-Session-Id`, bearer-токен и пользовательские заголовки, принимает JSON или SSE, а после совпавшего ответа продолжает читать SSE, чтобы не терять последующие уведомления. `EnableStandaloneGet` открывает один GET-поток после `server/discover` и по умолчанию выключен. `RequestTimeout` ограничивает только получение заголовков ответа; оставьте null для неограниченного потока и задайте `HttpClient.Timeout = Timeout.InfiniteTimeSpan` для долгих соединений.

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

Это форма stdio-to-HTTP прокси: подключиться streamable-транспортом и перекладывать JSON-RPC сообщения между HTTP-peer и stdio-peer. Stateless-режим остаётся по умолчанию.

### Операции

| Метод | Назначение |
| :-- | :-- |
| `DiscoverAsync` | Повторно прочитать сведения о сервере |
| `ListToolsAsync` / `CallToolAsync` | Инструменты |
| `ListResourcesAsync` / `ReadResourceAsync` / `ListResourceTemplatesAsync` | Ресурсы |
| `ListPromptsAsync` / `GetPromptAsync` | Промпты |
| `CompleteAsync` | Завершение аргументов |
| `ListenAsync` | Открыть поток подписки |

### Обработчики MRTR

Задайте `SamplingHandler`, `RootsHandler` и `ElicitationHandler` в параметрах клиента. Когда инструмент возвращает `input_required`, клиент вызывает подходящий обработчик, собирает ответы под их идентификаторами и повторяет исходный вызов с `inputResponses` и `requestState`. Цикл продолжается, пока инструмент не вернёт окончательный результат или у клиента не окажется обработчика для запрошенного ввода.

### Уведомления

`NotificationReceived` предоставляет каждое необработанное уведомление. Для типовых случаев есть типизированные события:

- `ToolsListChanged`
- `ResourcesListChanged`
- `PromptsListChanged`
- `ResourceUpdated`
- `StandardErrorReceived` для дочернего процесса stdio

---

## Покрытие

Запросы:

`server/discover`, `tools/list`, `tools/call`, `resources/list`, `resources/read`, `resources/templates/list`, `prompts/list`, `prompts/get`, `completion/complete`, `subscriptions/listen`, `sampling/createMessage`, `roots/list`, `elicitation/create`.

Уведомления:

`notifications/cancelled`, `notifications/progress`, `notifications/message`, `notifications/tools/list_changed`, `notifications/resources/list_changed`, `notifications/resources/updated`, `notifications/prompts/list_changed`, `notifications/subscriptions/acknowledged`.

`arguments`, JSON-схемы, структурированное содержимое и схемы elicitation остаются `JsonElement`, потому что их форму определяет приложение.

---

## Связанные руководства

- [Ядро JSON-RPC](json-rpc.md) - конверт, peer и транспорты
- [ACP](acp.md) - сторона хоста и агента
- [Архитектура](architecture.md) - граф пакетов и проектные решения
