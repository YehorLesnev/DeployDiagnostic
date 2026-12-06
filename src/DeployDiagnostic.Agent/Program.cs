using DeployDiagnostic.Agent;
using Google.GenAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol.Client;
using OpenAI;
using System.ClientModel;
using System.Text.RegularExpressions;
using System.Text;

Console.OutputEncoding = Encoding.UTF8;
Console.InputEncoding = Encoding.UTF8;

// 1. Load appsettings.json (from repo root), User Secrets, and Env Vars
var repoRoot = FindRepoRoot();

var configRoot = new ConfigurationBuilder()
    .SetBasePath(repoRoot)
    .AddJsonFile("appsettings.json", optional: false)
    .AddUserSecrets<Program>()
    .AddEnvironmentVariables()
    .Build();

var settings = configRoot.Get<AgentConfig>()
    ?? throw new InvalidOperationException("Failed to bind appsettings.json.");

// 2. Parse CLI args: --project <key> OR --repo <owner/repo> [--skill <path>]
var projectKey = GetArgValue(args, "--project");
var adHocRepo = GetArgValue(args, "--repo");
var adHocSkill = GetArgValue(args, "--skill");

ProjectProfile profile;
if (!string.IsNullOrWhiteSpace(projectKey) && settings.Projects.TryGetValue(projectKey, out var configured))
{
    profile = configured;
}
else if (!string.IsNullOrWhiteSpace(adHocRepo))
{
    profile = new ProjectProfile
    {
        Repo = adHocRepo,
        Skill = adHocSkill ?? "skills/react-swa/SKILL.md"
    };
}
else if (settings.Projects.Count == 1)
{
    profile = settings.Projects.Values.First();
}
else
{
    Console.WriteLine($"Available projects: {string.Join(", ", settings.Projects.Keys)}");
    Console.Write("Enter project name or owner/repo: ");
    var input = Console.ReadLine()?.Trim() ?? "";
    profile = settings.Projects.TryGetValue(input, out var picked)
        ? picked
        : new ProjectProfile { Repo = input };
}

// 3. Dynamically connect to all configured MCP servers
var mcpClients = new List<McpClient>();
var toolMap = new Dictionary<string, AIFunction>(StringComparer.OrdinalIgnoreCase);

try
{
    foreach (var server in settings.McpServers)
    {
        IClientTransport transport = server.Transport.Equals("http", StringComparison.OrdinalIgnoreCase)
            ? new HttpClientTransport(new HttpClientTransportOptions
            {
                Name = server.Name,
                Endpoint = new Uri(server.Endpoint ?? throw new InvalidOperationException($"Missing Endpoint for {server.Name}")),
                AdditionalHeaders = ResolvePlaceholders(server.Headers, configRoot)
            })
            : new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = server.Name,
                Command = server.Command ?? throw new InvalidOperationException($"Missing Command for {server.Name}"),
                Arguments = server.Arguments ?? [],
                WorkingDirectory = repoRoot
            });

        var client = await McpClient.CreateAsync(transport);
        mcpClients.Add(client);

        var tools = await client.ListToolsAsync();
        foreach (var tool in tools)
        {
            toolMap[tool.Name] = tool;
        }
        Console.WriteLine($"[MCP] Connected to {server.Name} ({tools.Count} tools).");
    }
    HashSet<string> allowedTools = new(StringComparer.OrdinalIgnoreCase)
{
    // GitHub MCP
    "actions_list",
    "actions_get",
    "get_job_logs",
    "get_file_contents",
    "get_commit",
    "create_issue",

    // DeployOps MCP
    "check_service_health",
    "search_runbooks",
    "save_incident_report"
};

    toolMap = toolMap
        .Where(kv => allowedTools.Contains(kv.Key))
        .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

    Console.WriteLine($"[MCP] Active tools after filtering: {toolMap.Count}");
    // 4. Configure LLM client (Google AI Studio / OpenAI-compatible)
    var apiKey = configRoot[settings.AI.ApiKeyEnv]
        ?? throw new InvalidOperationException($"Missing secret/env var: {settings.AI.ApiKeyEnv}");

    IChatClient chatClient = settings.AI.Provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase)
        ? new Client(apiKey: apiKey).AsIChatClient(settings.AI.Model)
        : new OpenAIClient(
                new ApiKeyCredential(apiKey),
                new OpenAIClientOptions { Endpoint = new Uri(settings.AI.Endpoint) })
            .GetChatClient(settings.AI.Model)
            .AsIChatClient();

    var chatOptions = new ChatOptions { Tools = [.. toolMap.Values] };

    // 5. Load stack-specific SKILL.md
    var skillPath = Path.Combine(repoRoot, profile.Skill);
    var skillPrompt = await File.ReadAllTextAsync(skillPath);
    List<ChatMessage> messages = [new(ChatRole.System, skillPrompt)];

    var initialPrompt = $"List the last 3 failed deployment workflow runs in '{profile.Repo}', then do a deep-dive root cause analysis on ONLY the most recent failed run."; if (!string.IsNullOrWhiteSpace(profile.HealthUrl))
        initialPrompt += $" Live health check URL: {profile.HealthUrl}.";
    if (!string.IsNullOrWhiteSpace(profile.RunbookTag))
        initialPrompt += $" Runbook category: {profile.RunbookTag}.";

    string? userInput = initialPrompt;
    var writeKeywords = settings.Guardrails.WriteKeywords.ToHashSet(StringComparer.OrdinalIgnoreCase);

    // 6. Interactive loop around the Bounded Agent Loop
    while (!string.IsNullOrWhiteSpace(userInput))
    {
        if (userInput.Equals("/clear", StringComparison.OrdinalIgnoreCase))
        {
            messages = [new(ChatRole.System, skillPrompt)];
            Console.WriteLine("[Session] Conversation history cleared.");
            Console.Write("\nFollow-up (or press Enter to exit): ");
            userInput = Console.ReadLine();
            continue;
        }

        messages.Add(new(ChatRole.User, userInput));
        await RunAgentLoopAsync(chatClient, messages, chatOptions, toolMap, writeKeywords, settings.Guardrails);
        
        CompactToolHistory(messages);

        Console.Write("\nFollow-up (or press Enter to exit): ");
        userInput = Console.ReadLine();
    }
}
finally
{
    foreach (var client in mcpClients)
    {
        await client.DisposeAsync();
    }
}

