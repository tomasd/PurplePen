import { svelte } from '@sveltejs/vite-plugin-svelte';
import { defineConfig } from 'vitest/config';

// Svelte doesn't know that Web Awesome components are interactive.
const warningFilter = ({ code, frame }) =>
  !(['a11y_click_events_have_key_events', 'a11y_no_static_element_interactions', 'a11y_label_has_associated_control'].includes(code) && frame?.includes('<wa-'));

export default defineConfig({
  plugins: [svelte({ compilerOptions: { warningFilter } })],
  worker: { format: 'es' },
  build: { target: 'es2023' },
  test: { include: ['test/*.test.js'] },
});
