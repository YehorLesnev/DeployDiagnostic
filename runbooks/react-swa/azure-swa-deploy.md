# Azure Static Web Apps (React SPA) Deployment Runbook

## Output Location Not Found (`output_location`)
- **Symptoms:** `The app build failed to produce artifact folder: 'build'`, `Failed to find a default file in the app artifacts folder`, or `Could not find output_location`.
- **Cause:** Mismatch between bundler output directory and SWA workflow config. Vite outputs to `dist`; Create React App (CRA) outputs to `build`.
- **Fix:**
  1. Check `vite.config.ts` (`build.outDir`) or `package.json` build script.
  2. Update `output_location` in `.github/workflows/azure-static-web-apps-*.yml`:
     - Vite: `output_location: "dist"`
     - CRA: `output_location: "build"`
  3. If the React app lives in a subfolder (e.g., `client/`), set `app_location: "client"`.

## Expired or Invalid Deployment Token (401 / DeploymentClientError)
- **Symptoms:** `DeploymentClientError`, `401 Unauthorized`, `Invalid deployment token`, or `Failed to get deployment token`.
- **Cause:** `AZURE_STATIC_WEB_APPS_API_TOKEN_*` secret was rotated, deleted, or copied from a different Static Web App resource.
- **Fix:**
  1. Open **Azure Portal -> Static Web App -> Overview -> Manage deployment token**.
  2. Copy or reset the token.
  3. Update the matching secret in **GitHub Repo -> Settings -> Secrets and variables -> Actions**.

## Node Version Mismatch in Oryx Build
- **Symptoms:** `Unsupported engine`, `SyntaxError: Unexpected token`, `ReferenceError: structuredClone is not defined`, or `Oryx` selecting Node 16/18 for a Vite 6+ project.
- **Cause:** Azure SWA's Oryx builder defaults to an older Node runtime when no version is declared.
- **Fix:**
  1. Pin Node in `package.json`:
     ```json
     "engines": {
       "node": ">=20.0.0"
     }
     ```
  2. Or build in GitHub Actions first with `actions/setup-node@v4` and pass `skip_app_build: true` to `Azure/static-web-apps-deploy@v1` with `app_location: "dist"`.

## App Size Limit Exceeded
- **Symptoms:** `App size exceeds the maximum allowed size`, `250 MB`, or `500 MB` limit error during upload.
- **Cause:** Source maps, uncompressed media, or `node_modules` accidentally included in `output_location`.
- **Fix:**
  1. Ensure `output_location` points only to the compiled `dist` / `build` folder, not `/`.
  2. Disable production source maps (`build: { sourcemap: false }` in `vite.config.ts`) if bundle size is large.

## Live Site Shows Default Azure Placeholder or 404 on Client Routes
- **Symptoms:** Health check detects `"Your Azure Static Web App is live"` or deep links (e.g., `/dashboard`) return HTTP 404.
- **Cause:** First deployment never succeeded, or SPA fallback routing is missing.
- **Fix:**
  1. Confirm the latest `Azure/static-web-apps-deploy` job completed with status `Succeeded`.
  2. Add `public/staticwebapp.config.json` with a navigation fallback:
     ```json
     {
       "navigationFallback": {
         "rewrite": "/index.html",
         "exclude": ["/assets/*", "/*.{css,js,png,svg,ico}"]
       }
     }
     ```