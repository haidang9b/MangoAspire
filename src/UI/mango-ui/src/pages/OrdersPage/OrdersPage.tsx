import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useApi, useFetch } from '@/hooks';
import { useTranslation } from 'react-i18next';
import { PageMetadata, Pagination } from '@/components';
import { CACHE_KEYS, ORDER_STATUS, PAGE_SIZE_OPTIONS, ROUTES } from '@/constants';
import type { OrderDto, PaginatedItems } from '@/types';
import './OrdersPage.css';

export function OrdersPage() {
    const { orders: ordersService } = useApi();
    const { t } = useTranslation();
    const [pageIndex, setPageIndex] = useState(1);
    const [pageSize, setPageSize] = useState(10);

    const { data: orders, isLoading, error } = useFetch<PaginatedItems<OrderDto>>(
        `${CACHE_KEYS.ORDERS}-${pageIndex}-${pageSize}`,
        async () => {
            const result = await ordersService.fetchOrders(pageIndex, pageSize);
            if (result.isError) throw new Error(result.errorMessage || 'Failed to load orders');
            return result.data;
        }
    );

    const totalCount = orders?.count ?? 0;
    const totalPages = Math.ceil(totalCount / pageSize);

    const getStatusColor = (status: string) => {
        switch (status.toLowerCase()) {
            case ORDER_STATUS.PENDING.toLowerCase(): return 'var(--status-pending)';
            case ORDER_STATUS.COMPLETED.toLowerCase(): return 'var(--status-success)';
            case ORDER_STATUS.CANCELLED.toLowerCase(): return 'var(--status-error)';
            case ORDER_STATUS.SHIPPED.toLowerCase(): return 'var(--status-info)';
            default: return 'var(--text-sub)';
        }
    };

    const handlePageSizeChange = (size: number) => {
        setPageSize(size);
        setPageIndex(1);
    };

    if (isLoading) return <div className="page-loading">{t('common.loading')}</div>;

    return (
        <div className="orders-page container py-5">
            <PageMetadata
                title={`${t('orders.title')} | Mango Store`}
                description="View and track your previous orders from Mango Store."
            />
            <header className="page-header mb-5">
                <h1 className="page-title">{t('orders.title')}</h1>
                <p className="page-subtitle">{t('orders.subtitle', 'Track and manage your order history')}</p>
            </header>

            {error && <div className="error-banner mb-4">{error}</div>}

            {!orders || orders.data.length === 0 ? (
                <div className="empty-state">
                    <div className="empty-state__icon">📦</div>
                    <h2>{t('orders.noOrders')}</h2>
                    <p>{t('orders.noOrdersDesc')}</p>
                    <Link to={ROUTES.HOME} className="btn btn-primary mt-3">{t('orders.startShopping')}</Link>
                </div>
            ) : (
                <>
                    <div className="orders-grid">
                        {orders.data.map((order) => (
                            <div key={order.id} className="order-card">
                                <div className="order-card__header">
                                    <span className="order-card__id">{t('orders.orderId')} #{order.id.split('-')[0].toUpperCase()}</span>
                                    <span
                                        className="order-card__status"
                                        style={{ '--status-color': getStatusColor(order.status) } as React.CSSProperties}
                                    >
                                        {order.status}
                                    </span>
                                </div>
                                <div className="order-card__body">
                                    <div className="order-card__row">
                                        <span className="label">{t('orders.date')}</span>
                                        <span className="value">{new Date(order.orderTime).toLocaleDateString()}</span>
                                    </div>
                                    <div className="order-card__row">
                                        <span className="label">{t('orders.items')}</span>
                                        <span className="value">{t('orders.itemCount', { count: order.itemCount })}</span>
                                    </div>
                                    <div className="order-card__row">
                                        <span className="label">{t('cart.total')}</span>
                                        <span className="value value--total">${order.orderTotal.toFixed(2)}</span>
                                    </div>
                                </div>
                                <div className="order-card__footer">
                                    <Link to={`${ROUTES.ORDERS}/${encodeURIComponent(order.id)}`} className="btn btn-outline btn-block">
                                        {t('orders.details')}
                                    </Link>
                                </div>
                            </div>
                        ))}
                    </div>

                    <Pagination
                        currentPage={pageIndex}
                        totalPages={totalPages}
                        onPageChange={setPageIndex}
                        pageSize={pageSize}
                        onPageSizeChange={handlePageSizeChange}
                        pageSizeOptions={PAGE_SIZE_OPTIONS}
                        className="orders-pagination"
                    />
                </>
            )}
        </div>
    );
}
