// Usage:
//   dotnet run -- --npx
//   dotnet run -- --native <path-to-ClaudeCodeAgentSample[.exe]> [agent args...]
//   dotnet run -- <any-acp-agent-executable> [args...]

using Capastrum.Acp;
using Capastrum.Acp.ClaudeCode;
using Capastrum.Acp.Protocol;

var workspace = Directory.GetCurrentDirectory();

AcpClientOptions options;
if (args.Length == 0)
{
    options = ClaudeCodeLaunch.Npx(workspace);
}
else if (string.Equals(args[0], "--native", StringComparison.Ordinal))
{
    if (args.Length < 2)
    {
        Console.Error.WriteLine("Usage: AcpHostSample --native <path-to-agent> [args...]");
        return;
    }

    options = ClaudeCodeLaunch.Native(args[1], workspace, args[2..]);
}
else if (string.Equals(args[0], "--npx", StringComparison.Ordinal))
{
    options = ClaudeCodeLaunch.Npx(workspace);
}
else
{
    options = new AcpClientOptions
    {
        Executable = args[0],
        Arguments = args[1..],
        WorkspaceRoot = workspace,
    };
}

await using var agent = await AcpAgentClient.StartAsync(options);

agent.OnSessionUpdate(update => Console.WriteLine(update.Text));
agent.OnActionConfirm((permission, _) => ValueTask.FromResult(
    permission.Command?.Contains("rm -rf", StringComparison.Ordinal) == true
        ? ConfirmationResult.Denied
        : ConfirmationResult.Allowed));

var session = await agent.NewSessionAsync(workspace);
var response = await agent.SendPromptAsync(
    session.SessionId,
    new[] { new AcpTextContent { Text = "List the files in this workspace." } });

Console.WriteLine($"Stopped: {response.StopReason}");
