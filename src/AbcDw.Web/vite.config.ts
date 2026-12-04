import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The front end is one page that talks to the API under /api.
//
//   npm run dev     serves it on http://localhost:5173 and passes /api on to the host,
//                   which must be running on http://localhost:5080
//   npm run build   writes it into the host's wwwroot folder, from where the host serves it
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      '/api': 'http://localhost:5080',
    },
  },
  build: {
    outDir: '../AbcDw.Host/wwwroot',
    // The folder is outside this project, so Vite asks to be told that it may empty it.
    emptyOutDir: true,
  },
})
