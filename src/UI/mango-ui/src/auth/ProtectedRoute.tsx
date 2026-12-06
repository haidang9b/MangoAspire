import type { ReactNode } from 'react';
import { Navigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { useAuth } from '@/hooks';

interface Props {
    children: ReactNode;
}

export function ProtectedRoute({ children }: Props) {
    const { user, isLoading, isSigningOut, login } = useAuth();
    const { t } = useTranslation();

    if (isLoading) {
        return (
            <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', minHeight: '100vh' }}>
                <p style={{ color: '#a6adc8', fontFamily: 'Inter, sans-serif' }}>{t('common.loading')}</p>
            </div>
        );
    }

    if (!user || user.expired) {
        // A sign-in started now could cancel the end-session redirect and sign straight back in.
        if (isSigningOut) {
            return <Navigate to="/" replace />;
        }
        // No session, or its access token has expired: trigger login redirect immediately
        login();
        return null;
    }

    return <>{children}</>;
}
