using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Google.GenAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol.Client;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

// Anchor working directory to repo root so all relative ICM paths (stages/, reference/, runs/) work from anywhere
Directory.SetCurrentDirectory(FindRepoRoot());

var configRoot = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: false)
    .AddUserSecrets<Program>()
    .AddEnvironmentVariables()
    .Build();

var settings = configRoot.Get<AgentConfig>()
    ?? throw new InvalidOperationException("Failed to bind appsettings.json.");

var projects = new Dictionary<string, ProjectProfile>(
    JsonSerializer.Deserialize<Dictionary<string, ProjectProfile>>(
        await File.ReadAllTextAsync("reference/projects.json"),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [],
    StringComparer.OrdinalIgnoreCase);

var (projectKey, profile) = SelectProject(args, projects);

var mcpClients = new List<McpClient>();
var toolMap = new Dictionary<string, AIFunction>(StringComparer.OrdinalIgnoreCase)
{
    ["check_service_health"] = AIFunctionFactory.Create(CheckServiceHealthAsync, "check_service_health")
};

try
{
    foreach (var server in settings.McpServers)
    {
        IClientTransport transport = server.Transport.Equals("http", StringComparison.OrdinalIgnoreCase)
            ? new HttpClientTransport(new HttpClientTransportOptions
            {
                Name = server.Name,
                Endpoint = new Uri(server.Endpoint!),
                AdditionalHeaders = ResolvePlaceholders(server.Headers, configRoot)
            })
            : new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = server.Name,
                Command = server.Command!,
                Arguments = server.Arguments ?? []
            });

        var client = await McpClient.CreateAsync(transport);
        mcpClients.Add(client);
        var tools = await client.ListToolsAsync();
        foreach (var tool in tools) toolMap[tool.Name] = tool;
        Console.WriteLine($"[MCP] Connected to {server.Name} ({tools.Count} tools).");
    }

    var apiKey = configRoot[settings.AI.ApiKeyEnv]
        ?? throw new InvalidOperationException($"Missing secret/env var: {settings.AI.ApiKeyEnv}");

    IChatClient chatClient = new Client(apiKey: apiKey).AsIChatClient(settings.AI.Model);
    var writeKeywords = settings.Guardrails.WriteKeywords.ToHashSet(StringComparer.OrdinalIgnoreCase);

    var runDir = Path.Combine("runs", $"{DateTime.UtcNow:yyyy-MM-dd-HHmm}-{projectKey}");
    Directory.CreateDirectory(runDir);
    Console.WriteLine($"[ICM] Run workspace: {runDir}");

    // STAGE 1: 01-collect
    var evidencePath = Path.Combine(runDir, "01-evidence.json");
    await ExecuteStageAsync(
        "01-collect", "stages/01-collect/STAGE.md",
        ["actions_list", "get_job_logs", "get_commit", "get_file_contents", "check_service_health"],
        $"Target repository: {profile.Repo}\nLive health URL: {profile.HealthUrl ?? "N/A"}\nOutput ONLY valid JSON.",
        evidencePath, stripCodeFences: true);

    if (!PauseForHumanReview(evidencePath, "Stage 2 (02-diagnose)")) return;

    // STAGE 2: 02-diagnose (0 MCP tools — reads potentially edited 01-evidence.json + reference/runbooks/)
    var rcaPath = Path.Combine(runDir, "02-rca.md");
    await ExecuteStageAsync(
        "02-diagnose", "stages/02-diagnose/STAGE.md", [],
        $"## Collected Evidence (01-evidence.json)\n{await File.ReadAllTextAsync(evidencePath)}\n\n## Internal Reference Runbooks\n{LoadRunbooks(profile.RunbookTag)}",
        rcaPath);

    if (!PauseForHumanReview(rcaPath, "Stage 3 (03-remediate)")) return;

    // STAGE 3: 03-remediate (Human-gated)
    Console.Write("\nEnter remediation instruction (e.g., 'Create a GitHub issue') or press Enter to skip: ");
    var instruction = Console.ReadLine()?.Trim();
    if (string.IsNullOrWhiteSpace(instruction)) { Console.WriteLine("[ICM] Stage 3 skipped."); return; }

    await ExecuteStageAsync(
        "03-remediate", "stages/03-remediate/STAGE.md", ["create_issue", "issue_write"],
        $"Target repository: {profile.Repo}\nHuman-approved instruction: {instruction}\n\n## Reviewed RCA (02-rca.md)\n{await File.ReadAllTextAsync(rcaPath)}",
        Path.Combine(runDir, "03-action-log.md"));

    Console.WriteLine($"\n[ICM] Pipeline complete. Artifacts saved in: {runDir}");

    async Task ExecuteStageAsync(string name, string stageFile, string[] allowedTools, string userInput, string outputPath, bool stripCodeFences = false)
    {
        WriteColored($"\n================ STAGE: {name} ================", ConsoleColor.Green);

        var scopedTools = toolMap
            .Where(kv => allowedTools.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        Console.WriteLine($"[Stage {name}] Tools: {(scopedTools.Count == 0 ? "None (pure file reasoning)" : string.Join(", ", scopedTools.Keys))}");

        List<ChatMessage> messages = [new(ChatRole.System, await File.ReadAllTextAsync(stageFile)), new(ChatRole.User, userInput)];
        var options = scopedTools.Count > 0 ? new ChatOptions { Tools = [.. scopedTools.Values] } : new ChatOptions();

        var output = await RunAgentLoopAsync(messages, options, scopedTools);
        if (stripCodeFences) output = StripMarkdownFences(output);

        await File.WriteAllTextAsync(outputPath, output, Encoding.UTF8);
        Console.WriteLine($"\n[Artifact Written] {outputPath}");
    }

    async Task<string> RunAgentLoopAsync(List<ChatMessage> messages, ChatOptions options, Dictionary<string, AIFunction> scopedTools)
    {
        var seenCalls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var maxChars = settings.Guardrails.MaxToolOutputChars;

        for (int step = 1; step <= settings.Guardrails.MaxSteps; step++)
        {
            ChatResponse response;
            try { response = await chatClient.GetResponseAsync(messages, options); }
            catch (ClientError ex) when (ex.Message.Contains("Quota exceeded", StringComparison.OrdinalIgnoreCase))
            {
                WriteColored("\n[Rate Limit] Hit Gemini Free Tier TPM limit. Wait ~60s and retry.", ConsoleColor.Yellow);
                return "Error: Rate limit exceeded.";
            }

            messages.AddMessages(response);
            if (response.Usage is { } u)
                WriteColored($"[Step {step} | Tokens] In: {u.InputTokenCount}, Out: {u.OutputTokenCount}", ConsoleColor.DarkGray);

            var toolCalls = response.Messages.SelectMany(m => m.Contents.OfType<FunctionCallContent>()).ToList();
            if (toolCalls.Count == 0)
            {
                Console.WriteLine($"\n{response.Text}");
                return response.Text ?? "";
            }

            foreach (var call in toolCalls)
            {
                var normArgs = call.Arguments is { Count: > 0 }
                    ? string.Join("&", call.Arguments.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"))
                    : "";
                WriteColored($"[Step {step} | Tool] {call.Name}({normArgs})", ConsoleColor.Cyan);

                object? result;
                try
                {
                    if (!scopedTools.TryGetValue(call.Name, out var tool))
                        result = $"Error: Tool '{call.Name}' not available in this stage.";
                    else if (!seenCalls.Add($"{call.Name}|{normArgs}"))
                        result = "Duplicate call blocked: already ran with identical arguments.";
                    else if (writeKeywords.Any(k => call.Name.Contains(k, StringComparison.OrdinalIgnoreCase)) && !ConfirmWriteAction(call.Name))
                        result = "User denied permission to execute this write action.";
                    else
                    {
                        var text = (await tool.InvokeAsync(new AIFunctionArguments(call.Arguments)))?.ToString() ?? "";
                        result = call.Name.Contains("log", StringComparison.OrdinalIgnoreCase)
                            ? ExtractRelevantLogLines(text, maxChars)
                            : text.Length > maxChars ? text[..maxChars] + "\n...[truncated]..." : text;
                    }
                }
                catch (Exception ex) { result = $"Tool execution failed: {ex.Message}"; }

                messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call.CallId, result)]));
            }
        }

        messages.Add(new(ChatRole.User, "Tool step limit reached. Produce your required stage output now."));
        var finalResp = await chatClient.GetResponseAsync(messages, new ChatOptions());
        Console.WriteLine($"\n{finalResp.Text}");
        return finalResp.Text ?? "";
    }
}
finally
{
    foreach (var client in mcpClients) await client.DisposeAsync();
}

