import { defineConfig } from 'vitest/config'
import react from '@vitejs/plugin-react'
import tsconfigPaths from 'vite-tsconfig-paths'

export default defineConfig({
  plugins: [tsconfigPaths(), react()],
  test: {
    environment: 'jsdom',
    // Addition required by AGENTS.md: the run fails below 80% line coverage of app code.
    coverage: {
      provider: 'v8',
      reporter: ['text'],
      include: ['app/**/*.{ts,tsx}'],
      thresholds: { lines: 80 },
    },
  },
})
