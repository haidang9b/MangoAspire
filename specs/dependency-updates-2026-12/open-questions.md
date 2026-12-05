# Open questions — Dependency updates since SEC-DEPS-002 (December 2026)

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

## OQ-1 — Should Duende IdentityServer move to the latest 7.4.x patch now, while REFACTOR-IDP-001 has not decided whether Duende stays?

**Owner:** security lead (repo owner) · **Outcome:** needs-decision · **Depends on:** REFACTOR-IDP-001 (undecided: keep one identity provider) · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — upgrade to 7.4.15 now)
**Traced to:** AC-9, AC-10

### Problem statement
`Identity.API` runs Duende IdentityServer 7.4.7, which NuGet marks deprecated. Decide whether to
patch it now or leave it until REFACTOR-IDP-001 decides whether Duende is removed.

### Background & business context
- Fact: `Directory.Packages.props:17-18` pins `Duende.IdentityServer` and
  `Duende.IdentityServer.AspNetIdentity` at 7.4.7 (file, 2026-12-05).
- Fact: on NuGet, 7.4.15 (published 2026-11-16) is the only 7.4.x release not deprecated; every
  superseded 7.4.x patch carries "CriticalBugs" (NuGet registration API, 2026-12-05).
- Fact: Duende's repository advisories list five that affect 7.4.7, all fixed in 7.4.15:
  GHSA-qqfr-626g-64rp (critical, DPoP proof key confusion), GHSA-mv65-jhg4-3qh6 (critical, mTLS
  self-signed certificate bypass), GHSA-mxv6-xwqj-ww2p (high, pushed authorization requests, fixed in
  7.4.13), GHSA-478v-p4g7-f7g4 (medium, `id_token_hint` validation) and GHSA-4xw7-58r7-8h6h (medium,
  session fixation with server-side sessions) (github.com/DuendeSoftware/products/security/advisories).
- Fact: none of the five is in the GitHub global advisory database (`GET /advisories/<id>` returns
  404), so `dotnet list MangoAspire.sln package --vulnerable --include-transitive` reports every
  project clean (scan, 2026-12-05).
- Fact: in this repo's configuration two of them apply. GHSA-mxv6: the PAR endpoint is on by
  default and `IdentityServerExtensions.cs` does not disable it. GHSA-478v: affects 7.3+ in the
  default configuration when a public client exists, and `mango-spa` is public with post-logout URIs
  (`Identity.API/sd.json`). DPoP, mTLS and server-side sessions are not configured, so the two
  criticals and GHSA-4xw7 do not apply.
- Fact: Duende is what `dotnet run` starts (launchSettings `https` profile sets `IdentityType:
  Duende`) and what `scripts/run-app.ps1` defaults to, so it is the provider the e2e suite uses.
- Fact: 7.4.15 targets net8.0/net9.0/net10.0 like 7.4.7; its only dependency change is
  `Microsoft.AspNetCore.Authentication.OpenIdConnect` ≥ 10.0.13 instead of ≥ 10.0.4 (NuGet).
- Goal: the default development identity provider carries no known advisory.

### Business impact
- Users / UX: None expected; a patch release keeps the sign-in and sign-out flows.
- Business process & revenue: None.
- Technical & data: two version pins; no schema or client-registration change.
- Operations & support: None.
- Compliance & risk: one high and one medium advisory apply to the running configuration today.
- Downstream: REFACTOR-IDP-001 (if it removes Duende, the bump goes with the project);
  `.agent/memory/domains/identity.md`.
- Cost of delay: the default dev provider keeps a known high-severity PAR weakness, and every
  `--deprecated` scan stays red until REFACTOR-IDP-001, which has no date.

### Assumptions & constraints
- Assumption: no client relies on behaviour that changed between 7.4.7 and 7.4.15 — confirm with the
  lead's e2e run (`tests/e2e/tests/auth.setup.ts` signs in against Duende).
- Constraint: Duende 8 is a major upgrade with a different licence key format (Duende licensing docs).
- Constraint: package versions live only in `Directory.Packages.props` (`AGENTS.md`).

### Available options
- **A — Upgrade to 7.4.15 now:** patch both pins. Pros: fixes all five advisories and the
  deprecation; a two-line change the e2e suite exercises. Cons: thrown away if REFACTOR-IDP-001
  removes Duende soon.
- **B — Wait for REFACTOR-IDP-001:** stay on 7.4.7. Pros: no work now. Cons: a known high advisory
  stays in the default dev provider for an open-ended period.
- **C — Move to Duende 8.0.11:** the newest line. Pros: longest support. Cons: major upgrade, new
  licence key format, larger regression surface, and it fixes nothing 7.4.15 does not.
