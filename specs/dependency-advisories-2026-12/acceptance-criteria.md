# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [x] AC-1: Given the solution after the change, when `dotnet list MangoAspire.sln package --vulnerable --include-transitive` runs, then all 31 projects report no vulnerable packages
  - Evidence: `dotnet list MangoAspire.sln package --vulnerable --include-transitive` (2026-12-29) -> 31 × "has no vulnerable packages", 0 projects with vulnerable packages (before: 8 and 23).
- [x] AC-2: Given the solution after the change, when it builds in Release, then there are 0 errors, no `NU1902`, `NU1903` or `NU1904` warning, and no warning that `master` lacks
  - Evidence: `dotnet build MangoAspire.sln -c Release --no-incremental` -> "99 Warning(s)", "0 Error(s)"; `master` built in a separate copy -> "153 Warning(s)". Distinct warnings compared by file, code and text: 0 new; the 27 gone are 23 `NU1903` and 4 `NU1902`; no `NU190x` left.
- [x] AC-3: Given the solution after the change, when the 11 .NET test projects and `dotnet format --verify-no-changes` run, then every test passes and format exits 0
  - Evidence: `dotnet test` per project, Release -> 11 projects, 1,309 passed, 0 failed. `dotnet format MangoAspire.sln --verify-no-changes --no-restore` -> exit 0.
- [x] AC-4: Given the restored solution, when its resolved packages are listed, then EF Core and `Microsoft.AspNetCore.Identity.EntityFrameworkCore` are on 10.0.16 everywhere and `Microsoft.IdentityModel.Tokens` is on the same version per project as on `master`
  - Evidence: `project.assets.json` of all 31 projects compared with `master`: `Microsoft.EntityFrameworkCore` 10.0.16 in 22 of 22, `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.16 in 4 of 4, `Microsoft.IdentityModel.Tokens` unchanged (8.19.2 in 21, 8.21.0 in 1). The only other changes are EF Core's own 10.0.16 dependencies and the two new pins.
- [x] AC-5: Given the stack running with `IdentityType=Duende`, when the full e2e suite runs, then it has no failure that `master` lacks
  - Evidence: `playwright test` on Duende, all 121 tests in two runs: 119 passed; the 2 failures are `cart-toast.spec.ts` "stacks at most three toasts, newest at the bottom" and "keeps each toast on its own timer", the same two with the same error as on `master`.
- [x] AC-6: Given the stack running with `IdentityType=OpenIddict`, when the e2e sign-in and sign-out tests run, then they pass
  - Evidence: `playwright test auth-logout identity-pages token-audience mango-web checkout-health` with `--IdentityType OpenIddict` -> 15 passed, including both sign-ins, "signs out at the identity provider and returns to the SPA signed out" and a real checkout. The saved session names `https://localhost:7101`, OpenIddict's address.
- [x] AC-7: Given the dev machine and the CI build, when the .NET runtime version is read, then both use 11.0.1 or later
  - Evidence: Dev machine: the running services on both providers loaded `Microsoft.NETCore.App\11.0.1\coreclr.dll`. CI: `gh run view --log` of `build.yml` on `master` -> "SDK with version '11.0.101'", which carries runtime 11.0.1.
- [x] AC-8: Given `Directory.Packages.props` and the stack memory, when a developer looks up the two new pins, then both say why the pin exists and when to remove it, and the memory says that runtime advisories need a patched runtime and freshly pulled base images
  - Evidence: `Directory.Packages.props`, "Security pins" comments; `.agent/memory/stack.md`, "Two security pins for transitive packages"; `.agent/memory/ops/commands.md`, "A clean NuGet scan does not cover the .NET runtime" (read back 2026-12-29).

## Non-functional
- [x] Security: no new endpoint, configuration or secret; the diff has no `.cs` file
  - Evidence: `git diff --name-only origin/master` -> package pins, two project files, docs, memory, spec and tickets; no `.cs` file.

## Out of scope (reminder)
- `axios` (Dependabot's #92), the CI audit gate, OpenIddict and EF Core 11 (SEC-DEPS-004), and packages
  without an advisory.