[Description("Checks if a live deployment URL is reachable and returning valid content (e.g., a React SPA HTML page).")]
static async Task<string> CheckServiceHealthAsync(
    [Description("Full URL to check, e.g. 'https://my-app.azurestaticapps.net'")] string url)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    http.DefaultRequestHeaders.UserAgent.ParseAdd("DeployDiagnostic-HealthCheck/1.0");
    var sw = Stopwatch.StartNew();
    try
    {
        using var res = await http.GetAsync(url);
        var body = await res.Content.ReadAsStringAsync();
        sw.Stop();
        var title = Regex.Match(body, @"<title>\s*(.*?)\s*</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        var isPlaceholder = body.Contains("Your Azure Static Web App is live", StringComparison.OrdinalIgnoreCase);
        var verdict = res.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(body) && !isPlaceholder ? "HEALTHY" : "UNHEALTHY";
        return $"Verdict: {verdict} | Status: {(int)res.StatusCode} | Latency: {sw.ElapsedMilliseconds}ms | Title: {(title.Success ? title.Groups[1].Value.Trim() : "N/A")}";
    }
    catch (Exception ex) { return $"Verdict: UNHEALTHY | Error: {ex.Message}"; }
}

static (string Key, ProjectProfile Profile) SelectProject(string[] args, Dictionary<string, ProjectProfile> projects)
{
    var projectKey = GetArgValue(args, "--project");
    if (!string.IsNullOrWhiteSpace(projectKey) && projects.TryGetValue(projectKey, out var configured))
        return (projectKey, configured);

    var adHocRepo = GetArgValue(args, "--repo");
    if (!string.IsNullOrWhiteSpace(adHocRepo))
        return (adHocRepo.Replace('/', '-'), new ProjectProfile { Repo = adHocRepo });

    if (projects.Count == 1)
    {
        var single = projects.First();
        return (single.Key, single.Value);
    }

    Console.WriteLine($"Available projects: {string.Join(", ", projects.Keys)}");
    Console.Write("Enter project name or owner/repo: ");
    var input = Console.ReadLine()?.Trim() ?? "";
    return projects.TryGetValue(input, out var picked)
        ? (input, picked)
        : (input.Replace('/', '-'), new ProjectProfile { Repo = input });
}