- **D — Stay on 7.4.7 and disable the PAR endpoint:** the advisory's workaround. Pros: config only.
  Cons: changes `Identity.API` code, leaves GHSA-478v and the deprecation, still needs an upgrade later.

### Evaluation matrix
| Criterion | A | B | C | D |
|---|---|---|---|---|
| Risk / compliance (lower is better) | Low: all five fixed | High: high + medium advisory stay | Low: all fixed | Medium: one of the two applicable advisories stays |
| Development effort (lower is better) | Low: two pins | Low: none | High: major upgrade | Low: one option line |
| Regression risk (lower is better) | Low: same-line patch | Low: no change | High: breaking changes | Medium: turns off a protocol endpoint |
| Rework if Duende is removed (lower is better) | Low: two lines lost | Low: nothing lost | High: an upgrade lost | Medium: code plus a later upgrade |

Same for all: User experience (High: no visible change), Operational impact (Low).

**Trade-off:** A wins on risk and ties on effort and regression risk; B wins only on rework; risk
decides it because a high advisory applies to the default configuration today and REFACTOR-IDP-001
has no date.

### PO recommendation & rationale
**Recommend A.** Patching the same 7.4 line removes every known advisory for two lines of change and
keeps REFACTOR-IDP-001 free to choose either provider. Trade-off accepted: the two lines are wasted
if Duende is removed soon.

### Risks & dependencies
- REFACTOR-IDP-001 may remove Duende — mitigation: A is independent of it and cheap to discard.
- Duende deprecates every superseded patch, so 7.4.15 will show as deprecated when 7.4.16 ships —
  mitigation: record it in the identity memory so a future scan reads it correctly.

### Stakeholder decision / confirmation
- **Decides:** security lead (repo owner) · **Question:** Upgrade Duende to 7.4.15 now, independent of REFACTOR-IDP-001? · **Needed by:** before SEC-DEPS-003 ships
- **Until then:** the SPA lockfile fix and the SemanticKernel pin removal.

### Information gaps
- None.

## OQ-2 — With no Duende licence key configured, what licence position does the repository take?

**Owner:** repo owner (licensee) · **Outcome:** needs-decision · **Depends on:** REFACTOR-IDP-001 (removing Duende would make the question moot) · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — document the no-key, non-production position)
**Traced to:** AC-11

### Problem statement
`Identity.API` uses Duende IdentityServer, a commercially licensed product, and no licence key is
configured. Decide what the repository states and does about it.

### Background & business context
- Fact: the repo has no `LicenseKey` setting and no `Duende_License.key` file; `AddIdentityServer`
  sets only event options and `EmitStaticAudienceClaim`
  (`src/Services/Identity.API/Extensions/IdentityServerExtensions.cs`; repo-wide grep, 2026-12-05).
- Fact: Duende states IdentityServer is "free for development, testing and personal projects" and
  production use needs a licence. Without a key, v7 runs in trial mode: a warning at startup and an
  error log past 500 protocol requests, but "these thresholds are not enforced"
  (docs.duendesoftware.com/general/licensing).
- Fact: a v7 key is set through `options.LicenseKey` or a `Duende_License.key` file in the content
  root; configuration keys need v8 (same page).
- Fact: the Community Edition is free for for-profit organisations under USD 1M projected revenue
  (and under USD 3M capital) and for non-profits under a USD 1M budget, after an application; no
  licence is needed for evaluation, development, test environments or personal projects
  (duendesoftware.com/products/communityedition).
- Fact: the repository is MIT-licensed (`README.md`) and OpenIddict (Apache-2.0) is a supported
  alternative selected by `IdentityType` (`src/Mango.AppHost/AppHost.cs`; backlog §17).
- Goal: the repository's use of Duende stays inside Duende's licence terms.

### Business impact
- Users / UX: None.
- Business process & revenue: a paid licence applies only to organisations above the Community
  Edition thresholds that run Duende in production.
- Technical & data: none for documentation; a key path in code for options B and C.
- Operations & support: trial-mode warnings and errors in `Identity.API` logs.
- Compliance & risk: licence compliance for any production deployment of `Identity.API`.
- Downstream: `docs/architecture/overview.md`, `.agent/memory/domains/identity.md`, REFACTOR-IDP-001.
- Cost of delay: low while the repo runs only locally; someone deploying `Identity.API` to production
  without knowing the terms would breach them.

### Assumptions & constraints
- Assumption: no production deployment of `Identity.API` is planned; the repository runs for
  development, testing and learning only — confirm with the repo owner.
