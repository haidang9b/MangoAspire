import js from '@eslint/js'
import globals from 'globals'
import reactHooks from 'eslint-plugin-react-hooks'
import reactRefresh from 'eslint-plugin-react-refresh'
import tseslint from 'typescript-eslint'
import { defineConfig, globalIgnores } from 'eslint/config'

const axiosOutsideApi = {
  name: 'axios',
  message: 'HTTP lives in src/api/. Call it through useApi(), and read a failed request with readApiError() from @/api/apiError.',
}

export default defineConfig([
  globalIgnores(['dist']),
  {
    files: ['**/*.{ts,tsx}'],
    extends: [
      js.configs.recommended,
      tseslint.configs.recommended,
      reactHooks.configs.flat.recommended,
      reactRefresh.configs.vite,
    ],
    languageOptions: {
      ecmaVersion: 2020,
      globals: globals.browser,
    },
    rules: {
      'no-restricted-syntax': [
        'error',
        {
          selector: "JSXAttribute[name.name='dangerouslySetInnerHTML']",
          message: 'dangerouslySetInnerHTML renders raw HTML and opened a stored-XSS hole (SEC-XSS-001). Render text instead.',
        },
        {
          selector: ":matches(CallExpression[callee.name='setTimeout'], CallExpression[callee.property.name='setTimeout']):matches([arguments.length=1], [arguments.1.value=0])",
          message: 'A zero-delay timer hides an ordering problem. Do the work in the event handler, or in the effect itself.',
        },
      ],
    },
  },
  {
    files: ['src/**/*.{ts,tsx}'],
    ignores: ['src/api/**'],
    rules: {
      'no-restricted-imports': ['error', { paths: [axiosOutsideApi] }],
    },
  },
  {
    files: ['src/pages/**/*.{ts,tsx}'],
    rules: {
      'no-restricted-imports': ['error', {
        paths: [
          axiosOutsideApi,
          {
            name: 'react',
            importNames: ['useEffect', 'useLayoutEffect'],
            message: 'Pages have no effects. Use an existing hook (useFetch, useFreshCart), or put the effect in one under src/hooks/.',
          },
        ],
      }],
    },
  },
])
