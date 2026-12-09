# Translations test fixture

`translated-text.esm.test.ts` resolves references with a real Runic Artifex Translations runtime:

- `catalog/` is a small application catalog (`notes`) in English and German.
- `library/` is a component library's catalog (`acme.grid`) in English, German and Arabic. The test resolves
  references of both catalogs with `createReferenceResolver`, and the Arabic locale checks right-to-left placeholder
  isolation.
- `generated/` is their ESM output, generated one catalog at a time with `runic-translations` 0.16.0, the tool <!-- rax-rename: keep -->
  `dotnet-runic-translations` before the rename. With the renamed tool, from Translations 0.17.0: <!-- rax-rename: keep -->

  ```sh
  dotnet tool install RunicArtifex.Translations.Tool --version 0.17.0 --tool-path <dir>
  <dir>/rax-translations generate --project catalog --output generated --emit-esm
  <dir>/rax-translations generate --project library --output generated --emit-esm
  ```

  Regenerate the whole folder with one release; never mix files of two releases.
- `producer-state.json` is the state the .NET producer writes for `TranslatedCatalogViewModel`
  (`TranslatedTextTests.TheProducersReferencesAreThePageFixture`, which `RAX_UPDATE_GOLDEN=1` rewrites).

Regenerate `generated/` when a catalog changes, and keep the catalogs' contract fingerprints in
`TranslatedCatalogViewModel.Fingerprint` and `TranslatedCatalogViewModel.LibraryFingerprint`.
