# DeployDiagnostic — ICM Workspace

This workspace diagnoses failed CI/CD deployments using a 3-stage file-based pipeline.
Never run all stages in a single monolithic pass. Execute one stage at a time, loading only that stage's `STAGE.md` and required inputs.

## Pipeline Stages
1. `stages/01-collect/STAGE.md` -> Writes `runs/<run-id>/01-evidence.json`
2. `stages/02-diagnose/STAGE.md` -> Reads `01-evidence.json` + `reference/runbooks/` -> Writes `runs/<run-id>/02-rca.md`
3. `stages/03-remediate/STAGE.md` -> Reads `02-rca.md` (after human review) -> Writes `runs/<run-id>/03-action-log.md`

## Rules
- Look up target repo, healthUrl, and runbookTag in `reference/projects.json`.
- Pause after each stage so the user can inspect or edit the generated file before proceeding.
