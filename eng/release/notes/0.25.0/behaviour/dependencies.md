- **Third-party dependencies at their latest stable minors and patches (D088.5).** The `runic-app` starters, the
  examples and the npm packages' development dependencies move to Vite 8.4.1, Angular 22.3.2 (`@angular/build` and
  `@angular/cli` 22.3.0), Svelte 5.60.2 with `@sveltejs/vite-plugin-svelte` 7.3.3, SvelteKit 3.5.0, Vue 3.5.47 with
  `@vitejs/plugin-vue` 6.1.1 and vue-tsc 3.4.1, React 19.3.1 with `@vitejs/plugin-react` 6.3.1, Vitest 5.1.2 and
  `@analogjs/vite-plugin-angular` 2.9.8; the starters' locks were generated again with the one-day release-age cutoff.
  The npm packages' peer ranges are unchanged. On NuGet, the Microsoft.Extensions packages move to 10.0.15, the
  `Microsoft.Extensions.TimeProvider.Testing` range of `Runic.Application.Testing` from `[10.10.0, 11)` to
  `[10.11.1, 11)`, and Runic Desktop builds against the WebView2 SDK 1.0.4370.26 (target product version
  158.0.4370.26; it only adds COM interfaces). The template's test project takes TUnit 1.90.6. TypeScript stays on
  6.0.3 (Angular, svelte-check and `@sveltejs/package` don't accept 7), `@vitejs/devtools` on 0.7.6, and ReactiveUI
  moves separately.
- **`--angular-build vite` starter without the `vite` override.** It moves to `@angular/build` 22.3.0, which depends
  on Vite 8.3.8 with the GHSA-587h-7wmj-h5pm fix, so, like the Angular CLI starter since 0.22, it no longer overrides
  `vite`, and its pnpm variant no longer gets a `pnpm-workspace.yaml` (the `--library` workspace keeps its own, without
  the override). An application created with `--angular-build vite` can do the same: move `@angular/build` to 22.2.5
  or later, then remove `overrides.vite` from `package.json` and, for pnpm, the `overrides` of `pnpm-workspace.yaml`.
