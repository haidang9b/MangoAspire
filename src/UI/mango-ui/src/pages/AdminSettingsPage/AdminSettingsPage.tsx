import { useTranslation } from 'react-i18next';
import { useApi } from '@/hooks/useApi';
import { useFetch } from '@/hooks/useFetch';
import { PageMetadata } from '@/components';
import { CACHE_KEYS } from '@/constants';
import type { Setting } from '@/types';
import { SettingRow } from './SettingRow';

// Shared admin layout, skeleton, error and button styles (see AdminInventoryPage for why).
import '../AdminProductsPage/AdminProductsPage.css';
import './AdminSettingsPage.css';

const SKELETON_ROWS = 3;

export function AdminSettingsPage() {
    const { settings: settingsService } = useApi();
    const { t } = useTranslation();

    // ttl 0: each row seeds its own state from the fetched value, so a cached copy would show a
    // value that a save has since replaced.
    const { data: settings, isLoading, error, reload } = useFetch<Setting[]>(
        CACHE_KEYS.SETTINGS,
        async () => {
            const result = await settingsService.fetchSettings();
            if (result.isError || !result.data) throw new Error(result.errorMessage ?? t('common.error'));
            return result.data;
        },
        { ttl: 0 }
    );

    return (
        <div className="admin-page settings-page">
            <PageMetadata title={`${t('settings.title')} | Mango Admin`} description="Store-wide settings." />

            <div className="admin-page__header">
                <div>
                    <h1 className="admin-page__title">{t('settings.title')}</h1>
                    <p className="admin-page__subtitle">{t('settings.subtitle')}</p>
                </div>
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

            {!isLoading && !error && settings && (
                settings.length === 0
                    ? <p className="settings-page__empty">{t('settings.empty')}</p>
                    : (
                        <ul className="settings-list">
                            {settings.map(s => <SettingRow key={s.key} setting={s} />)}
                        </ul>
                    )
            )}
        </div>
    );
}
