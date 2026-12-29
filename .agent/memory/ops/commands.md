# Command Reference

The dev machine is **Windows 11 + PowerShell**. Helper scripts in `scripts/` are PowerShell; see
`.agent/tools/scripts.md` for the full catalogue.

## Dev scripts (`scripts/`)

- `pwsh ./scripts/bootstrap.ps1` — one-shot onboarding (restore, pnpm install, sync harness,
  start MCP).
- `pwsh ./scripts/run-app.ps1` — launch the Aspire AppHost.
- `pwsh ./scripts/build.ps1` · `test.ps1` · `format.ps1` · `ui.ps1` · `start-mcp.ps1`.
- `pwsh ./scripts/sync-agent-harness.ps1`: refresh the Copilot mirror from `.claude/`. `-Check` lints
  the harness (CI gate).
- `pwsh ./scripts/eval-skills.ps1 -Skill <name> -DryRun`: skill output evals (costs tokens; never in
  CI).
- Windows PowerShell 5.1 has no `pwsh`, so use `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/<x>.ps1`.
- 5.1 reads a BOM-less `.ps1` as ANSI, so keep scripts and Pester tests ASCII: an em dash in a
  string literal turns into a stray quote and breaks parsing.

## Backend (.NET)

- Restore: `dotnet restore MangoAspire.sln`
- Build all: `dotnet build MangoAspire.sln` · one project:
  `dotnet build src/Services/Products.API/Products.API.csproj`
- Run the Aspire host: `dotnet run --project src/Mango.AppHost/Mango.AppHost.csproj`
- Format: `dotnet format MangoAspire.sln` · verify:
  `dotnet format --verify-no-changes MangoAspire.sln`. The whole solution passes and CI runs it
  (CI-GATE-001). New `.cs` files need a UTF-8 BOM. Git Bash
  `sed -i` rewrites CRLF working files as LF: the commit is fine (`* text=auto`), but the verify
  then reports WHITESPACE on the working copy.
- Test all: `dotnet test MangoAspire.sln`
- One project: `dotnet test tests/Services/Products.API.Tests/Products.API.Tests.csproj`
- One method: `dotnet test <proj> --filter "FullyQualifiedName~ClassName.MethodName"`

## Frontend (pnpm, from the repo root — note `--dir`)

- Install: `pnpm install --dir src/UI/mango-ui`
- Dev: `pnpm --dir src/UI/mango-ui dev`
- Build: `pnpm --dir src/UI/mango-ui build`
- Lint: `pnpm --dir src/UI/mango-ui lint`

## End-to-end (Playwright, `tests/e2e`)

- Needs the stack running first (`scripts/run-app.ps1`); drives the installed Edge by default.
- Install: `pnpm install --dir tests/e2e` · run: `pnpm --dir tests/e2e test` · types:
  `pnpm --dir tests/e2e typecheck`. Side effects on the dev data: `tests/e2e/README.md`.

## Dependency security scan

- **CI gate (CI-GATE-002):** the `Dependency audit` job fails on a high or critical advisory in any NuGet
  package or in the SPA's production packages. Run it locally with
  `dotnet restore MangoAspire.sln "-warnaserror:NU1900,NU1903,NU1904"` and
  `pnpm --dir src/UI/mango-ui audit --prod --audit-level high`. Fix it with a bump. To accept a residual,
  document it in the domain memory, then name that one advisory: `<NuGetAuditSuppress Include="<advisory
  URL>" />` in `Directory.Packages.props`, or `pnpm.auditConfig.ignoreGhsas` in the SPA's `package.json`.
- NuGet (authoritative, includes transitives and SDK auto-references like the Aspire dashboard):
  `dotnet list MangoAspire.sln package --vulnerable --include-transitive`. Restore also surfaces
  these as `NU1902`–`NU1904` warnings, which fail only the CI gate above.
- **A clean NuGet scan does not cover the .NET runtime.** On .NET 10 and later, packages such as
  `Microsoft.Bcl.Cryptography` mostly forward to it, so also check `dotnet --list-runtimes` against the
  fixed version in the advisory. CI takes the newest 11.0.x. The Dockerfiles use floating `11.0-alpine`
  tags: build with `docker build --pull` (or `docker compose build --pull`), or an old cached base image
  is reused (SEC-DEPS-005).
- npm: `pnpm --dir src/UI/mango-ui audit` (`--json` for scripting). Treat it, not the Dependabot
  list, as the target — Dependabot deduplicates paths and has missed packages (SEC-DEPS-001).
