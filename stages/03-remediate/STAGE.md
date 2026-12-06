---
stage: 03-remediate
tools: [create_issue]
inputs: [runs/<run-id>/02-rca.md]
output: runs/<run-id>/03-action-log.md
---
# Job
Execute only the remediation action explicitly approved by the human after reviewing `02-rca.md`.

# Rules
1. Re-read `runs/<run-id>/02-rca.md` (the human may have edited the fix plan).
2. Ask for explicit confirmation before calling `create_issue` or modifying workflow files.
3. Log the result in `runs/<run-id>/03-action-log.md`.
