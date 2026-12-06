# Azure Static Web Apps (React SPA) Runbook

## Output Location Not Found (`output_location`)
- **Symptom:** `The app build failed to produce artifact folder: 'build'` or `dist`.
- **Fix:** Vite outputs to `dist`; CRA outputs to `build`. Update `output_location` in `.github/workflows/azure-static-web-apps-*.yml`.

## Expired Deployment Token
- **Symptom:** `DeploymentClientError` / `401 Unauthorized` during `Azure/static-web-apps-deploy`.
- **Fix:** In Azure Portal → Static Web App → Overview → **Manage deployment token** → Reset token, then update the `AZURE_STATIC_WEB_APPS_API_TOKEN_*` GitHub Actions secret.

## Node Version Mismatch in Oryx
- **Symptom:** `Unsupported engine` or syntax error during `npm run build`.
- **Fix:** Set `"engines": { "node": ">=20.0.0" }` in `package.json` so Azure Oryx selects the matching Node runtime.