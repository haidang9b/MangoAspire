// Admin pages are lazy-loaded in App.tsx and must not be re-exported here: a static import through
// this barrel would pull them back into the main chunk.
export * from './CartPage';
export * from './CheckoutPage';
export * from './ConfirmationPage';
export * from './OrderDetailsPage';
export * from './OrdersPage';
export * from './ProductDetailsPage';
export * from './ProductsPage';
