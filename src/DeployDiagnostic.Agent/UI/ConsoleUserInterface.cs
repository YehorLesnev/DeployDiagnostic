namespace DeployDiagnostic.Agent.UI;

public sealed class ConsoleUserInterface : IUserInterface
{
    public void WriteInfo(string message) => Console.WriteLine(message);

    public void WriteToolCall(int step, string toolName, string args) =>
        WriteColored($"[Step {step} | Tool] {toolName}({args})", ConsoleColor.Cyan);

    public void WriteTokenUsage(int step, long? inputTokens, long? outputTokens) =>
        WriteColored($"[Step {step} | Tokens] In: {inputTokens}, Out: {outputTokens}", ConsoleColor.DarkGray);

    public void WriteWarning(string message) => WriteColored(message, ConsoleColor.Yellow);

    public void WriteError(string message) => WriteColored(message, ConsoleColor.Red);

    public void WriteAssistantResponse(string text) => Console.WriteLine($"\n{text}");

    public string? Prompt(string label)
    {
        Console.Write(label);
        return Console.ReadLine();
    }

    public bool ConfirmWriteAction(string toolName)
    {
        WriteColored($"Approve write tool '{toolName}'? [y/N]: ", ConsoleColor.Yellow, newLine: false);
        return string.Equals(Console.ReadLine()?.Trim(), "y", StringComparison.OrdinalIgnoreCase);
    }

    private static void WriteColored(string text, ConsoleColor color, bool newLine = true)
    {
        Console.ForegroundColor = color;
        if (newLine) Console.WriteLine(text);
        else Console.Write(text);
        Console.ResetColor();
    }
}
