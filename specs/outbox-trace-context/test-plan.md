# Test plan

## Coverage strategy
Backend only; no frontend change. xUnit + Moq + Shouldly, EF InMemory as the projects already use
it. Spans are observed with an `ActivityListener` filtered on the test's own trace id, because
listeners are process-wide and xUnit runs test classes in parallel.

- `tests/Mango.Infrastructure.Tests/Outbox/OutboxMessageTests.cs` (new): capture in
  `OutboxMessage.Create` (AC-1, AC-2, AC-3).
- `tests/Mango.Infrastructure.Tests/Outbox/DbContextOutboxTests.cs`: the columns round-trip through
  `DbContextOutbox` and EF (AC-4).
- `tests/Mango.Infrastructure.Tests/Outbox/OutboxProcessorTests.cs`: the relay span, its parent,
  legacy and malformed rows, a failed attempt (AC-5, AC-6, AC-7). The mocked `IEventBus` records
  `Activity.Current` when it is called.
- `tests/Mango.Infrastructure.Tests/Outbox/OutboxTracingTests.cs` (new): `AddOutbox` plus an
  OpenTelemetry tracer provider with a recording processor; a span of the outbox source reaches it
  (AC-8). A real `TracerProvider` with the default sampler and an unsampled stored parent (AC-13);
  listeners that throw (AC-14). The class runs in its own non-parallel collection, because an
  `ActivitySource` takes the highest sampling result of all listeners in the process.
- `tests/EventBus.RabbitMQ.Tests/RabbitMQEventBusTracingTests.cs` (new, non-parallel): the bus under a
  real `TracerProvider` with an unrecorded current span injects that span's context (AC-13).
- `tests/EventBus.RabbitMQ.Tests`: the `traceparent` header and the publish span's kind
  (`RabbitMQEventBusPublishTests`, AC-9); the receive span's parent and kind
  (`RabbitMQEventBusTests`, AC-10). Unit tests construct no OpenTelemetry SDK, so the test sets the
  default propagator to the SDK's default (W3C trace context + baggage) first.
- AC-11: the existing `HasPendingModelChanges_When_ModelComparedWithLatestMigration_Then_ReturnsFalse`
  tests of ShoppingCart.API, Orders.API, Products.API and Payments.API, plus a new one for
  `SagaDbContext` (`tests/Services/Mango.Orchestrators.Tests/Data/SagaDbContextTests.cs`); and
  `dotnet ef migrations script <previous> AddOutboxTraceContext` per service, which must show only
  the two `ADD COLUMN` statements and the history insert.
- AC-12 needs the running stack: the lead's e2e verification below.

| AC    | Unit (xUnit) | Integration | Lint/Build | Manual |
|-------|--------------|-------------|------------|--------|
| AC-1  |      x       |             |            |        |
| AC-2  |      x       |             |            |        |
| AC-3  |      x       |             |            |        |
| AC-4  |      x       |             |            |        |
| AC-5  |      x       |             |            |        |
| AC-6  |      x       |             |            |        |
| AC-7  |      x       |             |            |        |
| AC-8  |      x       |             |            |        |
| AC-9  |      x       |             |            |        |
| AC-10 |      x       |             |            |        |
| AC-11 |      x       |             |      x     |        |
| AC-12 |              |             |            | x (lead e2e) |
| AC-13 |      x       |             |            |        |
| AC-14 |      x       |             |            |        |

## Scenarios
- Priority 1 (main flow): a row enqueued inside a span stores its context (AC-1, AC-4); the relay
  publishes it in a child of that span, so the bus's publish span and the consumer's receive span
  continue the trace (AC-5, AC-9, AC-10); on the stack, one trace id spans the five services
  (AC-12).
- Priority 2 (functional): no current span, a hierarchical id, an over-long `tracestate` (AC-2,
  AC-3); the source is registered with the host's tracer provider (AC-8); the migrations match the
  model (AC-11).
- Priority 3 (unhappy / edge): a row from before the migration and a malformed `trace_parent` still
  publish (AC-6); a failed or unroutable publish marks the relay span Error and is retried as
  before, a shutdown does not (AC-7); an unsampled stored parent keeps its trace id through the
  relay and the bus (AC-13); a throwing listener costs the span only, never the event (AC-14).

## Lead verification (AC-12, `lead e2e`)
The collector forwards logs, not traces, to Loki (`docs/OBSERVABILITY.md`), and every OTLP log
record keeps its `trace_id` as Loki structured metadata, so a `trace_id` filter shows which services
logged under one trace. Loki listens on `http://localhost:3100` (`ObservabilityExtensions.cs`); the
gateway on `https://localhost:7000` (`tests/e2e/support/env.ts`). The steps reuse the e2e checkout
flow of `tests/e2e/support/api.ts` (`emptyCart`, `findProductInStock`, `addToCart`, `checkOut`) with
the customer token that `auth.setup.ts` saves. Git Bash, from the repo root, stack running:

