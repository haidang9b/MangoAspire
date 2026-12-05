/** The type a setting's text value must parse as (mirrors the backend enum's names). */
export type SettingValueType = 'Text' | 'Char' | 'Integer' | 'Decimal' | 'Boolean';

/** A store-wide setting, as returned by GET /api/settings. */
export interface Setting {
    key: string;
    /** Always text, normalised by the server for its type. */
    value: string;
    valueType: SettingValueType;
}

/** Outcome of saving a setting. A rejected value is an expected outcome, not an exception. */
export type UpdateSettingResult =
    | { ok: true; setting: Setting }
    | { ok: false; errorMessage?: string };
