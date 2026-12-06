import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

import path from 'path'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: {
      '@': path.resolve(__dirname, './src'),
    },
  },
  server: {
    port: parseInt(process.env.PORT ?? '5173'),
    strictPort: true,
    proxy: {
      // Forwards /api/* on the dev server to the YARP gateway. The SPA calls the gateway directly
      // (src/constants/urls.ts), so this only matters with VITE_GATEWAY_URL set to an empty string.
      // The AppHost does not set GATEWAY_URL; the fallback is the gateway's launch profile.
      '/api': {
        target: process.env.GATEWAY_URL ?? 'https://localhost:7000',
        changeOrigin: true,
        secure: false,
      },
    },
  },
})
