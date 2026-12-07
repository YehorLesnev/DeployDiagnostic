using DeployDiagnostic.Agent.Processing;
using DeployDiagnostic.Agent.UI;
using Microsoft.Extensions.AI;

namespace DeployDiagnostic.Agent.Core;

public sealed class InteractiveSession(
    AgentLoop agentLoop,
    HistoryCompactor compactor,
    IUserInterface ui)
{
    public async Task RunAsync(string systemPrompt, string initialPrompt)
    {
        List<ChatMessage> messages = [new(ChatRole.System, systemPrompt)];
        string? userInput = initialPrompt;

        while (!string.IsNullOrWhiteSpace(userInput))
        {
            if (userInput.Equals("/clear", StringComparison.OrdinalIgnoreCase))
            {
                messages = [new(ChatRole.System, systemPrompt)];
                ui.WriteInfo("[Session] Conversation history cleared.");
            }
            else
            {
                messages.Add(new(ChatRole.User, userInput));
                await agentLoop.RunTurnAsync(messages);
                compactor.Compact(messages);
            }

            userInput = ui.Prompt("\nFollow-up (or press Enter to exit): ");
        }
    }
}
