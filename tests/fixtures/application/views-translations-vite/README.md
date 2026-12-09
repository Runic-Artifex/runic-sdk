# views-translations Vite consumer

A page's Vite build that uses the packed `@runic-artifex/views-translations` with `rax.json` `overrides` of the
`rax-views` catalog, through `@runic-artifex/vite-plugin-rax-translations` with `dependencies: "auto"`: the plugin
regenerates the package's prebuilt catalog modules from its packed sources (`dist/catalog`) with the application's
overrides. `eng/verify-packages.mjs` copies this directory into the packed npm consumer, builds it with the
`RunicArtifex.Translations.Tool` of `.config/dotnet-tools.json`, and runs `check.mjs` on the bundle; CI runs it with every
package consumer.

- `translations/overrides/rax-views/en.ramf2`: the application's English for one message; German keeps the package's.
- `translations/overrides/rax-views/fr.ramf2`: French, which the package lacks, with English for the rest.
