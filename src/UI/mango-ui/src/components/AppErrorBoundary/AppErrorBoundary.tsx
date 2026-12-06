import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { ErrorBoundary } from '@/components/ErrorBoundary';

/**
 * The outermost boundary, around the whole app in main.tsx: it catches what `RouteErrorBoundary`
 * can't, such as a render error in the navbar, the chat or a context provider, and shows a
 * full-page message with a reload button instead of a blank page. It sits outside the router, so it
 * cannot reset on navigation. useTranslation works here without a provider: initReactI18next
 * registers the i18n instance globally.
 */
export function AppErrorBoundary({ children }: { children: ReactNode }) {
    const { t } = useTranslation();

    return (
        <ErrorBoundary scope="App" fullPage message={t('common.appError')} reloadLabel={t('common.reload')}>
            {children}
        </ErrorBoundary>
    );
}
