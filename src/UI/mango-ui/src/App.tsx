import { lazy, Suspense } from 'react';
import { BrowserRouter, Routes, Route } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { AuthProvider, AuthCallback, SilentCallback, ProtectedRoute, AdminRoute } from '@/auth';
import { CartProvider } from '@/context/CartContext';
import { Navbar } from '@/components/Navbar';
import { ChatPopup } from '@/components/ChatPopup';
import { ROUTES } from '@/constants';
import {
  AdminProductsPage,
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

// Loads on first visit, so customers never download it; it is kept out of the '@/pages' barrel
// because a static import there would pull it back into the main chunk (over Vite's 500 kB warning).
const AdminCouponsPage = lazy(() =>
  import('@/pages/AdminCouponsPage').then(module => ({ default: module.AdminCouponsPage })));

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
                    path={ROUTES.ADMIN_COUPONS}
                    element={
                      <AdminRoute>
                        <Suspense fallback={<p>{t('common.loading')}</p>}>
                          <AdminCouponsPage />
                        </Suspense>
                      </AdminRoute>
                    }
                  />
                </Routes>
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
