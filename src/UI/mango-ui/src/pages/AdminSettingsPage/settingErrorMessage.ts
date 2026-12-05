import type { TFunction } from 'i18next';
import type { Setting } from '@/types';

/** i18n path segment for a setting key: dots would nest, so `inventory.x` becomes `inventory_x`. */
export function settingItemKey(key: string): string {
    return key.replaceAll('.', '_');
}

/**
 * The message for a value the server rejected, in the reader's language. Picks the most specific
 * translation available: the setting's own rule, then its type's rule. The server's English text
 * is used only when neither exists.
 */
export function settingErrorMessage(
    t: TFunction,
    exists: (key: string) => boolean,
    setting: Setting,
    serverMessage?: string
): string {
    const keyMessage = `settings.items.${settingItemKey(setting.key)}.error`;
    if (exists(keyMessage)) return t(keyMessage);

    const typeMessage = `settings.errors.${setting.valueType}`;
    if (exists(typeMessage)) return t(typeMessage);

    return serverMessage || t('common.error');
}
