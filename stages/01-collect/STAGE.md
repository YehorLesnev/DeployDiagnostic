---
stage: 01-collect
tools: [actions_list, get_job_logs, get_commit, get_file_contents, check_service_health]
output: runs/<run-id>/01-evidence.json
---
# Job
Gather factual deployment evidence only. Do NOT diagnose or propose fixes.

# Steps
1. Call `actions_list` (`method: "list_workflow_runs"`, `workflow_runs_filter: { "status": "failure" }`, `perPage: 5`).
2. For the most recent failed run, fetch the failing job, `get_job_logs` (`return_content: true`, `tail_lines: 500`), triggering commit, and workflow YAML.
3. Check `healthUrl` by calling `check_service_health` (if available) OR running `pwsh stages/01-collect/check-health.ps1 -Url <healthUrl>`.
4. Output structured JSON for `runs/<run-id>/01-evidence.json` with keys: `failed_runs`, `latest_failure`, `log_excerpt_or_status`, `workflow_summary`, `live_health`.
