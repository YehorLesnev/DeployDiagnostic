using System.ClientModel;
using Google.GenAI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OpenAI;

namespace DeployDiagnostic.Agent.Infrastructure;

public static class ChatClientFactory
{
    public static IChatClient Create(AiConfig aiConfig, IConfiguration configRoot)
    {
        var apiKey = configRoot[aiConfig.ApiKeyEnv]
            ?? throw new InvalidOperationException($"Missing secret/env var: {aiConfig.ApiKeyEnv}");

        return aiConfig.Provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase)
            ? new Client(apiKey: apiKey).AsIChatClient(aiConfig.Model)
            : new OpenAIClient(
                    new ApiKeyCredential(apiKey),
                    new OpenAIClientOptions { Endpoint = new Uri(aiConfig.Endpoint) })
                .GetChatClient(aiConfig.Model)
                .AsIChatClient();
    }
}
