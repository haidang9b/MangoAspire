# Frontend Components

The front-end user interface is primarily powered by the **mango-ui** project, a modern React application utilizing TypeScript, Vite, and strict architectural standards.

## Core Refactoring Principles
Recent UI refactorings have extracted monolithic structures into distinct, cohesive components:
- `App.tsx` has been decomposed into smaller layers including `AppRoutes` and `AppProviders` to comply with SOLID principles.
- Complex component logic (e.g., forms, search bars) has been isolated.

## Shared Components
- `LanguageSelector`: Triggers global `i18next` language toggling, often utilizing the `useTranslation` hook, and is integrated into the Navbar.
- Error boundaries, both built on one `ErrorBoundary` class (a message and a Reload button; reload,
  because `React.lazy` keeps a failed import):
  - `RouteErrorBoundary` wraps the routes in `App.tsx`. A page that fails to render, or a lazy chunk
    that fails to download, shows Retry while the navbar stays; the next route clears it.
  - `AppErrorBoundary` wraps `<App />` in `main.tsx`. It catches what the route boundary can't, such
    as a render error in the navbar, the chat or a context provider, and shows a full-page message
    instead of a blank page (SPA-DEBT-001).
- `Toast`: see [Toast](#toast).

## Toast
`components/Toast/ToastViewport.tsx` shows short notifications in the bottom-right corner. The
viewport is fixed above the chat button (`bottom: 104px; right: 30px`), on a layer over the open
chat window (`z-index: 2100`). On screens 480px wide or less, it spans the width with 16px margins.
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
