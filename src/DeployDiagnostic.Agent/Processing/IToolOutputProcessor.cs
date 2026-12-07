namespace DeployDiagnostic.Agent.Processing;

public interface IToolOutputProcessor
{
    bool CanProcess(string toolName);
    string Process(string rawOutput, int maxChars);
}