- Constraint: IdentityServer 7 does not bind the key from `IConfiguration` itself; the app must set
  `options.LicenseKey` (from a secret) or ship a `Duende_License.key` file (Duende licensing docs).
- Constraint: secrets come from environment variables or local settings and are never committed
  (`.claude/rules/backend.md`).

### Available options
- **A — Document the position, no key:** the docs and identity memory state that no key is
  configured, that Duende allows this for development, testing and personal projects, and that a
  production deployment needs a key (Community Edition if eligible) or `IdentityType=OpenIddict`.
  Pros: no code, accurate. Cons: relies on readers; trial-mode log noise stays.
- **B — Wire an optional key now:** read a key from a secret into `options.LicenseKey`, plus docs.
  Pros: a ready production path. Cons: code and secret handling for a key nobody holds; v8 replaces
  the mechanism.
- **C — Apply for a Community Edition key and configure it:** Pros: no trial warnings; compliant in
  production. Cons: needs the owner's application with organisation details, plus key management, for
  a repo that does not run in production.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Risk / compliance (lower is better) | Low: compliant under the assumption that no production deployment of `Identity.API` is planned; the docs name what production needs | Low: compliant once a key exists | Low: compliant everywhere |
| Development effort (lower is better) | Low: two doc paragraphs | Medium: options code, secret wiring | Medium: application, key storage |
| Operational impact (lower is better) | Low: log noise only | Medium: a secret to manage | Medium: a key to manage and renew |
| Rework if Duende is removed or moves to v8 (lower is better) | Low: delete a paragraph | Medium: code replaced by v8 config | Medium: v7 key unusable on v8 |

Same for all: User experience (High: no visible change), Business value (Medium).

**Trade-off:** A wins on effort, operations and rework; B and C win only if a production deployment
is planned; compliance decides it, and with no production use A is compliant today.

### PO recommendation & rationale
**Recommend A.** Duende's terms allow keyless use for development, testing and personal projects,
which is how this repository runs; writing that down, together with what production needs, settles
the question without code or secrets. Trade-off accepted: trial-mode log lines stay.

### Risks & dependencies
- A future production deployment could miss the note — mitigation: state it beside the identity
  provider switch in `docs/architecture/overview.md`, where a deployer reads.
- REFACTOR-IDP-001 may remove Duende — mitigation: the note goes with the provider.

### Stakeholder decision / confirmation
- **Decides:** repo owner as licensee (legal) · **Question:** Keep Duende keyless for non-production use and document what production needs? · **Needed by:** before any production deployment of `Identity.API`
- **Until then:** everything else in this ticket.

### Information gaps
- None. Whether a production deployment is planned is an Assumption (above) for the repo owner to
  confirm, not a gap.

## OQ-3 — Should the xunit.v3 migration happen in this ticket or in its own ticket?

**Owner:** PO (repo owner) · **Outcome:** recommended · **Depends on:** none · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (B — split into its own chore ticket)
**Traced to:** AC-12

### Problem statement
`xunit` 2.9.3 is deprecated as "Legacy" in favour of xunit.v3. Decide whether the migration ships in
this security ticket or in a separate chore ticket.

### Background & business context
- Fact: `dotnet list MangoAspire.sln package --deprecated` lists `xunit` 2.9.3 ("Legacy", alternative
  `xunit.v3`) in 9 test projects; no advisory is attached (scan, 2026-12-05).
- Fact: the tests use little of xunit: `[Fact]` / `[Theory]` (423 attribute lines), one
  `TheoryData` + `MemberData`, one `[Collection]` / `[CollectionDefinition]`, two
  `Assert.ThrowsAsync`; no `IAsyncLifetime`, `ITestOutputHelper`, fixtures or `async void`
  (grep of `tests/`, 2026-12-05).
- Fact: v3 needs `xunit` → `xunit.v3`, `<OutputType>Exe</OutputType>` in every test project, and
  `xunit.runner.visualstudio` ≥ 3.0.0 (xunit.net v3 migration guide); the repo already has 3.1.5.
- Fact: six tickets run in parallel today, and `Directory.Packages.props` and the test projects are
  shared files (lead brief, 2026-12-05).
- Fact: SEC-DEPS-001 and SEC-DEPS-002 kept unrelated modernisation out of security fixes (their
  Decisions).
- Goal: a dependency scan that only shows real findings, without slowing the security fix.

### Business impact
- Users / UX: None.
- Business process & revenue: None.
- Technical & data: 9 test projects and `Directory.Packages.props`; test output format changes.
- Operations & support: `.claude/skills/run-tests` and `create-unit-test` mention xunit and may need a
  line each.
