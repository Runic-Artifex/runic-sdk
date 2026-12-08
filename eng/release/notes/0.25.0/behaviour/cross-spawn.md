- **Starter dependency update: `cross-spawn` 7.1.1.** The `runic-app` starters' npm, pnpm and Bun lock files resolve
  `cross-spawn` 7.1.1 instead of 7.0.6, for published advisories (GHSA-w3gc-668g-rf8f, GHSA-m6qr-m48x-3xhh,
  GHSA-ghv9-86vm-4v8m). It is a transitive development dependency; no manifest changed and no other locked package
  moved. 7.1.1 is within the range its dependents declare, so an existing project can take it by updating its lock file.
