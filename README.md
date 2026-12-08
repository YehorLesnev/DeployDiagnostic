# DeployDiagnostic

An AI-assisted CI/CD deployment diagnostic tool for investigating failed GitHub Actions workflows, verifying live service health, matching internal runbooks, and generating grounded Root Cause Analysis (RCA) reports.

Built with **.NET**, **Google Gemini (Free Tier)**, **Microsoft.Extensions.AI**, and **GitHub MCP**.

---

## Architecture Evolution (Two Branches)

This repository maintains two branches to contrast a **custom bounded agent loop** against a **filesystem-first ICM (Interpretable Context Methodology)** architecture:

| Aspect | `main` Branch | `icm-mcpfs` Branch |
| :--- | :--- | :--- |
| **Orchestration** | SOLID-refactored C# ReAct loop (`AgentLoop`, `ToolExecutor`, `InteractiveSession`) | 3-stage folder pipeline driven by `AGENTS.md` and `stages/*/STAGE.md` |
| **State & Memory** | In-memory `List<ChatMessage>` with turn-by-turn history compaction | Plain-text file interfaces (`01-evidence.json` → `02-rca.md` → `03-action-log.md`) |
| **Local Tools** | Custom C# `stdio` MCP server (`DeployDiagnostic.McpServer`) | Lightweight `check-health.ps1` script + in-process health check |
| **Token Efficiency** | Tool allowlisting + duplicate call blocking + log regex extraction | Fresh context per stage; Stage 2 runs with **0 MCP tools** (~2.7k tokens) |
| **Human Control** | `[y/N]` approval gate on mutating tools | Editable intermediate files (**Human Edit Surface**) between every stage |
| **Harness Portability** | Custom CLI + IDE via `.mcp.json` | Works interchangeably in C# CLI, **VS Code Copilot**, or **Gemini CLI** |

---

## 3-Stage ICM Pipeline (`icm-mcpfs`)

1. **`stages/01-collect/`** — Queries GitHub Actions (failed runs, jobs, logs, commits, workflow YAML) via GitHub MCP and probes the live endpoint (`check-health.ps1` / `check_service_health`). Writes structured facts to `runs/<id>/01-evidence.json`.
2. **Human Edit Surface** — Pauses so you can inspect or annotate `01-evidence.json` before diagnosis.
3. **`stages/02-diagnose/`** — Runs with **zero MCP tools** in a fresh context. Reads `01-evidence.json` and `reference/runbooks/` to produce `runs/<id>/02-rca.md` with Failure History, Root Cause Analysis, Live Status, and a Proposed Fix Plan.
4. **`stages/03-remediate/`** — Re-reads your reviewed `02-rca.md` and executes approved actions (e.g., creating a GitHub issue via `issue_write` / `create_issue`) behind a `[y/N]` confirmation gate, logging results to `runs/<id>/03-action-log.md`.

---

## Repository Structure

```text
DeployDiagnostic/
├── AGENTS.md                         # Root orchestrator for IDE & CLI agents
├── appsettings.json                  # AI model, guardrails, and GitHub MCP config
├── .github/agents/                   # VS Code / GitHub Copilot custom agent definition
├── reference/                        # Persistent knowledge (read-only)
│   ├── projects.json                 # Target repos, live health URLs, runbook tags
│   └── runbooks/                     # Stack-specific troubleshooting playbooks
│       ├── common/github-actions.md
│       └── react-swa/
├── stages/                           # Isolated stage contracts & helper scripts
│   ├── 01-collect/                   # STAGE.md + check-health.ps1
│   ├── 02-diagnose/                  # STAGE.md (pure file reasoning)
│   └── 03-remediate/                 # STAGE.md (human-gated actions)
├── runs/                             # Per-incident artifacts (gitignored)
└── src/
    └── DeployDiagnostic.Agent/       # Lightweight .NET Gemini runner
```

---

## Quick Start

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- A free [Google AI Studio API key](https://aistudio.google.com/) (`GEMINI_API_KEY`)
- A GitHub Fine-Grained Personal Access Token (`GITHUB_PAT`) with **Actions (Read)**, **Contents (Read)**, and **Issues (Read & Write)**

### 1. Configure Secrets
```powershell
dotnet user-secrets set "GEMINI_API_KEY" "<your-gemini-key>" --project src/DeployDiagnostic.Agent
dotnet user-secrets set "GITHUB_PAT" "<your-github-pat>" --project src/DeployDiagnostic.Agent
```

### 2. Configure Target Project
Edit `reference/projects.json` with your repository and live URL:
```json
{
  "react-swa-demo": {
    "repo": "owner/repository",
    "healthUrl": "[https://your-app.azurestaticapps.net](https://your-app.azurestaticapps.net)",
    "runbookTag": "react-swa"
  }
}
```

### 3. Run via C# CLI Runner
```powershell
dotnet build
dotnet run --no-build --project src/DeployDiagnostic.Agent -- --project react-swa-demo
```

### 4. Or Run Inside VS Code / GitHub Copilot
1. Open this workspace in VS Code.
2. Select **Deploy Diagnostic (ICM)** in Copilot Chat (Agent mode).
3. Run one stage at a time:
   > *"Follow `AGENTS.md` and run Stage 1 for `react-swa-demo`."*

---

## Key Guardrails
- **Bounded Execution:** Hard `MaxSteps` cap with graceful synthesis if the limit is reached.
- **Token Control:** Tool schema filtering, duplicate tool-call blocking, and stage-isolated contexts prevent token snowballing on Free Tier limits.
- **Smart Log Extraction:** Regex-based extraction pulls error lines and surrounding context from CI logs instead of blind tail-truncation, explicitly reporting `410 Gone` when GitHub logs expire.
- **Human-in-the-Loop Safety:** Mutating tools (`create`, `write`, `update`, `delete`, `rerun`) always require explicit `[y/N]` confirmation.