- Compliance & risk: None; "Legacy" is not a vulnerability.
- Downstream: every parallel ticket that adds tests; the run-tests and create-unit-test skills.
- Cost of delay: the `--deprecated` scan keeps one known, harmless line.

### Assumptions & constraints
- Assumption: the migration is small (about an hour plus a full test run) given the API use above —
  confirm in the follow-up ticket's first step.
- Constraint: keep changes minimal and local (`AGENTS.md`).

### Available options
- **A — Migrate in this ticket:** Pros: the deprecation scan goes fully clean now. Cons: touches 9
  test projects that parallel tickets are editing; mixes a test-framework change into a security fix.
- **B — Split into its own chore ticket (`CHORE-XUNIT3-001`, `not_started`, with the plan):** run it
  after the parallel batch merges. Pros: no conflicts; reviewable on its own. Cons: the Legacy line
  stays for a while.
- **C — Defer with no ticket:** accept the Legacy flag. Pros: no work. Cons: the plan is lost and the
  backlog item reappears.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | Medium: clean scan now | Medium: clean scan later | Low: nothing changes |
| Development effort (lower is better) | Low: small migration | Low: same migration, later | Low: none |
| Operational impact (lower is better) | High: conflicts with parallel test edits | Low: runs alone | Low: none |
| Risk / compliance (lower is better) | Medium: framework change inside a security fix | Low: isolated change | Low: no change |

Same for all: User experience (High: no visible change), Technical feasibility (High).

**Trade-off:** A wins on business value; B wins on operational impact and risk; operational impact
decides it because six tickets are editing shared files now, and a small change can wait a day.

### PO recommendation & rationale
**Recommend B.** The migration is small but touches every test project while parallel tickets add
tests; a separate chore keeps this security fix narrow and the migration reviewable. Trade-off
accepted: the Legacy line stays in the scan until the chore runs.

### Risks & dependencies
- New tests written meanwhile use v2 APIs — mitigation: the usage above is v3-compatible; the chore
  re-greps before migrating.

### Stakeholder decision / confirmation
- **Decides:** PO (repo owner) · **Question:** Split the xunit.v3 migration into its own chore ticket? · **Needed by:** before SEC-DEPS-003 ships
- **Until then:** everything else in this ticket.

### Information gaps
- None.

## OQ-4 — How do we handle the OpenIddict 7.6.0 advisories, whose fix needs EF Core 11 and Quartz 4?

**Owner:** security lead (repo owner) · **Outcome:** needs-decision · **Depends on:** DOTNET11-001 blk-1 (EF Core held on 10.0.x) · **Status:** decided — the user (repo owner, acting PO), 2026-12-05, Claude Code lead session: "auto approved, auto choice": adopt the PO recommendation (A — record a residual and split the fix into SEC-DEPS-004)
**Traced to:** AC-13

### Problem statement
`OpenIdentity.App` runs OpenIddict 7.6.0, which five vendor advisories affect. The only fixed version
cannot be installed without lifting the EF Core hold and moving Quartz to 4. Decide whether to do that
here, record a residual, or something else.

### Background & business context
- Fact: `Directory.Packages.props` pins `OpenIddict.*` at 7.6.0 and `Quartz.Extensions.Hosting` at
  3.19.0 (file, 2026-12-05).
- Fact: OpenIddict's repository advisories affecting 7.6.0: GHSA-9g9r-8cxh-q5wq (high, RCE in
  `OpenIddict.Client.SystemIntegration`, fixed 7.10.0), GHSA-46m5-h4wg-43f6 (medium, refresh-token
  rotation race, 7.10.0), GHSA-7rcv-637m-gmc3 (medium, token invalidation race, 7.10.1),
  GHSA-cxgj-hwwh-855g (medium, authorization entry validation, 7.9.0), GHSA-925x-4h4v-2792 (medium,
  client assertion audience, 7.7) (github.com/openiddict/openiddict-core/security/advisories). None
  is in the GitHub global database (404), so NuGet audit is silent.
- Fact: exposure here. `OpenIdentity.App` registers only `AddCore`, `AddServer` and `AddValidation`
  (`Extensions/WebApplicationBuilderExtensions.cs`), so the client system integration (GHSA-9g9r) is
  present as a transitive package but never configured; `EnableAuthorizationEntryValidation`
  (GHSA-cxgj) is not set; there is one server and no client assertions (GHSA-925x). The two races
  (GHSA-46m5, GHSA-7rcv) apply, since rolling refresh tokens are on, but need a request timed against
  the legitimate client's own (advisory text).
