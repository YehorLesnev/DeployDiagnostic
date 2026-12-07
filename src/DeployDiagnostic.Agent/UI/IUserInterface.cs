namespace DeployDiagnostic.Agent.UI;

public interface IUserInterface
{
    void WriteInfo(string message);
    void WriteToolCall(int step, string toolName, string args);
    void WriteTokenUsage(int step, long? inputTokens, long? outputTokens);
    void WriteWarning(string message);
    void WriteError(string message);
    void WriteAssistantResponse(string text);
    string? Prompt(string label);
    bool ConfirmWriteAction(string toolName);
}
