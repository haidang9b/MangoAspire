import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { userManager } from './authConfig';

export function SilentCallback() {
    const { t } = useTranslation();

    useEffect(() => {
        userManager.signinSilentCallback()
            .catch((err) => {
                console.error('Silent renew callback failed:', err);
            });
    }, []);

    return (
        <div style={{ padding: '20px', color: '#a6adc8' }}>
            {t('auth.renewing')}
        </div>
    );
}
