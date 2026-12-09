# @runic-artifex/views-translations

Optional English and German text for Runic Artifex's own page messages: field errors (a
number, date or time field that cannot read the user's text), the sentences of
`describeBridgeError`, the key names of `formatShortcut`, and the validation
texts that the NuGet package
[`RunicArtifex.Application.Views.Translations`](../../dotnet/RunicArtifex.Application.Views.Translations/README.md)
gives the built-in DataAnnotations attributes. It is the page side of the
`rax-views` [Runic Artifex Translations](https://github.com/Runic-Artifex/translations)
library catalog: prebuilt ES modules that need no Translations package and
follow the window's language.

```sh
npm install @runic-artifex/views-translations
```

It requires the `@runic-artifex/views` of its release.

## Field errors, error sentences and shortcut labels

Once, in `main.ts`:

```ts
import { configureRaxViewsText } from '@runic-artifex/views-translations';

configureRaxViewsText();
```

`FieldState.error`, `resolveText`, the framework helpers (`useText`, `raxText`)
and `describeBridgeError` then show field errors in the window's language, such as
`1e ist keine Zahl.` Errors of other kinds, and reasons a later `@runic-artifex/views`
adds, keep their English message. `describeBridgeError` writes its sentences in
the window's language too (`Die Verbindung zur Anwendung wurde unterbrochen. …`),
and `formatShortcut` its key names (`Strg+Umschalt+Bild-ab`). An application with
texts of its own calls `raxViewsFieldErrorText` and `raxViewsText` from its
hooks instead:

```ts
configureFieldErrorText((error, locale) => appFieldErrorText(error, locale) ?? raxViewsFieldErrorText(error, locale));
configureRaxText((key, locale) => appRaxText(key, locale) ?? raxViewsText(key, locale));
```

## Validation texts

The validation errors of the built-in attributes carry `rax-views` references.
Add the catalog to the reference resolver of your page's Translations runtime,
next to your own catalog:

```ts
import { configureTranslatedText } from '@runic-artifex/views';
import { raxViewsCatalog } from '@runic-artifex/views-translations';
import { m } from 'virtual:rax-translations/app';
import * as transport from 'virtual:rax-translations/app/transport';

const resolveReference = transport.createReferenceResolver([{ transport, messages: m }, raxViewsCatalog]);
configureTranslatedText({
  ...locale,
  resolve: (reference, language) => resolveReference(reference, { locale: language }).text,
  direction: localeDirection,
});
```

`resolveRaxViewsText(reference, locale)` formats a `rax-views` reference
alone, and returns `undefined` for a reference of another catalog. A page that
cannot resolve a reference shows its English fallback.

## Change single messages

The package declares its catalog (`raxTranslations` in `package.json`, and the
`./rax-translations` export), so the Vite plugin of Translations with
`dependencies: 'auto'` regenerates it with the application's `rax.json`
`overrides` and languages, the same overrides the .NET build applies:

```ts
raxTranslations({ project: 'translations', dependencies: 'auto' })
```

```json
"overrides": [{ "catalog": "rax-views", "from": ["RunicArtifex.Application.Views.Translations", "@runic-artifex/views-translations"] }]
```

The catalog has English and German. A language of your page that it lacks gets
an override file, `translations/overrides/rax-views/<locale>.ramf2`, with the
messages you translate; the others show in English. Without one, Runic Artifex's text in
that language is English. See
[Change single messages](../../dotnet/RunicArtifex.Application.Views.Translations/README.md#change-single-messages),
[Your other languages](../../dotnet/RunicArtifex.Application.Views.Translations/README.md#your-other-languages)
and the list of keys in the NuGet package's README. CI builds a page with an
English override and added French against the packed package
([fixture](../../../tests/fixtures/application/views-translations-vite/README.md)).

## Exports

| Export | What it is |
| --- | --- |
| `configureRaxViewsText(instance?)` | `configureFieldErrorText(raxViewsFieldErrorText)` and `configureRaxText(raxViewsText)`; returns a function that removes both |
| `raxViewsFieldErrorText(error, locale)` | The text of a field error, or `undefined` |
| `raxViewsText(key, locale)` | The text of a `RaxTextKey`, such as `bridge.failed`, or `undefined` |
| `raxViewsCatalog` | `{ transport, messages }` for `createReferenceResolver` |
| `resolveRaxViewsText(reference, locale?)` | A `rax-views` reference's text, or `undefined` |
| `raxViewsMessages`, `raxViewsTransport` | The catalog's generated `m` and transport module |
| `./rax-translations` | The prebuilt catalog's web module manifest |

## Build

`bun run build` copies the catalog's sources from
`packages/dotnet/RunicArtifex.Application.Views.Translations/translations` to
`dist/catalog` and generates `dist/translations` with the `rax-translations`
tool pinned in `.config/dotnet-tools.json`, the release of the
`RunicArtifex.Translations.Build` that compiles the NuGet package's catalog
(`eng/workspace.test.mjs` checks that they agree), so the NuGet and npm packages
ship one catalog. Licensed under the [MIT License](LICENSE).