```bash
# 0. A fresh customer session (the token expires): run the e2e login setup only.
pnpm --dir tests/e2e exec playwright test --project=setup
SESSION=tests/e2e/.auth/customer.session.json
OIDC='import json,sys; d=json.load(open(sys.argv[1],encoding="utf-8")); u=next(json.loads(v) for k,v in d.items() if k.startswith("oidc.user:"))'
TOKEN=$(python -I -c "$OIDC; print(u['access_token'])" "$SESSION")
SUB=$(python -I -c "$OIDC; print(u['profile']['sub'])" "$SESSION")
GW=https://localhost:7000; AUTH="Authorization: Bearer $TOKEN"

# 1. Empty the cart, then add 1 unit of a product in stock.
for ID in $(curl -sk "$GW/api/carts/$SUB" -H "$AUTH" | python -I -c 'import json,sys; c=json.load(sys.stdin).get("data") or {}; print(" ".join(x["id"] for x in c.get("cartDetails",[])))'); do
  curl -sk -o /dev/null -X DELETE "$GW/api/carts/item/$ID" -H "$AUTH"; done
read PRODUCT_ID PRICE <<< "$(curl -sk "$GW/api/products?pageIndex=1&pageSize=20" -H "$AUTH" | python -I -c 'import json,sys; p=next(p for p in json.load(sys.stdin)["data"]["data"] if p["stock"]>=1); print(p["id"], p["price"])')"
curl -sk -X POST "$GW/api/carts" -H "$AUTH" -H "Content-Type: application/json" -d "{\"productId\":\"$PRODUCT_ID\",\"count\":1}"; echo

# 2. Check out under a known trace id.
TRACE_ID=$(python -I -c 'import secrets; print(secrets.token_hex(16))')
PARENT_SPAN=$(python -I -c 'import secrets; print(secrets.token_hex(8))')
curl -sk -X POST "$GW/api/carts/checkout" -H "$AUTH" -H "Content-Type: application/json" \
  -H "traceparent: 00-$TRACE_ID-$PARENT_SPAN-01" \
  -d "{\"discountTotal\":0,\"orderTotal\":$PRICE,\"firstName\":\"E2E\",\"lastName\":\"Customer\",\"pickupDate\":\"$(date -u -d '+1 day' +%Y-%m-%dT%H:%M:%SZ)\",\"phone\":\"111111111111\",\"email\":\"e2e.customer@example.com\",\"cardNumber\":\"4111111111111111\",\"cvv\":\"123\",\"expiryMonthYear\":\"12/30\",\"cartTotalItems\":1}"
echo; echo "trace id: $TRACE_ID"

# 3. About 30 s later (the saga, then the collector's 5 s batch): log lines per service in that trace.
curl -sG http://localhost:3100/loki/api/v1/query_range \
  --data-urlencode "query={service_name=~\".+\"} | trace_id=\"$TRACE_ID\"" \
  --data-urlencode "start=$(( $(date +%s) - 900 ))000000000" \
  --data-urlencode "limit=5000" \
| python -I -c 'import json,sys,collections; c=collections.Counter(); [c.update({s["stream"].get("service_name","?"): len(s["values"])}) for s in json.load(sys.stdin)["data"]["result"]]; print(dict(sorted(c.items())))'
```

- **Pass:** the counts include `shoppingcart-api`, `mango-saga-orchestrators`, `orders-api`,
  `products-api` and `payments-api` (`mango-gateway` may appear too). The checkout answers 200 with
  `{"data":true,…}`.
- **On `master` (before the fix):** only `shoppingcart-api` (and possibly `mango-gateway`).
- **Optional, visual:** Aspire dashboard → Traces → search the trace id: one trace with the
  `… outbox relay`, `… publish` (Producer) and `… receive` (Consumer) spans of all five services.
- The migration must have run first: each of the five services applies `AddOutboxTraceContext` on
  start, so restart them on the new build before the checkout.

## Risks
- Process-wide `ActivityListener`s and the global default propagator: tests filter spans by their
  own trace id, and the propagator they set is the one the SDK installs in every service.
- AC-12 depends on the shared dev databases accepting the new columns; the migrations only add
  nullable columns, so sibling branches and `master` keep running against them.
- Rows already in an outbox when the build changes publish under a new trace, once.
