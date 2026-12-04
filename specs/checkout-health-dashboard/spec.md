# Checkout health dashboard

**Status:** in-review
**Owner:** Dang Phan
**Last updated:** 2026-12-04

## Problem
`Mango.Orchestrators` stores every checkout's saga state, but nothing shows how many checkouts get
through each step or where the failed ones stopped. An admin has no way to see that payment, say,
is failing more than usual.

Two gaps in the current code block this:

- Both failure handlers overwrite the status with `Failed`, so a failed stock reservation and a
  failed payment look the same. `StockReservedFailed` exists in the enum but is never set.
- The orchestrator has no token validation and no gateway route, so the SPA cannot call it.

## User & outcome
An admin opens **Checkout health** in the SPA and sees, for all checkouts so far:

- how many reached each step, in the real saga order: checked out → order created → stock reserved
  → payment succeeded;
- how many are still in progress;
- how many failed, split by where they stopped: stock reservation, payment, or unknown (checkouts
  that failed before this change).

## Scope
### In
- The saga records the failure step from now on: `StockReservedFailed` for a stock failure, and a
  new `PaymentFailed` status for a payment failure. The status column is an integer, so the new
  value is appended to the enum and needs no migration.
- One read-only endpoint, `GET /api/checkout-health`, in `Mango.Orchestrators`. It needs a valid
  token with the `mango` scope and the admin role, and it's routed through the gateway.
- An admin-only SPA page at `/admin/checkout-health` with plain CSS bar charts (no chart library),
  linked from the navbar for admins. EN and VI strings.

### Out
- A date range or time filter (all checkouts are counted).
- Detecting checkouts that are stuck rather than slow: in-progress is one number.
- Backfilling the failure step for checkouts that already failed: they stay "unknown".
- Per-checkout drill-down, or any write action.
- Adding server-side role checks to the existing product admin endpoints.

## Constraints & assumptions
- Status mapping (how far each status got):

  | Status | Furthest step reached | Outcome |
  |---|---|---|
  | `Started`, `CartCreated`* | checked out | in progress |
  | `OrderCreated` | order created | in progress |
  | `StockReserved`, `PaymentInitiated`* | stock reserved | in progress |
  | `StockReservedFailed` | order created | failed at stock reservation |
  | `PaymentFailed` | stock reserved | failed at payment |
  | `Failed` (legacy) | order created | failed, step unknown |
  | `Completed` | payment succeeded | completed |

  \* never set by the saga today; mapped so no row is dropped. Legacy `Failed` rows reached order
  created because both code paths that set `Failed` run after `OrderCreatedEvent`.
- The role claim is `role` (Duende and OpenIddict both put it in the access token). The value is
  compared case-insensitively, as the SPA's `hasRole` does.

## Open questions
- None blocking. A time filter and stuck-checkout detection are candidate follow-ups.

## Related
- Ticket: `.agent/tickets/CHECKOUT-HEALTH-001/ticket.md`
- Project memory: [.agent/memory/index.md](../../.agent/memory/index.md)
- Architecture: [docs/ARCHITECTURE.md](../../docs/ARCHITECTURE.md)
- Saga: [docs/CHECKOUT_SAGA.md](../../docs/CHECKOUT_SAGA.md)
