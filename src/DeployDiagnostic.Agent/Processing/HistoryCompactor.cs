using Microsoft.Extensions.AI;

namespace DeployDiagnostic.Agent.Processing;

public sealed class HistoryCompactor(int maxRetainedChars = 200)
{
    public void Compact(List<ChatMessage> messages)
    {
        foreach (var message in messages.Where(m => m.Role == ChatRole.Tool))
        {
            for (int j = 0; j < message.Contents.Count; j++)
            {
                if (message.Contents[j] is FunctionResultContent frc &&
                    frc.Result?.ToString() is { Length: > 0 } text &&
                    text.Length > maxRetainedChars)
                {
                    message.Contents[j] = new FunctionResultContent(
                        frc.CallId,
                        $"[Compacted previous tool output ({text.Length} chars). Re-call tool if needed.]");
                }
            }
        }
    }
}
