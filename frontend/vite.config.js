import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'
export default defineConfig({
  base:'./',plugins:[vue()],
  build:{ outDir:'../web', emptyOutDir:false, assetsDir:'studio',
    rollupOptions:{output:{ entryFileNames:'studio/app.js', assetFileNames:'studio/[name][extname]' }} }
})