- Fact: `OpenIddict.EntityFrameworkCore` ≥ 7.9.0 has a net11.0 dependency group requiring
  `Microsoft.EntityFrameworkCore.Relational` ≥ 11.0.0, and `OpenIddict.Quartz` ≥ 7.7.0 requires
  `Quartz` ≥ 4 (NuGet registration, 2026-12-05).
- Fact: EF Core is held on 10.0.x until Npgsql's EF provider and `EFCore.NamingConventions` ship 11
  (`.agent/memory/stack.md`; DOTNET11-001 blk-1). `dotnet list --outdated` now shows both at 11.0.0
  stable (2026-12-05).
- Goal: no exploitable advisory in either identity provider, without an unplanned EF Core migration
  inside a dependency patch.

### Business impact
- Users / UX: None for options A and D; option B touches every service's data access.
- Business process & revenue: None.
- Technical & data: option B moves 8 `DbContext`s to EF Core 11 and the OpenIddict Quartz jobs to
  Quartz 4.
- Operations & support: None.
- Compliance & risk: two medium race conditions stay in the residual until the follow-up.
- Downstream: DOTNET11-001 blk-1, `.agent/memory/stack.md`, `.agent/memory/domains/identity.md`,
  every service's EF packages, parallel tickets editing `Directory.Packages.props`.
- Cost of delay: the two races stay exploitable in theory; the other three need configuration this
  repo does not have.

### Assumptions & constraints
- Assumption: no one runs `OpenIdentity.App` where an attacker can time refresh requests against a
  victim's client — confirm with the repo owner (same non-production assumption as OQ-2).
- Constraint: OpenIddict packages must share one version; mixing a 7.10.1 core with an older EF store
  is unsupported (OpenIddict publishes them as one release train).
- Constraint: keep changes minimal; hotspot files are shared with parallel tickets (lead brief).

### Available options
- **A — Record a residual and split the fix into `SEC-DEPS-004`:** document each advisory's exposure
  and the EF Core 11 / Quartz 4 blocker; the new ticket lifts the EF Core hold, then moves OpenIddict
  to 7.10.1 and Quartz to 4. Pros: honest record now, focused follow-up. Cons: two medium races stay
  until it ships.
- **B — Do it all in this ticket:** EF Core 11 for every service, OpenIddict 7.10.1, Quartz 4. Pros:
  everything fixed at once. Cons: large, touches every service and the shared props file during a
  parallel run, far beyond a dependency patch.
- **C — Mix versions:** OpenIddict 7.10.1 with an older EF store package and Quartz 3. Pros: no EF
  Core 11. Cons: unsupported combination; risk of runtime breakage in token storage.
- **D — Accept indefinitely, no ticket:** Pros: no work. Cons: the fix is forgotten.

### Evaluation matrix
| Criterion | A | B | C | D |
|---|---|---|---|---|
| Risk / compliance (lower is better) | Medium: two hard-to-time races stay for now | Low: all fixed | High: unsupported mix | High: races stay with no plan |
| Development effort (lower is better) | Low: docs and a ticket | High: EF Core 11 across 8 contexts plus Quartz 4 | Medium: manual version juggling | Low: none |
| Regression risk (lower is better) | Low: no code change | High: data access everywhere | High: token store mismatch | Low: no change |
| Operational impact (lower is better) | Low: none | High: conflicts with parallel tickets | Medium: brittle restore | Low: none |

Same for all: User experience (High while nothing breaks).

**Trade-off:** B wins on risk; A wins on effort, regression risk and operational impact; risk
decides only if the residual is exploitable, and here the applicable advisories need precise request
timing, so a focused follow-up beats a large change inside a parallel run.

### PO recommendation & rationale
**Recommend A.** The exploitable part is two medium races that need precise timing, while the only
fix drags EF Core 11 into every service; recording the residual and filing a dedicated ticket keeps
this patch small and makes the EF Core lift a planned change. Trade-off accepted: two medium
advisories stay open until SEC-DEPS-004 ships.

### Risks & dependencies
- DOTNET11-001 blk-1 (EF Core 11 hold) — its unblock condition now looks met; SEC-DEPS-004 confirms
  it first.
- OpenIddict ships more fixes meanwhile — mitigation: SEC-DEPS-004 re-reads the advisory list.

### Stakeholder decision / confirmation
- **Decides:** security lead (repo owner) · **Question:** Record the OpenIddict advisories as a residual and fix them in SEC-DEPS-004 after the EF Core 11 lift? · **Needed by:** before SEC-DEPS-003 ships
- **Until then:** everything else in this ticket.

### Information gaps
- None (the exposure question is recorded as an Assumption for the repo owner to confirm).
