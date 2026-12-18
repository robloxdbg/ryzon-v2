import { defineConfig } from 'vite';
import { svelte } from '@sveltejs/vite-plugin-svelte';

// The build ships inside the API's publish output (Site/create-app) and is served at /_h/create-app/, so a deploy
// always carries the dashboard that matches the server.
export default defineConfig({
  plugins: [svelte({
    // Pages read their props once on purpose: each page is keyed and re-created when its experience changes.
    onwarn: (w, next) => { if (w.code !== 'state_referenced_locally') next(w); },
  })],
  base: '/_h/create-app/',
  build: { outDir: '../server/src/Rbx.Api/Site/create-app', emptyOutDir: true, assetsDir: 'assets', cssCodeSplit: false },
  server: { proxy: { '^/(creator-hub|_h|brand|thumbs)': 'http://127.0.0.1:5080' } },
});