static async Task RunAgentLoopAsync(
    IChatClient client,
    List<ChatMessage> messages,
    ChatOptions options,
    Dictionary<string, AIFunction> toolMap,
    HashSet<string> writeKeywords,
    GuardrailsConfig guardrails)
{
    var seenCalls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    for (int step = 1; step <= guardrails.MaxSteps; step++)
    {
        ChatResponse response;
        try
        {
            response = await client.GetResponseAsync(messages, options);
        }
        catch (Google.GenAI.ClientError ex) when (ex.Message.Contains("Quota exceeded", StringComparison.OrdinalIgnoreCase))
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("\n[Rate Limit] Hit Free Tier tokens-per-minute limit. Wait ~60s and try again (or type /clear to reset context).");
            Console.ResetColor();
            return;
        }
        catch (ClientResultException ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"HTTP {ex.Status} Error Body:\n{ex.GetRawResponse()?.Content}");
            Console.ResetColor();
            throw;
        }
        messages.AddMessages(response);

        if (response.Usage is { } usage)
        {
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine($"[Step {step} | Tokens] In: {usage.InputTokenCount}, Out: {usage.OutputTokenCount}");
            Console.ResetColor();
        }

        var toolCalls = response.Messages
            .SelectMany(m => m.Contents.OfType<FunctionCallContent>())
            .ToList();

        if (toolCalls.Count == 0)
        {
            Console.WriteLine($"\n{response.Text}");
            return;
        }

        foreach (var call in toolCalls)
        {
            // Inside the for (int step = 1; ...) loop, for each call in toolCalls:
            var normalizedArgs = call.Arguments is { Count: > 0 }
                ? string.Join("&", call.Arguments.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"))
                : "";
            var callSignature = $"{call.Name}|{normalizedArgs}";

            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine($"[Step {step} | Tool] {call.Name}({normalizedArgs})");
            Console.ResetColor();

            object? result;
            try
            {
                if (!toolMap.TryGetValue(call.Name, out var tool))
                {
                    result = $"Error: Tool '{call.Name}' not available.";
                }
                else if (!seenCalls.Add(callSignature))
                {
                    // Prevent duplicate-call token snowball
                    result = "Duplicate call blocked: you already ran this exact tool with the same arguments. Use the previous result or change parameters (e.g., use status='failure').";
                }
                else if (writeKeywords.Any(k => call.Name.Contains(k, StringComparison.OrdinalIgnoreCase))
                         && !ConfirmWriteAction(call))
                {
                    result = "User denied permission to execute this write action.";
                }
                else
                {
                    var raw = await tool.InvokeAsync(new AIFunctionArguments(call.Arguments));
                    var text = raw?.ToString() ?? "";

                    if (call.Name.Contains("log", StringComparison.OrdinalIgnoreCase))
                    {
                        result = ExtractRelevantLogLines(text, guardrails.MaxToolOutputChars);
                    }
                    else if (text.Length > guardrails.MaxToolOutputChars)
                    {
                        result = text[..guardrails.MaxToolOutputChars] + "\n...[truncated remaining items]...";
                    }
                    else
                    {
                        result = text;
                    }
                }
            }
            catch (Exception ex)
            {
                result = $"Tool execution failed: {ex.Message}";
            }

            messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call.CallId, result)]));
        }
    }

    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.WriteLine("\n[Guardrail] Reached MaxSteps — generating final report from collected evidence...");
    Console.ResetColor();

    messages.Add(new(ChatRole.User, "You have reached the tool step limit. Present your Root Cause Analysis and Proposed Fix Plan now using the information already gathered."));

    // Pass no tools so the model is forced to produce a text response
    var finalResponse = await client.GetResponseAsync(messages, new ChatOptions());
    messages.AddMessages(finalResponse);
    Console.WriteLine($"\n{finalResponse.Text}");
}

