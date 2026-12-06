---
name: react-swa
description: Investigate failed GitHub Actions deployments for a React SPA hosted on Azure Static Web Apps.
---
1. Call `actions_list` with `method: "list_workflow_runs"`, `workflow_runs_filter: { "status": "failure" }`, and `perPage: 5` to get only failed runs.
2. If that returns 0 failed runs, report that no failed deployments exist and stop. Do NOT retry `actions_list` with `status: "completed"`.
3. Take the **first (most recent) failed run ID**:
   - Call `actions_list` with `method: "list_workflow_jobs"` for that run ID to find the failing job ID.
   - Call `get_job_logs` with `job_id`, `return_content: true`, and `tail_lines: 500` (so post-job cleanup does not hide the build error).
4. Call `search_runbooks` with the primary error keyword from the log, and call `check_service_health` once on `HealthUrl`.
5. Present the **Failure History** (exact Run ID, date, failing step), **Root Cause Analysis** (exact error lines), **Live Status**, and **Proposed Fix Plan**.

Constraints:
- Call `actions_list` at most 2–3 times total (once for failed workflow runs, once for jobs of the most recent failed run). Do NOT paginate through older runs.
- Fetch `get_job_logs` and `get_commit` ONLY for the single most recent failed run unless the user explicitly asks about older runs.
- Never mutate GitHub state or save files without presenting your analysis first and getting explicit user approval.
- Keep log excerpts concise; never dump raw logs verbatim.
- In **Root Cause Analysis**, you MUST quote the exact error message/line from `get_job_logs`. If the log output does not contain an error message (or logs are unavailable/expired), explicitly state that instead of guessing generic causes.