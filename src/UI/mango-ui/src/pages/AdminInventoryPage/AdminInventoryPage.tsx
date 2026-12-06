import { Link } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { useApi } from '@/hooks/useApi';
import { fetchFailure, useFetch } from '@/hooks/useFetch';
import { PageMetadata } from '@/components';
import { CACHE_KEYS, ROUTES } from '@/constants';
import type { StockLevels } from '@/types';
import { StockBarChart } from './StockBarChart';

import '../admin-shared.css';
import './AdminInventoryPage.css';

const SKELETON_ROWS = 8;

export function AdminInventoryPage() {
    const { products: productsService } = useApi();
    const { t } = useTranslation();

    // ttl 0: stock moves with every checkout and the threshold can change on the settings page,
    // so never show a cached copy.
    const { data, isLoading, error, reload } = useFetch<StockLevels>(
        CACHE_KEYS.STOCK_LEVELS,
        async () => {
            const result = await productsService.fetchStockLevels();
            if (result.isError || !result.data) throw fetchFailure(result.errorMessage, 'common.error');
            return result.data;
        },
        { ttl: 0 }
    );

    const products = data?.products ?? [];
    const lowCount = products.filter(p => p.isLowStock).length;

    return (
        <div className="admin-page inventory-page">
            <PageMetadata title={t('meta.adminTitle', { page: t('inventory.title') })} description={t('meta.inventoryDescription')} />

            <div className="admin-page__header">
                <div>
                    <h1 className="admin-page__title">{t('inventory.title')}</h1>
                    {data && (
                        <p className="admin-page__subtitle">
                            {t('inventory.summary', {
                                count: lowCount,
                                total: products.length,
                                threshold: data.reorderThreshold
                            })}
                        </p>
                    )}
                </div>
                <Link to={ROUTES.ADMIN_SETTINGS} className="btn-secondary inventory-page__settings-link">
                    {t('inventory.changeThreshold')} →
                </Link>
            </div>

            {isLoading && (
                <div className="admin-table-skeleton">
                    {Array.from({ length: SKELETON_ROWS }).map((_, i) => (
                        <div key={i} className="skeleton-row" />
                    ))}
                </div>
            )}

            {!isLoading && error && (
                <div className="admin-error">
                    <span aria-hidden="true">⚠️</span>
                    <p>{error}</p>
                    <button className="btn-secondary" onClick={reload}>{t('common.retry')}</button>
                </div>
            )}

            {!isLoading && !error && data && (
                products.length === 0
                    ? <p className="inventory-page__empty">{t('inventory.empty')}</p>
                    : <StockBarChart products={products} threshold={data.reorderThreshold} />
            )}
        </div>
    );
}
