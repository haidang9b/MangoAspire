import type { ReactNode } from 'react';
import { Navigate } from 'react-router-dom';
import { useAuth } from '@/hooks';
import { Roles, hasRole } from '@/constants/roles';

interface Props {
    children: ReactNode;
}

export function AdminRoute({ children }: Props) {
    const { user, userInfo, isLoading, login } = useAuth();
    // An expired access token counts as signed out. Check it before waiting for userInfo, which an
    // expired token can't load.
    const signedOut = !user || user.expired;

    if (isLoading || (!signedOut && !userInfo)) {
        return (
            <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', minHeight: '100vh' }}>
                <p style={{ color: '#a6adc8', fontFamily: 'Inter, sans-serif' }}>Loading…</p>
            </div>
        );
    }

    if (signedOut) {
        login();
        return null;
    }

    if (!hasRole(userInfo?.role, Roles.Admin)) {
        return <Navigate to="/" replace />;
    }

    return <>{children}</>;
}
