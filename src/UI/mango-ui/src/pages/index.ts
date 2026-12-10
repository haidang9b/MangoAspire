// Eager pages only. The shopper pages (cart, checkout, confirmation, orders, order details) and the
// admin pages are React.lazy routes in App.tsx; exporting them here would pull them back into the
// main chunk.
export * from './ProductDetailsPage';
export * from './ProductsPage';
