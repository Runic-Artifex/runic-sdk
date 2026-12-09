// The types of the virtual:rax-translations modules, which the Translations Vite plugin writes when Vite runs
// (vite build, the development server or vitest): `dotnet build` or `dotnet rax dev` writes them before a type check.
/// <reference path="../.rax/translations/virtual.d.ts" />
import { textLocaleSignal } from "@runic-artifex/angular";
import { configureTranslatedText, syncDocumentLocale } from "@runic-artifex/views";
// The catalog of Frontend/translations, which raxTranslations() in vite.config.ts compiles.
import { m } from "virtual:rax-translations/app";
import { configureSharedLocaleResolver, createLocaleSource, localeDirection, locales } from "virtual:rax-translations/app/runtime";
import { resolveTextReference } from "virtual:rax-translations/app/transport";

export { m };

/** The catalog's languages (rax.json "locales") for the language list, each named in its own language. */
export const languages = locales.map(tag => ({ tag, name: new Intl.DisplayNames([tag], { type: "language" }).of(tag) ?? tag }));

/**
 * Connects the catalog's runtime to the window's language, which the application sets (IRaxApplicationLocale):
 * the ViewModels' text references (the raxText pipe) and the page's own m.*() text follow it, and <html lang dir>
 * too. Templates that call m.*() render again on a switch: the resolver reads the text locale signal. Returns a
 * function that disconnects it.
 */
export function startTranslations(initialLocale = navigator.language): () => void {
  const locale = createLocaleSource({ initialLocale });
  const textLocale = textLocaleSignal();
  // Every catalog on the page follows the window's language, also those of component libraries.
  const stopResolver = configureSharedLocaleResolver(() => textLocale() ?? locale.getRequestedLocale());
  const stopText = configureTranslatedText({
    ...locale,
    resolve: (reference, language) => resolveTextReference(reference, m, { locale: language }).text,
    direction: localeDirection,
  });
  const stopDocument = syncDocumentLocale();
  return () => { stopDocument(); stopText(); stopResolver(); };
}
