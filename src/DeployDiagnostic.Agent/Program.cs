using System.Text;
using DeployDiagnostic.Agent;
using DeployDiagnostic.Agent.Configuration;
using DeployDiagnostic.Agent.Core;
using DeployDiagnostic.Agent.Infrastructure;
using DeployDiagnostic.Agent.Processing;
using DeployDiagnostic.Agent.UI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

var repoRoot = RepoRootLocator.Find();

var configRoot = new ConfigurationBuilder()
    .SetBasePath(repoRoot)
    .AddJsonFile("appsettings.json", optional: false)
    .AddUserSecrets<Program>()
    .AddEnvironmentVariables()
    .Build();

var settings = configRoot.Get<AgentConfig>()
    ?? throw new InvalidOperationException("Failed to bind appsettings.json.");

var ui = new ConsoleUserInterface();
var profile = new ProjectSelector(ui).Select(args, settings.Projects);

string[] allowedTools =
[
    "actions_list", "actions_get", "get_job_logs", "get_file_contents", "get_commit", "create_issue",
    "check_service_health", "search_runbooks", "save_incident_report"
];

await using var mcpRegistry = await McpToolRegistry.ConnectAsync(
    settings.McpServers, allowedTools, configRoot, repoRoot, ui);

var chatClient = ChatClientFactory.Create(settings.AI, configRoot);
var chatOptions = new ChatOptions { Tools = [.. mcpRegistry.Tools.Values] };

IToolOutputProcessor[] outputProcessors = [new LogOutputProcessor(), new DefaultOutputProcessor()];
var toolExecutor = new ToolExecutor(mcpRegistry.Tools, settings.Guardrails, outputProcessors, ui);
var agentLoop = new AgentLoop(chatClient, toolExecutor, chatOptions, settings.Guardrails, ui);
var session = new InteractiveSession(agentLoop, new HistoryCompactor(), ui);

var skillPrompt = await File.ReadAllTextAsync(Path.Combine(repoRoot, profile.Skill));
var initialPrompt = $"List the last 3 failed deployment workflow runs in '{profile.Repo}', then do a deep-dive root cause analysis on ONLY the most recent failed run.";
if (!string.IsNullOrWhiteSpace(profile.HealthUrl)) initialPrompt += $" Live health check URL: {profile.HealthUrl}.";
if (!string.IsNullOrWhiteSpace(profile.RunbookTag)) initialPrompt += $" Runbook category: {profile.RunbookTag}.";

await session.RunAsync(skillPrompt, initialPrompt);
