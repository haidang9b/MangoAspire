import { lazy, Suspense } from 'react';
import { BrowserRouter, Routes, Route } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { AuthProvider, AuthCallback, SilentCallback, ProtectedRoute, AdminRoute } from '@/auth';
import { CartProvider } from '@/context/CartContext';
import { Navbar } from '@/components/Navbar';
import { ChatPopup } from '@/components/ChatPopup';
import { RouteErrorBoundary } from '@/components/RouteErrorBoundary';
import { ROUTES } from '@/constants';
import {
  ProductsPage,
  CartPage,
  ProductDetailsPage,
  CheckoutPage,
  ConfirmationPage,
  OrdersPage,
  OrderDetailsPage
} from '@/pages';
import { ThemeProvider } from '@/context/ThemeContext';
import './index.css';
import './App.css';

// Admin pages load on demand: shoppers never download them, and they keep the main chunk under
// Vite's 500 kB warning. They are deliberately absent from the `@/pages` barrel, because a static
// import through it would pull them (and their CSS) back into the main chunk.
const AdminProductsPage = lazy(() =>
  import('@/pages/AdminProductsPage').then(m => ({ default: m.AdminProductsPage }))
);
const AdminInventoryPage = lazy(() =>
  import('@/pages/AdminInventoryPage').then(m => ({ default: m.AdminInventoryPage }))
);
const AdminSettingsPage = lazy(() =>
  import('@/pages/AdminSettingsPage').then(m => ({ default: m.AdminSettingsPage }))
);

function App() {
  const { t } = useTranslation();

  return (
    <ThemeProvider>
      <AuthProvider>
        <CartProvider>
          <BrowserRouter>
            <div className="app">
              <Navbar />
              <main className="main-content">
                <RouteErrorBoundary>
                <Suspense fallback={<div className="route-loading" role="status">{t('common.loading')}</div>}>
                <Routes>
                  <Route path={ROUTES.CALLBACK} element={<AuthCallback />} />
                  <Route path={ROUTES.SILENT_CALLBACK} element={<SilentCallback />} />
                  <Route path={ROUTES.HOME} element={<ProductsPage />} />
                  <Route
                    path={ROUTES.CART}
                    element={
                      <ProtectedRoute>
                        <CartPage />
                      </ProtectedRoute>
                    }
                  />
                  <Route path={ROUTES.PRODUCT_DETAILS} element={<ProductDetailsPage />} />
                  <Route
                    path={ROUTES.CHECKOUT}
                    element={
                      <ProtectedRoute>
                        <CheckoutPage />
                      </ProtectedRoute>
                    }
                  />
                  <Route
                    path={ROUTES.CONFIRMATION}
                    element={
                      <ProtectedRoute>
                        <ConfirmationPage />
                      </ProtectedRoute>
                    }
                  />
                  <Route
                    path={ROUTES.ORDERS}
                    element={
                      <ProtectedRoute>
                        <OrdersPage />
                      </ProtectedRoute>
                    }
                  />
                  <Route
                    path={ROUTES.ORDER_DETAILS}
                    element={
                      <ProtectedRoute>
                        <OrderDetailsPage />
                      </ProtectedRoute>
                    }
                  />
                  <Route
                    path={ROUTES.ADMIN_PRODUCTS}
                    element={
                      <AdminRoute>
                        <AdminProductsPage />
                      </AdminRoute>
                    }
                  />
                  <Route
                    path={ROUTES.ADMIN_INVENTORY}
                    element={
                      <AdminRoute>
                        <AdminInventoryPage />
                      </AdminRoute>
                    }
                  />
                  <Route
                    path={ROUTES.ADMIN_SETTINGS}
                    element={
                      <AdminRoute>
                        <AdminSettingsPage />
                      </AdminRoute>
                    }
                  />
                </Routes>
                </Suspense>
                </RouteErrorBoundary>
              </main>
              <ChatPopup />
            </div>
          </BrowserRouter>
        </CartProvider>
      </AuthProvider>
    </ThemeProvider>
  );
}

export default App;
