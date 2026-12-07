using System.ClientModel;
using DeployDiagnostic.Agent.UI;
using Google.GenAI;
using Microsoft.Extensions.AI;

namespace DeployDiagnostic.Agent.Core;

public sealed class AgentLoop(
    IChatClient chatClient,
    ToolExecutor toolExecutor,
    ChatOptions chatOptions,
    GuardrailsConfig guardrails,
    IUserInterface ui)
{
    public async Task RunTurnAsync(List<ChatMessage> messages)
    {
        var seenCalls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int step = 1; step <= guardrails.MaxSteps; step++)
        {
            var response = await GetResponseWithErrorHandlingAsync(messages, chatOptions);
            if (response is null) return;

            messages.AddMessages(response);

            if (response.Usage is { } usage)
                ui.WriteTokenUsage(step, usage.InputTokenCount, usage.OutputTokenCount);

            var toolCalls = response.Messages
                .SelectMany(m => m.Contents.OfType<FunctionCallContent>())
                .ToList();

            if (toolCalls.Count == 0)
            {
                ui.WriteAssistantResponse(response.Text ?? "");
                return;
            }

            foreach (var call in toolCalls)
            {
                var result = await toolExecutor.ExecuteAsync(step, call, seenCalls);
                messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call.CallId, result)]));
            }
        }

        await SynthesizeOnLimitAsync(messages);
    }

    private async Task<ChatResponse?> GetResponseWithErrorHandlingAsync(List<ChatMessage> messages, ChatOptions options)
    {
        try
        {
            return await chatClient.GetResponseAsync(messages, options);
        }
        catch (ClientError ex) when (ex.Message.Contains("Quota exceeded", StringComparison.OrdinalIgnoreCase))
        {
            ui.WriteWarning("\n[Rate Limit] Hit Free Tier tokens-per-minute limit. Wait ~60s and try again (or type /clear to reset context).");
            return null;
        }
        catch (ClientResultException ex)
        {
            ui.WriteError($"HTTP {ex.Status} Error Body:\n{ex.GetRawResponse()?.Content}");
            throw;
        }
    }

    private async Task SynthesizeOnLimitAsync(List<ChatMessage> messages)
    {
        ui.WriteWarning("\n[Guardrail] Reached MaxSteps — generating final report from collected evidence...");
        messages.Add(new(ChatRole.User, "You have reached the tool step limit. Present your Root Cause Analysis and Proposed Fix Plan now using the information already gathered."));

        var finalResponse = await chatClient.GetResponseAsync(messages, new ChatOptions());
        messages.AddMessages(finalResponse);
        ui.WriteAssistantResponse(finalResponse.Text ?? "");
    }
}
