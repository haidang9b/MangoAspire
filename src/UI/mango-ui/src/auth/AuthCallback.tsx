import { useEffect, useRef } from 'react';
import { useNavigate } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { userManager } from './authConfig';

/**
 * Where to go after sign-in: the page that started it (`url_state`), if it is a path on this
 * origin. `//host` and `/\host` are protocol-relative URLs to another site, so they and anything
 * else fall back to `/` rather than act as an open redirect.
 */
function returnPath(urlState: string | undefined): string {
    if (urlState?.startsWith('/') && !urlState.startsWith('//') && !urlState.startsWith('/\\')) {
        return urlState;
    }
    return '/';
}

/**
 * Rendered at /callback after the identity server redirects back.
 * Calls signinRedirectCallback(), then returns to the page that started the sign-in.
 */
export function AuthCallback() {
    const handled = useRef(false);
    const navigate = useNavigate();
    const { t } = useTranslation();

    useEffect(() => {
        if (handled.current) return;
        handled.current = true;

        // Replace /callback in the history: Back would land on it again, and its sign-in state is
        // used up, so the callback would fail and send the user to `/`.
        userManager
            .signinRedirectCallback()
            .then((user) => {
                navigate(returnPath(user.url_state), { replace: true });
            })
            .catch((err) => {
                console.error('OIDC callback error:', err);
                navigate('/', { replace: true });
            });
    }, [navigate]);

    return (
        <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'center', minHeight: '100vh' }}>
            <p style={{ color: '#a6adc8', fontFamily: 'Inter, sans-serif' }}>{t('auth.signingIn')}</p>
        </div>
    );
}
