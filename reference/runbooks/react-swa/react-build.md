# React / Vite / TypeScript CI Build Runbook

## Lockfile Out of Sync (`npm ci` / `EUSAGE`)
- **Symptoms:** `npm error code EUSAGE`, `npm ci can only install packages when your package.json and package-lock.json are in sync`, or `ERR_PNPM_OUTDATED_LOCKFILE`.
- **Cause:** `package.json` was edited without regenerating and committing the lockfile.
- **Fix:** Run `npm install` (or `pnpm install`) locally and commit the updated `package-lock.json` / `pnpm-lock.yaml`.

## TypeScript Compilation Failure (`tsc` / `TSxxxx`)
- **Symptoms:** `error TS2307: Cannot find module`, `error TS2322: Type ... is not assignable`, `error TS6133: ... is declared but its value is never read`.
- **Cause:** Strict TypeScript checks run in `npm run build` (`tsc -b && vite build`) even though `vite dev` skips type-checking locally.
- **Fix:**
  1. Run `npx tsc --noEmit` locally to reproduce all type errors.
  2. Fix missing `@types/*` devDependencies or unused variables before pushing.

## Case-Sensitive Import Paths (Linux Runner vs Windows/macOS)
- **Symptoms:** `Could not resolve "./components/Header"` or `ENOENT` on Linux CI when the build passes on Windows/macOS.
- **Cause:** GitHub Actions runs on case-sensitive Linux (`ubuntu-latest`), whereas Windows and default macOS filesystems are case-insensitive.
- **Fix:** Match the exact filename casing in every `import` statement (e.g., `Header.tsx` vs `header.tsx`) and check with `git ls-files`.

## Missing Build-Time Environment Variables (`VITE_*` / `REACT_APP_*`)
- **Symptoms:** Build succeeds or fails at config validation, or the live SPA calls `undefined/api/...`.
- **Cause:** Vite and CRA inline environment variables at **build time**, not runtime. Azure SWA Application Settings do not automatically inject into static builds unless passed to the GitHub Actions build step.
- **Fix:** Pass required public variables under `env:` on the `Azure/static-web-apps-deploy` step in `.github/workflows/azure-static-web-apps-*.yml`:
  ```yaml
  env:
    VITE_API_BASE_URL: ${{ vars.VITE_API_BASE_URL }}
    