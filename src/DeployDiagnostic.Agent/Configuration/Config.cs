using System;
using System.Collections.Generic;
using System.Text;

namespace DeployDiagnostic.Agent;

public sealed class AgentConfig
{
    public AiConfig AI { get; init; } = new();
    public GuardrailsConfig Guardrails { get; init; } = new();
    public List<McpServerConfig> McpServers { get; init; } = [];
    public Dictionary<string, ProjectProfile> Projects { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AiConfig
{
    public string Provider { get; init; } = string.Empty;
    public string Model { get; init; } = string.Empty;
    public string Endpoint { get; init; } = string.Empty;
    public string ApiKeyEnv { get; init; } = string.Empty;
}

public sealed class GuardrailsConfig
{
    public int MaxSteps { get; init; } = 8;
    public int MaxToolOutputChars { get; init; } = 6000;
    public List<string> WriteKeywords { get; init; } = ["create", "write", "update", "delete", "rerun", "cancel", "push", "merge", "save"];
}

public sealed class McpServerConfig
{
    public string Name { get; init; } = "";
    public string Transport { get; init; } = "stdio"; // "http" or "stdio"
    public string? Endpoint { get; init; }
    public Dictionary<string, string>? Headers { get; init; }
    public string? Command { get; init; }
    public List<string>? Arguments { get; init; }
}

public sealed class ProjectProfile
{
    public string Repo { get; init; } = "";
    public string Skill { get; init; } = "skills/react-swa/SKILL.md";
    public string? HealthUrl { get; init; }
    public string? RunbookTag { get; init; }
}