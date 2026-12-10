import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { loadLanguage } from '@/i18n';
import './LanguageSelector.css';

export function LanguageSelector() {
    const { i18n, t } = useTranslation();
    // The language being downloaded: the select shows it until the switch happens.
    const [pending, setPending] = useState<string | null>(null);
    // The last language picked, so a slow download cannot override a later choice.
    const latest = useRef<string | null>(null);

    const changeLanguage = async (lng: string) => {
        latest.current = lng;
        setPending(lng);
        try {
            await loadLanguage(lng);
            if (latest.current === lng) await i18n.changeLanguage(lng);
        } catch (error) {
            // Offline, or a chunk removed by a redeployment: stay in the current language.
            console.error(`Could not load the "${lng}" translations:`, error);
        } finally {
            if (latest.current === lng) setPending(null);
        }
    };

    return (
        <div className="language-selector">
            <span className="language-selector__label">{t('common.language')}:</span>
            <select
                className="language-selector__select"
                value={pending ?? i18n.language}
                onChange={(e) => void changeLanguage(e.target.value)}
                aria-label={t('common.language')}
            >
                <option value="en">EN</option>
                <option value="vi">VI</option>
            </select>
        </div>
    );
}