static bool PauseForHumanReview(string artifactPath, string nextStage)
{
    WriteColored($"\n[Human Edit Surface] Inspect/edit '{artifactPath}', then press Enter for {nextStage} (or 'q' to stop): ", ConsoleColor.Yellow, newLine: false);
    return !string.Equals(Console.ReadLine()?.Trim(), "q", StringComparison.OrdinalIgnoreCase);
}

static bool ConfirmWriteAction(string toolName)
{
    WriteColored($"Approve write tool '{toolName}'? [y/N]: ", ConsoleColor.Yellow, newLine: false);
    return string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase);
}

static void WriteColored(string text, ConsoleColor color, bool newLine = true)
{
    Console.ForegroundColor = color;
    if (newLine) Console.WriteLine(text); else Console.Write(text);
    Console.ResetColor();
}

static string LoadRunbooks(string? category)
{
    var sb = new StringBuilder();
    var dirs = new List<string> { Path.Combine("reference", "runbooks", "common") };
    if (!string.IsNullOrWhiteSpace(category)) dirs.Add(Path.Combine("reference", "runbooks", category));

    foreach (var dir in dirs.Where(Directory.Exists))
        foreach (var file in Directory.EnumerateFiles(dir, "*.md", SearchOption.AllDirectories))
            sb.AppendLine($"### {Path.GetRelativePath("reference/runbooks", file)}\n{File.ReadAllText(file)}\n\n---\n");

    return sb.Length > 0 ? sb.ToString() : "No matching runbooks found.";
}

static string ExtractRelevantLogLines(string rawLog, int maxChars)
{
    var unescaped = rawLog.Replace("\\r\\n", "\n").Replace("\\n", "\n");
    var lines = unescaped.Split('\n');
    var errorPattern = new Regex(@"(##\[error\]|error\s+TS\d+|npm\s+ERR!|\bERR_|Error:|Build failed|Failed to|Exception|SyntaxError|Cannot find|exit code [1-9]|410 Gone)", RegexOptions.IgnoreCase);
    var selected = new SortedSet<int>();

    for (int i = 0; i < lines.Length; i++)
        if (errorPattern.IsMatch(lines[i]))
            for (int j = Math.Max(0, i - 2); j <= Math.Min(lines.Length - 1, i + 4); j++) selected.Add(j);

    if (selected.Count == 0)
        return unescaped.Length > maxChars ? "...[tail]...\n" + unescaped[^maxChars..] : unescaped;

    var extracted = string.Join("\n", selected.Select(idx => lines[idx]));
    return extracted.Length > maxChars ? "...[truncated]...\n" + extracted[^maxChars..] : extracted;
}

static string StripMarkdownFences(string text)
{
    var t = text.Trim();
    if (t.StartsWith("```"))
    {
        var nl = t.IndexOf('\n');
        if (nl >= 0) t = t[(nl + 1)..];
        if (t.EndsWith("```")) t = t[..^3];
    }
    return t.Trim();
}

static Dictionary<string, string> ResolvePlaceholders(Dictionary<string, string>? headers, IConfiguration config) =>
    headers?.ToDictionary(
        kv => kv.Key,
        kv => Regex.Replace(kv.Value, @"\$\{(\w+)\}", m =>
            config[m.Groups[1].Value] ?? throw new InvalidOperationException($"Missing secret '{m.Groups[1].Value}'.")))
    ?? [];

static string? GetArgValue(string[] args, string flag) =>
    Array.IndexOf(args, flag) is var idx && idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;

static string FindRepoRoot()
{
    for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "appsettings.json")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
            return dir.FullName;

    throw new DirectoryNotFoundException("Could not locate repo root containing appsettings.json and src/.");
}

