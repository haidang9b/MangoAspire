# Frontend Components

The front-end user interface is primarily powered by the **mango-ui** project, a modern React application utilizing TypeScript, Vite, and strict architectural standards.

## Core Refactoring Principles
Recent UI refactorings have extracted monolithic structures into distinct, cohesive components:
- `App.tsx` has been decomposed into smaller layers including `AppRoutes` and `AppProviders` to comply with SOLID principles.
- Complex component logic (e.g., forms, search bars) has been isolated.

## Shared Components
- `LanguageSelector`: Triggers global `i18next` language toggling, often utilizing the `useTranslation` hook, and is integrated into the Navbar.
  It downloads a language's dictionary before switching to it (see [i18n](i18n.md)).
- `SearchBox`: keeps what the user types and calls `onChange` once they pause for 300 ms, so the
  product list and the product admin list send one request per query, not per keystroke. Its
  `value` (the URL's `search`) still wins when it changes from outside, such as Back/Forward or the
  navbar brand link clearing the query (PERF-SPA-001).

  ```tsx
  interface SearchBoxProps {
      value: string;                      // the current query, usually the URL's `search`
      placeholder?: string;               // defaults to t('products.searchPlaceholder')
      onChange: (value: string) => void;  // called after a 300 ms pause in typing
      className?: string;
  }
  ```
- Product images (`ProductCard`, product details, the product admin list) fall back to a
  placehold.co image once; if that fails too, the image stays broken instead of retrying in a loop.
  List images use `loading="lazy"`.
- Error boundaries, both built on one `ErrorBoundary` class (a message and a Reload button; reload,
  because `React.lazy` keeps a failed import):
  - `RouteErrorBoundary` wraps the routes in `App.tsx`. A page that fails to render, or a lazy chunk
    that fails to download, shows Retry while the navbar stays; the next route clears it.
  - `AppErrorBoundary` wraps `<App />` in `main.tsx`. It catches what the route boundary can't, such
    as a render error in the navbar, the chat or a context provider, and shows a full-page message
    instead of a blank page (SPA-DEBT-001).
- `Toast`: see [Toast](#toast).

## Toast
`components/Toast/ToastViewport.tsx` shows short notifications in the bottom-left corner
(`left: 30px; bottom: 30px`), on a layer over the open chat window (`z-index: 2100`). Up to 900px wide, it
sits above the chat button instead (`right: 30px; bottom: 104px`), and up to 480px it also spans the width
with 16px margins.

A toast takes the clicks of whatever it covers (BUG-TOAST-001). Above 900px the product and cart pages have
two columns, with the main action in the right one, so the toasts stay left. In one column the main button
spans the page's end, so they stay up and to the right. Check both before you show toasts on another page.

`ToastProvider` (`context/ToastContext.tsx`) renders it; components never render it themselves.

```tsx
import { useToast } from '@/hooks';

const { showToast } = useToast();
showToast({ message: t('cart.addedToast', { quantity, name }), action: { label: t('cart.viewCart'), to: ROUTES.CART } });
showToast({ message: t('cart.addFailedToast'), variant: 'error' });
```

`useToast()` reads `ToastContext` and throws outside `ToastProvider`. It returns
`ToastContextType` (`context/ToastContextObject.ts`):

```tsx
interface ToastOptions {
  message: string;
  variant?: 'success' | 'error'; // default 'success'
  action?: { label: string; to: string }; // a router link; clicking it closes the toast
}

interface ToastContextType {
  showToast: (options: ToastOptions) => void;
  dismissToast: (id: number) => void;
}
```

- A success toast closes after 3 s and an error toast after 5 s (`TOAST_DURATION_MS`). The timer
  pauses while a mouse moves over the toast or it has focus, then restarts from the full time.
  Movement is what counts (`pointermove` from a mouse, not `mouseenter`): a toast that appears
  under a resting pointer, such as over the button just clicked, still closes, and a tap on a touch
  screen doesn't pause it.
- At most three toasts show at once (`MAX_TOASTS`). The newest is at the bottom, and a fourth
  replaces the oldest.
- Success toasts have `role="status"` and error toasts `role="alert"`. The close button is labelled
  with `common.close`. The slide-in animation is off under `prefers-reduced-motion: reduce`.
- Pass translated text: the toast renders `message` as plain text and doesn't translate it.
- Used by Add to Cart on `ProductDetailsPage` (CART-TOAST-001). End-to-end coverage is in
  `tests/e2e/tests/cart-toast.spec.ts`.
- Used by `CartPage` for a refused change (removing a line, applying or removing a coupon): it
  reloads the cart and shows an error toast (`cart.removeFailedToast`, `cart.applyCouponFailedToast`,
  `cart.removeCouponFailedToast`) (BUGHUNT-001).

## Lazy routes
The admin pages and the signed-in shopper pages (cart, checkout, confirmation, orders, order
details) are `React.lazy` routes in `App.tsx`, kept out of the `@/pages` barrel. A lazy page's CSS
loads with it, after the main stylesheet, so a class that another page also uses lives in
`index.css` (the summary card and rows, `.text-danger` / `.text-success`, `.back-link`,
`.page-loading`) or, for the admin pages, in `pages/admin-shared.css`. A lazy page's own rule must
also not compete with an eager stylesheet's rule of the same specificity on the same element (for
example `.checkout-submit-btn` and `.btn-primary`): lazily loaded, the page's rule now wins.

## Theming and Styling
We have actively migrated away from third-party UI libraries like Material UI to favor custom, lightweight UI primitive components.

- **`styled-components`**: Used to build robust UI primitives like `<Button>` and `<Card>` without rigid external dependencies.
- **CSS Variables & Base CSS**: A standardized root CSS variable system manages consistent colors, typography, spacing, and transition speeds.
- **Dark Mode**: Automatically scales down the base CSS variables utilizing an active theme context provider.

## Internationalization (i18n)
All hardcoded strings inside views, modals, and lists have been successfully localized. We use unified translation mapping (en/vi) that toggles via an embedded Language hook/Context.

## Component File Structure
Typically, a feature UI component is isolated inside a folder. For example:
```text
components/
└── SearchBox/
    ├── SearchBox.tsx     // Structural UI Logic
    ├── SearchBox.css     // Isolated Styling / styled-components definition
    ├── index.tsx         // Standardized Export
```
