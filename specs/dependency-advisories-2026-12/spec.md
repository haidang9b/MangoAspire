# Dependency advisories, December 2026 patch round

**Status:** approved
**Owner:** Dang Phan
**Last updated:** 2026-12-29

## Problem

Security finding, severity **High**. `dotnet list MangoAspire.sln package --vulnerable
--include-transitive` on 2026-12-29 reports 23 of 31 projects with vulnerable packages. SEC-DEPS-003
left the same scan clean on 2026-12-05; these three have reached it since.

| Advisory | Severity | Package here | Fixed in | How it gets in | Exposure in this repo |
| --- | --- | --- | --- | --- | --- |
| GHSA-jhxf-6qff-p2jg (CVE-2026-128145): crafted JSON or CBOR burns CPU, denial of service without signing in | High, 7.5 | `Microsoft.Bcl.Cryptography` 10.0.2, 22 projects | 10.0.16 | `JwtBearer` / `OpenIdConnect` 11.0.0 → `Microsoft.IdentityModel.Tokens` | The advisory also covers the .NET runtime 11.0.0, fixed in 11.0.1. On .NET 10 and later the package forwards 20 of its 21 public types to the runtime, so **the runtime patch is the real protection** and the package bump mostly clears the scan |
| GHSA-r5w3-c3gf-w53h (CVE-2026-142212): a small YAML document crashes the process | High, 7.5 | `YamlDotNet` 18.1.0, `Mango.AppHost` only | 18.1.2 | `Aspire.Hosting.AppHost` 13.6.5 | Development orchestrator only; no service loads it and no code here parses YAML |
| GHSA-47j5-f64q-w7xc (CVE-2026-136581): passkey processing without limits, denial of service by a signed-in user | Moderate, 6.5 | `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.15, both identity providers and two test projects | 10.0.16 | Direct reference | No code here uses passkeys. The ASP.NET Core runtime 11.0.0 is affected too, fixed in 11.0.1 |

While these stand, the dependency-audit gate from CI-GATE-001 cannot be switched on: it would fail
every PR.

## User & outcome

- **Developers and the security lead:** the NuGet scan is clean again, so a new advisory stands out
  and the CI audit gate can follow.
- **Shoppers and admins:** nothing visible changes. Signing in, tokens and every page work as before
  under both identity providers.

## Scope

### In
- `Microsoft.Bcl.Cryptography` 10.0.16, pinned centrally and referenced by `Mango.Infrastructure`,
  which passes it on to every affected project.
- `YamlDotNet` 18.1.2, pinned centrally and referenced by `Mango.AppHost`.
- `Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.16, and the four
  `Microsoft.EntityFrameworkCore*` pins 10.0.15 → 10.0.16, which it requires.
- Confirm that the .NET runtime in use is 11.0.1 on the dev machine and in CI, and record how to
  refresh the container base images.
- Memory: the new pins, when to remove them, and that runtime advisories need a runtime patch.

### Out
- `axios` 1.21.1 (GHSA-26pv-57r2-4g6r, moderate): fixed separately by Dependabot's
  #92.
- The CI audit gate itself (CI-GATE-001 follow-up). This ticket removes what blocks it.
- OpenIddict's vendor advisories and the EF Core 11 lift (SEC-DEPS-004).
- Every other outdated package, including Aspire 17 and the other 11.0.0 → 11.0.1 packages: the scan
  reports no advisory for them.

## Constraints & assumptions

- **Technical impact.** Files: `Directory.Packages.props`, `Mango.Infrastructure.csproj`,
  `Mango.AppHost.csproj`, memory. No `.cs` file, endpoint, `DbContext`, migration, integration event
  or SPA change.
- **Three fixes were tried in throwaway copies on 2026-12-29:**

  | Option | Scan | Result |
  | --- | --- | --- |
  | **Pin `Microsoft.Bcl.Cryptography` only (chosen)** | 31 of 31 clean | Token validation stays on IdentityModel 8.19.2; builds with 0 errors |
  | Move IdentityModel to 8.26.0 | 31 of 31 clean | Also builds, but changes the token-validation library in every service, for no advisory of its own |
  | Turn on central transitive pinning | not reached | Restore fails (NU1109) on `Microsoft.Extensions.AI.Abstractions`, held at 10.5.0 for Semantic Kernel |

- Bumping `JwtBearer` to 11.0.1 does not help: it still asks for IdentityModel 8.19.2, which asks for
  `Microsoft.Bcl.Cryptography` 10.0.2.
- The two new pins are for packages we don't use directly, so each carries a comment saying why and
  when it can go: IdentityModel at 8.26.0 or later, and an Aspire release that asks for `YamlDotNet`
  18.1.2 or later.
- EF Core stays on 10.0.x (`.agent/memory/stack.md`).
- The Dockerfiles use the floating tags `aspnet:11.0-alpine` and `sdk:11.0-alpine`, so a rebuild picks
  up the runtime patch only when Docker pulls the newer image.
- **Edge cases.** Auth runs on both providers (Duende and OpenIddict), and both store users through
  the bumped Identity package, so both need a sign-in check.

## Open questions

None.

## Related
- Ticket: `.agent/tickets/SEC-DEPS-005/ticket.md`
- Precedent: `specs/dependency-updates-2026-12/` (SEC-DEPS-003)
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
