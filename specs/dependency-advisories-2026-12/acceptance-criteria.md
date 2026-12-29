# Acceptance criteria

Each item is a checkable, observable statement. If it isn't testable, rewrite it.
Number ACs once; after approval, never renumber them; append new ones instead. Tick an AC (`[x]`)
only with cited evidence: a test name, or a command plus its output line. Write it on an indented
sub-item, with each test or command in backticks:

    - [x] AC-1: Given ..., when ..., then ...
      - Evidence: `dotnet test` -> Passed: 12. xUnit `Handle_When_Valid_Then_Saves`.

- [ ] AC-1: Given the solution after the change, when `dotnet list MangoAspire.sln package --vulnerable --include-transitive` runs, then all 31 projects report no vulnerable packages
- [ ] AC-2: Given the solution after the change, when it builds in Release, then there are 0 errors, no `NU1902`, `NU1903` or `NU1904` warning, and no warning that `master` lacks
- [ ] AC-3: Given the solution after the change, when the 11 .NET test projects and `dotnet format --verify-no-changes` run, then every test passes and format exits 0
- [ ] AC-4: Given the restored solution, when its resolved packages are listed, then EF Core and `Microsoft.AspNetCore.Identity.EntityFrameworkCore` are on 10.0.16 everywhere and `Microsoft.IdentityModel.Tokens` is on the same version per project as on `master`
- [ ] AC-5: Given the stack running with `IdentityType=Duende`, when the full e2e suite runs, then it has no failure that `master` lacks
- [ ] AC-6: Given the stack running with `IdentityType=OpenIddict`, when the e2e sign-in and sign-out tests run, then they pass
- [ ] AC-7: Given the dev machine and the CI build, when the .NET runtime version is read, then both use 11.0.1 or later
- [ ] AC-8: Given `Directory.Packages.props` and the stack memory, when a developer looks up the two new pins, then both say why the pin exists and when to remove it, and the memory says that runtime advisories need a patched runtime and freshly pulled base images

## Non-functional
- [ ] Security: no new endpoint, configuration or secret; the diff has no `.cs` file

## Out of scope (reminder)
- `axios` (Dependabot's #92), the CI audit gate, OpenIddict and EF Core 11 (SEC-DEPS-004), and packages
  without an advisory.
