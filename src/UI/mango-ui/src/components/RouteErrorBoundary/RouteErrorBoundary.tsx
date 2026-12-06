import type { ReactNode } from 'react';
import { useLocation } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { ErrorBoundary } from '@/components/ErrorBoundary';

/**
 * Keeps a page that fails to load or render, such as a lazy route whose chunk didn't download,
 * from blanking the whole app: the navbar stays and the page offers a reload. The next route
 * clears the error, so the other links keep working.
 */
export function RouteErrorBoundary({ children }: { children: ReactNode }) {
    const { pathname } = useLocation();
    const { t } = useTranslation();

    return (
        <ErrorBoundary scope="Route" resetKey={pathname} message={t('common.pageLoadError')} reloadLabel={t('common.retry')}>
            {children}
        </ErrorBoundary>
    );
}
