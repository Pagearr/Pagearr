import react from '@vitejs/plugin-react'
import { defineConfig } from 'vitest/config'

export default defineConfig({
  // Relative addresses, so the build also works under a URL base.
  base: './',
  plugins: [react()],
  server: {
    // The backend serves the built UI; in development Vite proxies API calls to it.
    proxy: {
      '/api': 'http://localhost:8585',
      '/ping': 'http://localhost:8585',
    },
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./src/test-setup.ts'],
  },
})
