using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Translations;
using RunicArtifex.Translations;
using RunicArtifex.Translations.Hosting;
using ViewsTranslationsConsumer;

// The application's catalog, its build-time overrides of rax-views, and Runic Artifex's own text, in one context.
var services = new ServiceCollection();
services.AddRaxTranslations(options => options.InitialLocale = "de")
    .AddCatalog(ConsumerTextCatalog.Registration, context => new ConsumerText(context))
    .AddOverlays(ConsumerTextCatalog.Overlays);
services.AddRaxViewsTranslations();
await using var provider = services.BuildServiceProvider();
var translations = provider.GetRequiredService<ITranslationContext>();
var required = RaxViewsTranslations.ValidationReference(new RequiredAttribute(),
    new RaxValidationMember(typeof(object), "Name", "Name", "The Name field is required.")) ?? throw new Exception("[Required] has no text.");

Check(provider.GetRequiredService<ConsumerText>().Messages.title, "Registrieren");
var german = RaxViewsTranslations.PlatformTexts(translations);
Check(german.UntitledFileName, "Neues Dokument");          // the application's German
Check(german.SaveFileTitle, "Datei speichern");            // the library's German
Check(translations.Resolve(required).Text, "Name ist erforderlich.");   // locale-first: German over the English override

await translations.SetLocaleAsync("en");
var english = RaxViewsTranslations.PlatformTexts(translations);
Check(english.UntitledFileName, "New document");
Check(english.SaveFileTitle, "Save file");
Check(translations.Resolve(required).Text, "Please fill in Name.");
Check(provider.GetRequiredService<RaxValidationOptions>().TextFor is not null ? "set" : "missing", "set");

// The application's French: rax-views has no French, so without the override SupportedLocales would be en and de.
Check(string.Join(",", translations.SupportedLocales), "de,en,fr");
await translations.SetLocaleAsync("fr");
var french = RaxViewsTranslations.PlatformTexts(translations);
Check(french.UntitledFileName, "Sans titre");
Check(french.SaveFileTitle, "Save file");                   // not overridden: the library's English
Check(RaxViewsTranslations.MenuTitles(translations).Quit, "Quit {0}");
Console.WriteLine("RunicArtifex.Application.Views.Translations consumer passed.");

static void Check(string? actual, string expected)
{
    if (actual != expected) throw new Exception($"Expected '{expected}', got '{actual}'.");
}
