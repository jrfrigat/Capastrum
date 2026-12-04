using Capastrum.Acp.ClaudeCode;

await using var agent = new ClaudeCodeAgent(new ClaudeCodeAgentOptions());
await agent.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
