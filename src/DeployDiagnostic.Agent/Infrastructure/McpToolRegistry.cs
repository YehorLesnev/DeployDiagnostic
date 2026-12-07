using System.Text.RegularExpressions;
using DeployDiagnostic.Agent.UI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol.Client;

namespace DeployDiagnostic.Agent.Infrastructure;

public sealed partial class McpToolRegistry : IAsyncDisposable
{
    private readonly List<McpClient> _clients = [];
    public IReadOnlyDictionary<string, AIFunction> Tools { get; private set; } =
        new Dictionary<string, AIFunction>(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"\$\{(\w+)\}")]
    private static partial Regex PlaceholderRegex();

    public static async Task<McpToolRegistry> ConnectAsync(
        IEnumerable<McpServerConfig> servers,
        IEnumerable<string> allowedTools,
        IConfiguration configRoot,
        string repoRoot,
        IUserInterface ui)
    {
        var registry = new McpToolRegistry();
        var discovered = new Dictionary<string, AIFunction>(StringComparer.OrdinalIgnoreCase);
        var allowSet = allowedTools.ToHashSet(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var server in servers)
            {
                var transport = CreateTransport(server, configRoot, repoRoot);
                var client = await McpClient.CreateAsync(transport);
                registry._clients.Add(client);

                var tools = await client.ListToolsAsync();
                foreach (var tool in tools)
                    discovered[tool.Name] = tool;

                ui.WriteInfo($"[MCP] Connected to {server.Name} ({tools.Count} tools).");
            }

            registry.Tools = discovered
                .Where(kv => allowSet.Contains(kv.Key))
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

            ui.WriteInfo($"[MCP] Active tools after filtering: {registry.Tools.Count}");
            return registry;
        }
        catch
        {
            await registry.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var client in _clients)
            await client.DisposeAsync();
    }

    private static IClientTransport CreateTransport(McpServerConfig server, IConfiguration config, string repoRoot) =>
        server.Transport.Equals("http", StringComparison.OrdinalIgnoreCase)
            ? new HttpClientTransport(new HttpClientTransportOptions
            {
                Name = server.Name,
                Endpoint = new Uri(server.Endpoint ?? throw new InvalidOperationException($"Missing Endpoint for {server.Name}")),
                AdditionalHeaders = ResolvePlaceholders(server.Headers, config)
            })
            : new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = server.Name,
                Command = server.Command ?? throw new InvalidOperationException($"Missing Command for {server.Name}"),
                Arguments = server.Arguments ?? [],
                WorkingDirectory = repoRoot
            });

    private static Dictionary<string, string> ResolvePlaceholders(Dictionary<string, string>? headers, IConfiguration config) =>
        headers?.ToDictionary(
            kv => kv.Key,
            kv => PlaceholderRegex().Replace(kv.Value, match =>
                config[match.Groups[1].Value]
                ?? throw new InvalidOperationException($"Missing secret/env var '{match.Groups[1].Value}' referenced in header '{kv.Key}'.")))
        ?? [];
}
