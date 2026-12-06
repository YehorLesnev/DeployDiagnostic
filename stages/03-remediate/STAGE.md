---
stage: 03-remediate
tools: [create_issue, issue_write]
inputs: [runs/<run-id>/02-rca.md]
output: runs/<run-id>/03-action-log.md
---
# Job
Execute the human-approved remediation action based on `02-rca.md`.

# Rules
1. Read `runs/<run-id>/02-rca.md` (including any human edits).
2. Immediately call `issue_write` (or `create_issue`) with a clear title and concise Markdown body from the RCA. Do NOT ask for confirmation in text first—the runtime enforces the `[y/N]` approval gate automatically before executing the tool.
3. After the tool finishes (or if denied), output a brief summary (including the created issue URL) for `03-action-log.md`.
