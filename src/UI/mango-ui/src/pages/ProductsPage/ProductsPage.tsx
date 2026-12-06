import { useApi, useFetch, useProducts, useProductsSearchParams } from '@/hooks';
import { LocalizedError } from '@/hooks/useFetch';
import { useTranslation } from 'react-i18next';
import { ProductCard, SearchBox, PageMetadata, Pagination } from '@/components';
import { CACHE_KEYS, PAGE_SIZE_OPTIONS } from '@/constants';
import type { CatalogType } from '@/types';
import './ProductsPage.css';

export function ProductsPage() {
    const { products: productsService } = useApi();
    const { selectedType,
        pageIndex,
        pageSize,
        search,
        updateParams,
        handleTypeChange,
        handleSearch } = useProductsSearchParams();
    const { t } = useTranslation();

    const { products, totalCount, isLoading, error, reload } = useProducts({
        pageIndex,
        pageSize,
        catalogTypeId: selectedType,
        search,
    });

    const { data: catalogTypes } = useFetch<CatalogType[]>(
        CACHE_KEYS.CATALOG_TYPES,
        async () => {
            const result = await productsService.fetchCatalogTypes();
            if (result.isError || !result.data) throw new LocalizedError('products.categoriesLoadFailed');
            return result.data;
        }
    );

    const totalPages = Math.ceil(totalCount / pageSize);

    return (
        <div className="products-page">
            <PageMetadata
                title={t('meta.storeTitle', { page: t('products.title') })}
                description={t('meta.productsDescription')}
            />
            {/* Controls */}
            <div className="products-page__controls">
                <div className="products-page__search-bar">
                    <SearchBox
                        placeholder={t('products.searchPlaceholder')}
                        value={search}
                        onChange={handleSearch}
                    />
                </div>
                <div className="products-page__filter-group">
                    <button
                        className={`filter-chip ${selectedType == null ? 'filter-chip--active' : ''}`}
                        onClick={() => handleTypeChange(undefined)}
                    >
                        {t('common.all')}
                    </button>
                    {(catalogTypes ?? []).map((ct) => (
                        <button
                            key={ct.id}
                            className={`filter-chip ${selectedType === ct.id ? 'filter-chip--active' : ''}`}
                            onClick={() => handleTypeChange(ct.id)}
                        >
                            {ct.type}
                        </button>
                    ))}
                </div>
                <p className="products-page__count">
                    {isLoading ? t('common.loading') : t('products.count', { count: totalCount })}
                </p>
            </div>

            {/* Content */}
            <main className="products-page__content">
                {isLoading && (
                    <div className="products-page__skeleton-grid">
                        {Array.from({ length: 8 }).map((_, i) => (
                            <div key={i} className="skeleton-card" />
                        ))}
                    </div>
                )}

                {!isLoading && error && (
                    <div className="products-page__error">
                        <span>⚠️</span>
                        <p>{error}</p>
                        <button onClick={reload}>{t('common.retry')}</button>
                    </div>
                )}

                {!isLoading && !error && products.length === 0 && (
                    <div className="products-page__empty">
                        <span>🔍</span>
                        <p>{t('products.noProducts')}</p>
                    </div>
                )}

                {!isLoading && !error && products.length > 0 && (
                    <div className="products-page__grid">
                        {products.map((p) => (
                            <ProductCard key={p.id} product={p} />
                        ))}
                    </div>
                )}
            </main>

            {/* Pagination */}
            <Pagination
                currentPage={pageIndex}
                totalPages={totalPages}
                onPageChange={(page) => updateParams({ page })}
                pageSize={pageSize}
                onPageSizeChange={(size) => updateParams({ size, page: 1 })}
                pageSizeOptions={PAGE_SIZE_OPTIONS}
                className="products-page__pagination"
            />
        </div>
    );
}
