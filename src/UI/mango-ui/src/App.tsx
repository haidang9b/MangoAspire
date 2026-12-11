import { lazy, Suspense } from 'react';
import { BrowserRouter, Routes, Route } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { AuthProvider, AuthCallback, SilentCallback, ProtectedRoute, AdminRoute } from '@/auth';
import { CartProvider } from '@/context/CartContext';
import { Navbar } from '@/components/Navbar';
import { ChatPopup } from '@/components/ChatPopup';
import { RouteErrorBoundary } from '@/components/RouteErrorBoundary';
import { ROUTES } from '@/constants';
import { ProductsPage, ProductDetailsPage } from '@/pages';
import { ThemeProvider } from '@/context/ThemeContext';
import { ToastProvider } from '@/context/ToastContext';
import './index.css';
import './App.css';

// The signed-in shopper pages load on first visit, so the catalogue's first load leaves them (and
// react-hook-form) out. Like the admin pages below, they are kept out of the '@/pages' barrel.
// Classes they share with each other live in index.css: their own stylesheets load with them.
const CartPage = lazy(() =>
  import('@/pages/CartPage').then(module => ({ default: module.CartPage })));
const CheckoutPage = lazy(() =>
  import('@/pages/CheckoutPage').then(module => ({ default: module.CheckoutPage })));
const ConfirmationPage = lazy(() =>
  import('@/pages/ConfirmationPage').then(module => ({ default: module.ConfirmationPage })));
const OrdersPage = lazy(() =>
  import('@/pages/OrdersPage').then(module => ({ default: module.OrdersPage })));
const OrderDetailsPage = lazy(() =>
  import('@/pages/OrderDetailsPage').then(module => ({ default: module.OrderDetailsPage })));

// Admin pages load on first visit, so customers never download them. They are kept out of
// the '@/pages' barrel: a static import there would pull them back into the main chunk.
const AdminProductsPage = lazy(() =>
  import('@/pages/AdminProductsPage').then(module => ({ default: module.AdminProductsPage })));
const AdminCheckoutHealthPage = lazy(() =>
  import('@/pages/AdminCheckoutHealthPage').then(module => ({ default: module.AdminCheckoutHealthPage })));
const AdminCouponsPage = lazy(() =>
  import('@/pages/AdminCouponsPage').then(module => ({ default: module.AdminCouponsPage })));
const AdminInventoryPage = lazy(() =>
  import('@/pages/AdminInventoryPage').then(module => ({ default: module.AdminInventoryPage })));
const AdminSettingsPage = lazy(() =>
  import('@/pages/AdminSettingsPage').then(module => ({ default: module.AdminSettingsPage })));

function App() {
  const { t } = useTranslation();

  return (
    <ThemeProvider>
      <AuthProvider>
        <CartProvider>
          <BrowserRouter>
            <ToastProvider>
              <div className="app">
                <Navbar />
                <main className="main-content">
                  <RouteErrorBoundary>
                    <Suspense fallback={<div className="page-loading">{t('common.loading')}</div>}>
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
                          path={ROUTES.ADMIN_CHECKOUT_HEALTH}
                          element={
                            <AdminRoute>
                              <AdminCheckoutHealthPage />
                            </AdminRoute>
                          }
                        />
                        <Route
                          path={ROUTES.ADMIN_COUPONS}
                          element={
                            <AdminRoute>
                              <AdminCouponsPage />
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
            </ToastProvider>
          </BrowserRouter>
        </CartProvider>
      </AuthProvider>
    </ThemeProvider>
  );
}

export default App;
