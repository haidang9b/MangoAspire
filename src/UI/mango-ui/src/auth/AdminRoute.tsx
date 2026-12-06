import type { ReactNode } from 'react';
import { Navigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { useAuth } from '@/hooks';
import { Roles, hasRole } from '@/constants/roles';

interface Props {
    children: ReactNode;
}

export function AdminRoute({ children }: Props) {
    const { user, userInfo, isLoading, isSigningOut, login } = useAuth();
    const { t } = useTranslation();
    // An expired access token counts as signed out. Check it before waiting for userInfo, which an
    // expired token can't load.
    const signedOut = !user || user.expired;

    if (isLoading || (!signedOut && !userInfo)) {
        return (
            <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', minHeight: '100vh' }}>
                <p style={{ color: '#a6adc8', fontFamily: 'Inter, sans-serif' }}>{t('common.loading')}</p>
            </div>
        );
    }

    if (signedOut) {
        // A sign-in started now could cancel the end-session redirect and sign straight back in.
        if (isSigningOut) {
            return <Navigate to="/" replace />;
        }
        login();
        return null;
    }

    if (!hasRole(userInfo?.role, Roles.Admin)) {
        return <Navigate to="/" replace />;
    }

    return <>{children}</>;
}