static bool ConfirmWriteAction(FunctionCallContent call)
{
    Console.ForegroundColor = ConsoleColor.Yellow;
    Console.Write($"Approve write tool '{call.Name}'? [y/N]: ");
    Console.ResetColor();
    return Console.ReadLine()?.Trim().Equals("y", StringComparison.OrdinalIgnoreCase) == true;
}

static Dictionary<string, string> ResolvePlaceholders(Dictionary<string, string>? headers, IConfiguration config)
{
    var resolved = new Dictionary<string, string>();
    if (headers is null) return resolved;

    foreach (var (key, value) in headers)
    {
        resolved[key] = Regex.Replace(value, @"\$\{(\w+)\}", match =>
            config[match.Groups[1].Value]
            ?? throw new InvalidOperationException($"Missing secret/env var '{match.Groups[1].Value}' referenced in header '{key}'."));
    }
    return resolved;
}

static string? GetArgValue(string[] args, string flag)
{
    var idx = Array.IndexOf(args, flag);
    return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;
}

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "appsettings.json")) &&
            Directory.Exists(Path.Combine(dir.FullName, "src")))
        {
            return dir.FullName;
        }
        dir = dir.Parent;
    }
    throw new DirectoryNotFoundException("Could not locate repo root containing appsettings.json and src/.");
}

static void CompactToolHistory(List<ChatMessage> messages)
{
    for (int i = 0; i < messages.Count; i++)
    {
        if (messages[i].Role != ChatRole.Tool) continue;

        for (int j = 0; j < messages[i].Contents.Count; j++)
        {
            if (messages[i].Contents[j] is FunctionResultContent frc &&
                frc.Result?.ToString() is { Length: > 200 } text)
            {
                messages[i].Contents[j] = new FunctionResultContent(
                    frc.CallId,
                    $"[Compacted previous tool output ({text.Length} chars). Re-call tool if needed.]");
            }
        }
    }
}

static string ExtractRelevantLogLines(string rawLog, int maxChars)
{
    // Unescape JSON-encoded newlines if the MCP tool returned a JSON wrapper
    var unescaped = rawLog.Replace("\\r\\n", "\n").Replace("\\n", "\n");
    var lines = unescaped.Split('\n');

    var errorPattern = new Regex(
        @"(##\[error\]|error\s+TS\d+|npm\s+ERR!|\bERR_|Error:|Build failed|Failed to|Exception|SyntaxError|Cannot find|exit code [1-9])",
        RegexOptions.IgnoreCase);

    var selectedIndices = new SortedSet<int>();
    for (int i = 0; i < lines.Length; i++)
    {
        if (errorPattern.IsMatch(lines[i]))
        {
            // Keep 2 lines before and 4 lines after each error line for context
            for (int j = Math.Max(0, i - 2); j <= Math.Min(lines.Length - 1, i + 4); j++)
            {
                selectedIndices.Add(j);
            }
        }
    }

    if (selectedIndices.Count == 0)
    {
        // Fallback if no error keywords matched: return the tail
        return unescaped.Length > maxChars
            ? "...[no error keywords matched; showing tail]...\n" + unescaped[^maxChars..]
            : unescaped;
    }

    var extracted = string.Join("\n", selectedIndices.Select(idx => lines[idx]));
    return extracted.Length > maxChars
        ? "...[truncated extracted errors]...\n" + extracted[^maxChars..]
        : extracted;
}