import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { PageMetadata } from '@/components';
import { CACHE_KEYS } from '@/constants';
import { useApi } from '@/hooks/useApi';
import { fetchFailure, useFetch } from '@/hooks/useFetch';
import type { Coupon } from '@/types';
import { CouponFormModal } from './CouponFormModal';
import { getErrorMessage } from './couponErrors';

// The shared admin layout (header, buttons, skeleton, error) and the product admin page's table
// and action-button rules. Imported explicitly so this page does not depend on another page having
// loaded them.
import '../admin-shared.css';
import '../AdminProductsPage/AdminProductsPage.css';
import './AdminCouponsPage.css';

/** Past its expiry: the public lookup and checkout treat it as unavailable, active or not. */
const isExpired = (coupon: Coupon) => coupon.expiresAt != null && new Date(coupon.expiresAt).getTime() <= Date.now();

export function AdminCouponsPage() {
    const { coupons: couponsService } = useApi();
    const { t, i18n } = useTranslation();
    const [showForm, setShowForm] = useState(false);
    const [editing, setEditing] = useState<Coupon | null>(null);
    // A set, not a single id: toggling two rows quickly must not unlock the first one early.
    const [togglingIds, setTogglingIds] = useState<ReadonlySet<string>>(new Set());
    const [actionError, setActionError] = useState<string | null>(null);

    const { data, isLoading, error, reload } = useFetch<Coupon[]>(
        CACHE_KEYS.ADMIN_COUPONS,
        async () => {
            const result = await couponsService.fetchCoupons().catch((err: unknown) => {
                throw fetchFailure(getErrorMessage(err, ''), 'admin.coupons.loadFailed');
            });
            if (result.isError || !result.data) throw fetchFailure(result.errorMessage, 'admin.coupons.loadFailed');
            return result.data;
        }
    );

    const coupons = data ?? [];
    const activeCount = coupons.filter(c => c.isActive).length;
    const existingCodes = useMemo(() => (data ?? []).map(coupon => coupon.code), [data]);

    const formatExpiry = (expiresAt: string) =>
        new Date(expiresAt).toLocaleString(i18n.language, { dateStyle: 'medium', timeStyle: 'short' });

    const formatUses = (coupon: Coupon) =>
        coupon.maxUses != null ? `${coupon.usedCount ?? 0} / ${coupon.maxUses}` : `${coupon.usedCount ?? 0}`;

    const statusOf = (coupon: Coupon): 'active' | 'inactive' | 'expired' =>
        !coupon.isActive ? 'inactive' : isExpired(coupon) ? 'expired' : 'active';

    const openCreate = () => { setEditing(null); setShowForm(true); };
    const openEdit = (coupon: Coupon) => { setEditing(coupon); setShowForm(true); };
    const closeForm = () => { setShowForm(false); setEditing(null); };

    const handleSaved = () => {
        closeForm();
        reload();
    };

    // Deactivating takes effect at once: carts can no longer apply the code, and a cart that
    // already holds it is refused at checkout. It is reversible, so there is no confirm step.
    const toggleActive = async (coupon: Coupon) => {
        setTogglingIds(ids => new Set(ids).add(coupon.id));
        setActionError(null);
        try {
            const result = await couponsService.setCouponStatus(coupon.id, !coupon.isActive);
            if (result.isError) setActionError(result.errorMessage ?? t('admin.coupons.saveFailed'));
            else reload();
        } catch (err) {
            setActionError(getErrorMessage(err, t('admin.coupons.saveFailed')));
        } finally {
            setTogglingIds(ids => {
                const next = new Set(ids);
                next.delete(coupon.id);
                return next;
            });
        }
    };

    return (
        <div className="admin-page">
            <PageMetadata title={t('meta.adminTitle', { page: t('admin.coupons.title') })} description={t('meta.adminCouponsDescription')} />

            <div className="admin-page__header">
                <div>
                    <h1 className="admin-page__title">{t('admin.coupons.title')}</h1>
                    <p className="admin-page__subtitle">
                        {t('admin.coupons.subtitle', { active: activeCount, total: coupons.length })}
                    </p>
                </div>
                <button className="btn-primary" onClick={openCreate}>+ {t('admin.coupons.create')}</button>
            </div>

            {actionError && <p className="form-error coupon-action-error" role="alert">⚠️ {actionError}</p>}

            {isLoading && (
                <div className="admin-table-skeleton">
                    {Array.from({ length: 4 }).map((_, i) => (
                        <div key={i} className="skeleton-row" />
                    ))}
                </div>
            )}

            {!isLoading && error && (
                <div className="admin-error">
                    <span>⚠️</span>
                    <p>{error}</p>
                    <button className="btn-secondary" onClick={reload}>{t('common.retry')}</button>
                </div>
            )}

            {!isLoading && !error && (
                <div className="admin-table-wrapper">
                    <table className="admin-table">
                        <thead>
                            <tr>
                                <th>{t('admin.coupons.code')}</th>
                                <th className="text-right">{t('admin.coupons.discount')}</th>
                                <th className="text-right">{t('admin.coupons.minOrder')}</th>
                                <th className="text-right">{t('admin.coupons.uses')}</th>
                                <th>{t('admin.coupons.expiresAt')}</th>
                                <th className="text-center">{t('admin.coupons.status')}</th>
                                <th className="text-center">{t('admin.coupons.actions')}</th>
                            </tr>
                        </thead>
                        <tbody>
                            {coupons.length === 0 ? (
                                <tr>
                                    <td colSpan={7} className="admin-table__empty">{t('admin.coupons.empty')}</td>
                                </tr>
                            ) : (
                                coupons.map(coupon => {
                                    const status = statusOf(coupon);
                                    return (
                                        <tr key={coupon.id} className={status === 'active' ? undefined : 'coupon-row--inactive'}>
                                            <td className="admin-table__name coupon-code">{coupon.code}</td>
                                            <td className="text-right">${coupon.discountAmount.toFixed(2)}</td>
                                            <td className="text-right coupon-min-order">
                                                {coupon.minOrderAmount != null ? `$${coupon.minOrderAmount.toFixed(2)}` : t('admin.coupons.none')}
                                            </td>
                                            <td className="text-right coupon-uses">
                                                {formatUses(coupon)}
                                                {coupon.maxUsesPerUser != null && (
                                                    <span className="coupon-uses__per-customer">
                                                        {t('admin.coupons.perCustomer', { count: coupon.maxUsesPerUser })}
                                                    </span>
                                                )}
                                            </td>
                                            <td className="coupon-expires">
                                                {coupon.expiresAt ? formatExpiry(coupon.expiresAt) : t('admin.coupons.never')}
                                            </td>
                                            <td className="text-center">
                                                <span className={`coupon-status coupon-status--${status}`}>
                                                    {t(`admin.coupons.${status}`)}
                                                </span>
                                            </td>
                                            <td className="text-center">
                                                <div className="admin-table__actions">
                                                    <button className="action-btn action-btn--edit" onClick={() => openEdit(coupon)}>
                                                        ✏️ {t('common.edit')}
                                                    </button>
                                                    <button
                                                        className={`action-btn ${coupon.isActive ? 'action-btn--delete' : 'action-btn--activate'}`}
                                                        onClick={() => toggleActive(coupon)}
                                                        disabled={togglingIds.has(coupon.id)}
                                                    >
                                                        {coupon.isActive ? t('admin.coupons.deactivate') : t('admin.coupons.activate')}
                                                    </button>
                                                </div>
                                            </td>
                                        </tr>
                                    );
                                })
                            )}
                        </tbody>
                    </table>
                </div>
            )}

            {showForm && (
                <CouponFormModal
                    editing={editing}
                    existingCodes={existingCodes}
                    onClose={closeForm}
                    onSaved={handleSaved}
                />
            )}
        </div>
    );
}
