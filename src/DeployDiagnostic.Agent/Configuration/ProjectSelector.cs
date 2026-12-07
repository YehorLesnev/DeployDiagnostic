using DeployDiagnostic.Agent.UI;

namespace DeployDiagnostic.Agent.Configuration;

public sealed class ProjectSelector(IUserInterface ui)
{
    public ProjectProfile Select(string[] args, Dictionary<string, ProjectProfile> projects)
    {
        var projectKey = GetArgValue(args, "--project");
        if (!string.IsNullOrWhiteSpace(projectKey) && projects.TryGetValue(projectKey, out var configured))
            return configured;

        var adHocRepo = GetArgValue(args, "--repo");
        if (!string.IsNullOrWhiteSpace(adHocRepo))
        {
            return new ProjectProfile
            {
                Repo = adHocRepo,
                Skill = GetArgValue(args, "--skill") ?? "skills/react-swa/SKILL.md"
            };
        }

        if (projects.Count == 1)
            return projects.Values.First();

        ui.WriteInfo($"Available projects: {string.Join(", ", projects.Keys)}");
        var input = ui.Prompt("Enter project name or owner/repo: ")?.Trim() ?? "";

        return projects.TryGetValue(input, out var picked)
            ? picked
            : new ProjectProfile { Repo = input };
    }

    private static string? GetArgValue(string[] args, string flag) =>
        Array.IndexOf(args, flag) is var idx && idx >= 0 && idx + 1 < args.Length
            ? args[idx + 1]
            : null;
}
