# Frontend State Management

The `mango-ui` project purposefully avoids heavy monolithic global state management libraries (e.g., Redux Toolkit) in favor of the **React Context API** backed by custom hooks.

## Key Context Providers
Our state is broadly distributed into specific concern providers wrapped around the root `App.tsx`:
- **`AuthProvider`**: Manages the OpenID Connect (OIDC) authentication process and user claims.
- **`CartProvider`**: Manages the user's localized state for their shopping cart. It loads the cart
  once per sign-in; `refresh()` reloads it, keeping the loaded cart on screen meanwhile. `CartPage`
  and `CheckoutPage` call it on mount, because prices, the coupon or another tab may have changed
  the cart, and `CheckoutPage` again after placing an order, which deletes the cart (BUGHUNT-001).
- **`ThemeProvider`**: Globally toggles color schemes (e.g., Light vs Dark mode).
- **`ToastProvider`**: Holds the short-lived notifications shown in the bottom-right corner and
  renders their viewport. It sits inside `BrowserRouter`, so a toast's action can be a router link.
  Components read it through `useToast()`; see [Toast](components.md#toast).

## Custom API Hooks
The UI heavily utilizes custom abstract hooks (`useApi`, `useFetch`) to decouple component UI rendering from asynchronous data fetching logic.

- **`useFetch<T>`**: An internal hook abstracting loading flags, error boundaries, and standard data resolution.
- **Sub-Hooks**: e.g., `useProductsSearchParams()` - Encapsulates complex search, filter, and pagination routing parameters so the UI doesn't contain boilerplate logic.

## API client and access tokens
Since SPA-DEBT-001 the SPA has **one** HTTP client and one source of access tokens:

- **`api/apiClient.ts`**: a module-level axios instance. Relative URLs go to the gateway
  (`GATEWAY_URL`); the identity provider's userinfo (`api/userApi.ts`) uses an absolute URL. Its
  request interceptor attaches the current access token; its 401 interceptor renews the session once
  and retries each failed request once.
- **`useApi()`** returns module-level services built on that client, so the object is the same on
  every render and in every component.
- **`auth/accessToken.ts`**: `getAccessToken()` (waits for a renewal in flight) and
  `renewAccessToken(rejectedToken)`. The streamed chat request (`api/chat.ts`) keeps `fetch`, because
  axios can't read a streamed body as it arrives, but takes its token and its one retry from here.
- **One renewal at a time**: `userManager` (`auth/authConfig.ts`) overrides `signinSilent`, so the
  automatic renewal timer and any number of parallel 401s share one refresh-token request. The 401
  path renews with the refresh token only, and never renews a token the last renewal ended with less
  than 30 s ago: the one it brought back (an API that refuses every token, a wrong audience say, gets
  one renewal, not a loop) or the one a failed renewal left in place (an identity provider that is
  down gets one attempt per 30 s, not one per refused request).
- **When the session ends**: only when the identity provider refuses the grant (`invalid_grant`, or
  `login_required`, `interaction_required` or `consent_required` on the iframe path), whether the
  timer or a 401 started the renewal. The stored user is removed before the renewal settles, so no
  waiting request resends the refused token, and the route guards decide: a protected page signs in
  again and comes back, a public page carries on signed out. A network error, a timeout,
  `server_error`, `temporarily_unavailable` or another 5xx keeps the session; the next renewal tries
  again. The client never redirects to sign-in itself, and sends the token only to the gateway, the
  identity provider and the SPA's own origin.
- **Sign-out**: `stopSilentRenew()` also refuses new renewals, and sign-out waits for one already
  running before it revokes, so the refresh token revoked is the current one.

URLs come from `constants/urls.ts`: `VITE_GATEWAY_URL` (default `https://localhost:7000`),
`VITE_IDENTITY_URL` (default `https://localhost:8080`, Duende) and `VITE_CHAT_URL` (default the
gateway plus `/api`). The AppHost injects only `VITE_IDENTITY_URL`, so no `.env` is needed; see
`src/UI/mango-ui/.env.example` to point the SPA elsewhere.

## Routing and Protection
React Router routes are protected by higher-order components such as `<ProtectedRoute>` or `<AdminRoute>`. If user states managed by the AuthProvider indicate an unauthorized role, the user is cleanly redirected.
