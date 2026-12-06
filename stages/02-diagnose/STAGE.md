---
stage: 02-diagnose
tools: []
inputs: [runs/<run-id>/01-evidence.json, reference/runbooks/]
output: runs/<run-id>/02-rca.md
---
# Job
Produce a grounded Root Cause Analysis and Proposed Fix Plan from collected evidence.

# Rules
1. Read `runs/<run-id>/01-evidence.json` (including any manual human edits/notes) and matching Markdown files in `reference/runbooks/`.
2. Quote exact error lines from `log_excerpt_or_status`. If logs expired (`410 Gone`), state that explicitly.
3. Write `runs/<run-id>/02-rca.md` with sections: Failure History, Root Cause Analysis, Live Status, Proposed Fix Plan.
