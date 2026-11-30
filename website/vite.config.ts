import { resolve } from 'node:path';
import { rmSync, existsSync } from 'node:fs';
import { defineConfig } from 'vite';
import vue from '@vitejs/plugin-vue';

function cleanDocsAssets() {
  return {
    name: 'clean-docs-assets',
    buildStart() {
      const assetsDir = resolve(__dirname, '../docs/assets');
      if (existsSync(assetsDir)) {
        rmSync(assetsDir, { recursive: true, force: true });
      }
    },
  };
}

export default defineConfig({
  base: './',
  plugins: [vue(), cleanDocsAssets()],
  build: {
    outDir: resolve(__dirname, '../docs'),
    emptyOutDir: false,
    target: 'es2022',
    rollupOptions: {
      input: {
        index: resolve(__dirname, 'index.html'),
        privacy: resolve(__dirname, 'privacy.html'),
        'privacy-en': resolve(__dirname, 'privacy-en.html'),
      },
    },
  },
});
