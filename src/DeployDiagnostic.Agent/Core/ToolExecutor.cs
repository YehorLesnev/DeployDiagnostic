using DeployDiagnostic.Agent.Processing;
using DeployDiagnostic.Agent.UI;
using Microsoft.Extensions.AI;

namespace DeployDiagnostic.Agent.Core;

public sealed class ToolExecutor(
    IReadOnlyDictionary<string, AIFunction> toolMap,
    GuardrailsConfig guardrails,
    IReadOnlyList<IToolOutputProcessor> processors,
    IUserInterface ui)
{
    private readonly HashSet<string> _writeKeywords =
        guardrails.WriteKeywords.ToHashSet(StringComparer.OrdinalIgnoreCase);

    public async Task<object> ExecuteAsync(int step, FunctionCallContent call, HashSet<string> seenCalls)
    {
        var normalizedArgs = call.Arguments is { Count: > 0 }
            ? string.Join("&", call.Arguments.OrderBy(k => k.Key).Select(k => $"{k.Key}={k.Value}"))
            : "";

        ui.WriteToolCall(step, call.Name, normalizedArgs);

        try
        {
            if (!toolMap.TryGetValue(call.Name, out var tool))
                return $"Error: Tool '{call.Name}' not available.";

            if (!seenCalls.Add($"{call.Name}|{normalizedArgs}"))
                return "Duplicate call blocked: you already ran this exact tool with the same arguments. Use the previous result or change parameters (e.g., use status='failure').";

            if (_writeKeywords.Any(k => call.Name.Contains(k, StringComparison.OrdinalIgnoreCase))
                && !ui.ConfirmWriteAction(call.Name))
            {
                return "User denied permission to execute this write action.";
            }

            var raw = await tool.InvokeAsync(new AIFunctionArguments(call.Arguments));
            var text = raw?.ToString() ?? "";

            var processor = processors.First(p => p.CanProcess(call.Name));
            return processor.Process(text, guardrails.MaxToolOutputChars);
        }
        catch (Exception ex)
        {
            return $"Tool execution failed: {ex.Message}";
        }
    }
}
