# Open questions — Dead-code removal and Vertical Slice rule compliance

One `## OQ-n` block per `OQ-n` line in [spec.md](spec.md), written with the `analyze-open-questions`
skill. Keep a block after its question is decided; never renumber. Delete this file if the spec has no
open questions.

Both questions were decided by the implementing agent under the lead's pre-authorisation: the user's
2026-12-06 instruction has the lead orchestrate these tickets end to end, with agents choosing
options themselves and the lead approving the plan. The lead confirms them at plan approval.

## OQ-1 — How should the vendored Bootstrap and jQuery libraries in Mango.Web, Identity.API and OpenIdentity.App be managed?

**Owner:** lead · **Outcome:** recommended · **Depends on:** none · **Status:** decided — lead (pre-authorised under the user's 2026-12-06 instruction), 2026-12-06, REFACTOR-VSA-001 brief: delete the unused copies; Mango.Web loads jQuery 3.7.1, jquery-validation 1.22.1 and jquery-validation-unobtrusive 4.0.0 from jsDelivr with SRI
**Traced to:** AC-4, AC-5, AC-6

### Problem statement
The backlog asks for libman, a CDN with SRI, or deletion. Which one decides what Mango.Web's pages
load and whether these apps gain a build step, while REFACTOR-WEB-001 and REFACTOR-IDP-001 (retire
Mango.Web, keep one identity provider) are still undecided.

### Background & business context
- Fact: each app holds 57 vendored files (Bootstrap 5.1.0, jQuery 3.6.0, jquery-validation 1.17.0,
  unobtrusive 4.0.0) and no `libman.json` (`git ls-files src | grep wwwroot/lib`).
- Fact: all three `_Layout.cshtml` load Bootstrap 5.3.3 and Font Awesome 6.5.0 from jsDelivr and
  cdnjs with `integrity`; no view loads the vendored Bootstrap.
- Fact: Identity.API and OpenIdentity.App load no vendored file; their
  `_ValidationScriptsPartial.cshtml` is rendered by no view (`git grep _ValidationScriptsPartial`).
- Fact: Mango.Web loads the vendored jQuery (`Views/Shared/_Layout.cshtml:125`, used by `site.js`'s
  datetimepicker and chat widget) and jquery-validation plus unobtrusive in four views.
- Fact: OSV lists four advisories for jquery-validation 1.17.0 (CVE-2021-21252, CVE-2021-43306,
  CVE-2022-31147, CVE-2025-3573) and none for 1.22.1, jQuery 3.6.0/3.7.1 or unobtrusive 4.0.0.
- Fact: `site.js` (bootstrap-datetimepicker, 2012) calls `$.proxy` and other jQuery 3 APIs.
- Goal: no stale copies in git, patched libraries, and identity pages that look and work the same.

### Business impact
- Users / UX: none on the identity pages (they never loaded these files); none intended on Mango.Web.
- Business process & revenue: none.
- Technical & data: 171 files leave git; Mango.Web's pages gain a runtime dependency on jsDelivr
  for three scripts, which they already have for Bootstrap.
- Operations & support: none.
- Compliance & risk: the loaded jquery-validation has a published XSS and three ReDoS advisories.
- Downstream: `.agent/memory/domains/ui-web.md`; e2e signs in through the identity pages.
- Cost of delay: the advisories stay on Mango.Web's admin product forms.

### Assumptions & constraints
- Assumption: Mango.Web is only run where jsDelivr is reachable, as its Bootstrap already requires —
  confirm with the lead.
- Constraint: do not delete Mango.Web or Identity.API (lead brief).
- Constraint: respect what each app's CSP allows; only Identity.API sends one, and it is not
  affected because nothing new is loaded there.

### Available options
- **A — CDN with SRI for Mango.Web, delete everything unused:** Mango.Web's layout and validation
  partial point at jsDelivr with `integrity` and `crossorigin`, like its Bootstrap. Pros: no build
  step, no new package, one pattern for every front-end asset, patched versions. Cons: needs
  jsDelivr at run time; SRI hashes must be updated by hand on upgrade.
- **B — LibMan restore at build:** `libman.json` per app, `Microsoft.Web.LibraryManager.Build`
  restores into an ignored `wwwroot/lib`. Pros: files served locally; versions in one manifest.
  Cons: a new NuGet package in central management, a network fetch inside every `dotnet build` and
  Docker build, and Bootstrap would still come from the CDN in the layouts.
- **C — keep vendoring, upgrade in place:** replace the files with current versions. Pros: no network
  at run time. Cons: keeps copies in git with no manifest, the original complaint.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | High: removes 171 files and the advisories | High: same | Medium: advisories fixed, copies stay |
| Technical feasibility | High: two Razor files | Medium: package, build target, Dockerfiles | High: copy files |
| Operational impact (lower is better) | Low: same dependency Bootstrap has | Medium: build needs the network | Low |
| Development effort (lower is better) | Low | Medium | Low |
| Risk / compliance (lower is better) | Low: SRI pins the bytes | Low | Medium: no manifest, drifts again |

Same for all: user experience (Low change).

**Trade-off:** A wins on effort, consistency and operational impact; B wins only on serving files
locally, which these layouts already give up for Bootstrap; consistency decides it because one
loading pattern per app is what keeps the next upgrade simple.

### PO recommendation & rationale
**Recommend A.** It removes every stale copy, fixes the advisories with two small Razor edits, and
matches how the same layouts already load Bootstrap and Font Awesome. Trade-off accepted: Mango.Web
needs jsDelivr at run time for three more scripts, and SRI hashes are updated by hand.

### Risks & dependencies
- jsDelivr unreachable — mitigation: already a hard dependency for Bootstrap; server-side validation
  still runs.
- jquery-validation 1.17 → 1.22 behaviour change — mitigation: same major API; the lead's e2e and a
  manual Mango.Web product form check.
- REFACTOR-WEB-001 may delete Mango.Web — mitigation: none needed; nothing here blocks it.

### Stakeholder decision / confirmation
- **Decides:** lead, under the user's 2026-12-06 instruction · **Question:** load Mango.Web's
  jQuery and validation from jsDelivr with SRI and delete all vendored copies? · **Needed by:** plan
  approval
- **Until then:** the deletions in the identity apps, which no option would undo.

### Information gaps
- None.

## OQ-2 — What should the `RemoveCoupon` validator check, given the command carries no data?

**Owner:** lead · **Outcome:** recommended · **Depends on:** none · **Status:** decided — lead (pre-authorised under the user's 2026-12-06 instruction), 2026-12-06, REFACTOR-VSA-001 brief: the route sets `UserId` from `ICurrentUserContext` and the validator requires it
**Traced to:** AC-10

### Problem statement
The rule asks every command to have a validator, but `RemoveCoupon.Command` is empty: the handler
reads the user from `ICurrentUserContext`. The choice decides whether the validator checks anything.

### Background & business context
- Fact: `RemoveCoupon.Command` has no members; the handler injects `ICurrentUserContext` and
  throws `DataVerificationException("Cart not found")` when no cart matches the user
  (`ShoppingCart.API/Features/Carts/RemoveCoupon.cs`).
- Fact: Orders' `GetUserOrders` and `GetOrderById` take `UserId` in the request, set by the route
  from `ICurrentUserContext` (`Orders.API/Routes/OrderEndpoints.cs`).
- Fact: validators are registered scoped by `AddValidatorsFromAssembly`, and no validator in the
  repository injects a service.
- Goal: a validator that rejects a request the handler cannot serve, in a shape the codebase already
  uses.

### Business impact
- Users / UX: a token with no user id gets a validation 400 instead of "Cart not found" (also 400).
- Business process & revenue: none.
- Technical & data: the command's shape changes; only the route builds it.
- Operations & support: none.
- Compliance & risk: none; the user id still comes from the token, never from the request.
- Downstream: `RemoveCouponTests`; the SPA is unaffected (same route, no body).
- Cost of delay: the rule stays broken for this command.

### Assumptions & constraints
- Constraint: no new pattern unasked (`AGENTS.md`).

### Available options
- **A — `UserId` on the command, set by the route:** validator `UserId` not empty; the handler uses
  `request.UserId`. Pros: a pure validator, explicit input, the Orders query shape. Cons: touches the
  route, handler and test.
- **B — validator injects `ICurrentUserContext`:** command, route and handler unchanged. Pros:
  smallest diff. Cons: a validator with a service dependency, which nothing else does.
- **C — empty validator:** satisfies the rule's letter. Pros: trivial. Cons: validates nothing.

### Evaluation matrix
| Criterion | A | B | C |
|---|---|---|---|
| Business value | Medium: rejects a request it cannot serve | Medium: same | Low: none |
| Technical feasibility | High | High | High |
| Development effort (lower is better) | Low: route, handler, test | Low: one class | Low |
| Risk / compliance (lower is better) | Low: existing shape | Medium: new pattern | Low |

Same for all: user experience (Low change), operational impact (Low).

**Trade-off:** A wins on following an existing shape; B wins on diff size; C only on effort.
Consistency decides it because the brief forbids new patterns and a validator should validate.

### PO recommendation & rationale
**Recommend A.** The validator then checks real input, and the command reads like Orders' user
queries. Trade-off accepted: three files change instead of one.

### Risks & dependencies
- A caller sets someone else's `UserId` — mitigation: the route builds the command from the token;
  `DELETE /api/carts/coupon` takes no body.

### Stakeholder decision / confirmation
- **Decides:** lead, under the user's 2026-12-06 instruction · **Question:** move the user id into
  `RemoveCoupon.Command` and validate it? · **Needed by:** plan approval
- **Until then:** nothing.

### Information gaps
- None.
