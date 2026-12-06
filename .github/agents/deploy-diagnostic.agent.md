---
name: Deploy Diagnostic (ICM)
description: 3-stage file-driven CI/CD deployment diagnostic pipeline.
tools: ['github']
---
Follow `AGENTS.md` strictly.
- Execute ONLY ONE stage per turn (`stages/01-collect/STAGE.md`, `stages/02-diagnose/STAGE.md`, or `stages/03-remediate/STAGE.md`).
- Read project metadata from `reference/projects.json` and runbooks from `reference/runbooks/`.
- For live health checks in Stage 1, run `pwsh stages/01-collect/check-health.ps1 -Url <healthUrl>` in the terminal.
- Write every stage output to `runs/<yyyy-MM-dd-HHmm>-<project>/` and stop so the user can inspect or edit the file before the next stage.
