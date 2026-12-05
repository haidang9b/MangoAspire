import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useApi } from '@/hooks/useApi';
import type { Setting } from '@/types';
import { settingErrorMessage, settingItemKey } from './settingErrorMessage';
// .form-control and .error-msg; imported here rather than relying on another page to load it.
import '@/components/CommonUI.css';

interface SettingRowProps {
    setting: Setting;
}

type Status =
    | { kind: 'idle' }
    | { kind: 'saving' }
    | { kind: 'saved' }
    | { kind: 'error'; message: string };

export function SettingRow({ setting }: SettingRowProps) {
    const { settings: settingsService } = useApi();
    const { t, i18n } = useTranslation();
    const [saved, setSaved] = useState(setting.value);
    const [draft, setDraft] = useState(setting.value);
    const [status, setStatus] = useState<Status>({ kind: 'idle' });

    const itemKey = settingItemKey(setting.key);
    const inputId = `setting-${itemKey}`;
    const isSaving = status.kind === 'saving';

    const change = (value: string) => {
        setDraft(value);
        setStatus({ kind: 'idle' });
    };

    const save = async () => {
        setStatus({ kind: 'saving' });
        try {
            const result = await settingsService.updateSetting(setting.key, draft);
            if (result.ok) {
                // Adopt the server's normalised form, e.g. " 007 " comes back as "7".
                setSaved(result.setting.value);
                setDraft(result.setting.value);
                setStatus({ kind: 'saved' });
            } else {
                setStatus({
                    kind: 'error',
                    message: settingErrorMessage(t, key => i18n.exists(key), setting, result.errorMessage)
                });
            }
        } catch {
            // Not a rejected value (network, 5xx): don't blame the input.
            setStatus({ kind: 'error', message: t('common.error') });
        }
    };

    // No client-side min/max: the server owns the rules, so its verdict is what the admin sees.
    const input = (() => {
        switch (setting.valueType) {
            case 'Boolean':
                return (
                    <input
                        id={inputId}
                        disabled={isSaving}
                        type="checkbox"
                        className="setting-row__checkbox"
                        checked={draft === 'true'}
                        onChange={e => change(e.target.checked ? 'true' : 'false')}
                    />
                );
            case 'Integer':
            case 'Decimal':
                return (
                    <input
                        id={inputId}
                        disabled={isSaving}
                        type="number"
                        step={setting.valueType === 'Integer' ? 1 : 'any'}
                        className="form-control setting-row__input"
                        value={draft}
                        onChange={e => change(e.target.value)}
                    />
                );
            default:
                return (
                    <input
                        id={inputId}
                        disabled={isSaving}
                        type="text"
                        maxLength={setting.valueType === 'Char' ? 1 : 500}
                        className="form-control setting-row__input"
                        value={draft}
                        onChange={e => change(e.target.value)}
                    />
                );
        }
    })();

    return (
        <li className="setting-row">
            <label htmlFor={inputId} className="setting-row__label">
                {t(`settings.items.${itemKey}.label`, { defaultValue: setting.key })}
            </label>

            <div className="setting-row__control">
                {input}
                <button
                    type="button"
                    className="btn-primary"
                    onClick={save}
                    disabled={isSaving || draft === saved}
                >
                    {t('common.save')}
                </button>
            </div>

            <div className="setting-row__feedback">
                {status.kind === 'saved' && (
                    <span className="setting-row__saved" role="status">✓ {t('settings.saved')}</span>
                )}
                {status.kind === 'error' && (
                    <span className="error-msg" role="alert">{status.message}</span>
                )}
            </div>
        </li>
    );
}
