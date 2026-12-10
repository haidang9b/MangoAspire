import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';

import translationEN from './locales/en/translation.json';

// English ships in the main bundle: every visit starts in English (no detector, no stored choice).
// Other languages are downloaded the first time they are picked (loadLanguage).
const resources = {
  en: {
    translation: translationEN,
  },
};

const lazyLanguages: Record<string, () => Promise<{ default: Record<string, unknown> }>> = {
  vi: () => import('./locales/vi/translation.json'),
};

/** Downloads a language's translations once; call it before i18n.changeLanguage. */
export async function loadLanguage(lng: string): Promise<void> {
  const load = lazyLanguages[lng];
  if (!load || i18n.hasResourceBundle(lng, 'translation')) return;
  const { default: translation } = await load();
  i18n.addResourceBundle(lng, 'translation', translation);
}

i18n
  .use(initReactI18next) // passes i18n down to react-i18next
  .init({
    resources,
    lng: 'en', // default language
    fallbackLng: 'en',

    interpolation: {
      escapeValue: false, // react already safes from xss
    },
  });

export default i18n;
