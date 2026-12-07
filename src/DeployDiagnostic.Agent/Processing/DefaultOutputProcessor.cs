namespace DeployDiagnostic.Agent.Processing;

public sealed class DefaultOutputProcessor : IToolOutputProcessor
{
    public bool CanProcess(string toolName) => true;

    public string Process(string rawOutput, int maxChars) =>
        rawOutput.Length > maxChars
            ? rawOutput[..maxChars] + "\n...[truncated remaining items]..."
            : rawOutput;
}
