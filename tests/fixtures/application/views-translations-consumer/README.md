# RunicArtifex.Application.Views.Translations consumer

An application that uses the packed `RunicArtifex.Application.Views.Translations` package as an application would: German as
its language, its own wording of two `rax-views` messages, and French, which the package lacks, through `rax.json`
`overrides`
([Ship translations in a library](https://github.com/Runic-Artifex/runic-translations-sdk/blob/v0.16.0/docs/guides/translations/libraries.md#the-application)).
`bun run verify-packages RunicArtifex.Application.Views.Translations` copies this directory next to a project that references
the packed candidate and runs it; CI runs it with every package consumer.

- `translations/rax.json`: the application's catalog (`consumer`) and the override of `rax-views`.
- `translations/overrides/rax-views/en.ramf2`, `de.ramf2`: the application's text for single `rax-views` keys.
- `translations/overrides/rax-views/fr.ramf2`: adds French to `rax-views`, so `SupportedLocales` keeps the
  application's French; the messages it does not override show in English.
- `Program.cs`: registers both catalogs with `RunicArtifex.Translations.Hosting` and `AddRaxViewsTranslations()`, then checks
  the text in German and English, locale-first, and in French.
