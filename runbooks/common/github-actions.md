# Common GitHub Actions Runbook

## Missing or Empty Repository Secret
- **Symptoms:** `Input required and not supplied`, `Error: Process completed with exit code 1` immediately on an auth/login step, or blank `***` values in deployment commands.
- **Cause:** Secret is missing, misspelled in the workflow YAML, or scoped to a GitHub Environment (e.g., `production`) that the job does not declare.
- **Fix:**
  1. Check **Settings -> Secrets and variables -> Actions** for exact casing.
  2. If using Environment secrets, add `environment: <name>` to the job in `.github/workflows/*.yml`.
  3. Note that pull requests from forks do not receive repository secrets.

## GITHUB_TOKEN Permission Denied (403)
- **Symptoms:** `Resource not accessible by integration`, `HttpError: 403`, `Write access to repository not granted`.
- **Cause:** Default `GITHUB_TOKEN` permissions are set to read-only at the org or repo level.
- **Fix:** Add an explicit `permissions:` block to the job (least privilege):
  ```yaml
  permissions:
    contents: read
    pull-requests: write
    actions: read