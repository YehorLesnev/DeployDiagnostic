using System.Text.RegularExpressions;

namespace DeployDiagnostic.Agent.Processing;

public sealed partial class LogOutputProcessor : IToolOutputProcessor
{
    [GeneratedRegex(@"(##\[error\]|error\s+TS\d+|npm\s+ERR!|\bERR_|Error:|Build failed|Failed to|Exception|SyntaxError|Cannot find|exit code [1-9])", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorPattern();

    public bool CanProcess(string toolName) =>
        toolName.Contains("log", StringComparison.OrdinalIgnoreCase);

    public string Process(string rawOutput, int maxChars)
    {
        var unescaped = rawOutput.Replace("\\r\\n", "\n").Replace("\\n", "\n");
        var lines = unescaped.Split('\n');
        var selectedIndices = new SortedSet<int>();

        for (int i = 0; i < lines.Length; i++)
        {
            if (ErrorPattern().IsMatch(lines[i]))
            {
                for (int j = Math.Max(0, i - 2); j <= Math.Min(lines.Length - 1, i + 4); j++)
                    selectedIndices.Add(j);
            }
        }

        if (selectedIndices.Count == 0)
        {
            return unescaped.Length > maxChars
                ? "...[no error keywords matched; showing tail]...\n" + unescaped[^maxChars..]
                : unescaped;
        }

        var extracted = string.Join("\n", selectedIndices.Select(idx => lines[idx]));
        return extracted.Length > maxChars
            ? "...[truncated extracted errors]...\n" + extracted[^maxChars..]
            : extracted;
    }
}
