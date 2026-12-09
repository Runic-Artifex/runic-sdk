using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Application.Views.ReactiveUI;
using RunicArtifex.Desktop;
using RunicArtifex.Platform;
using RunicArtifex.Translations;

namespace CounterTool;

public static class CounterServices
{
    public const string IncrementId = "counter.increment";
    public const string ResetId = "counter.reset";
    public const string DocumentationId = "help.documentation";

    // Program.cs runs the counter with these services, on its own or hosted; the tests build the same graph.
    public static IServiceCollection AddCounter(this IServiceCollection services)
    {
        services.AddRaxReactiveModelContext();
        services.AddScoped<CounterViewModel>();
        services.AddRaxViews();
        // The Window's message boxes and file launcher. Hosted, they are the host's (dialogs/1, window-services/1).
        services.AddRaxPlatformServices();
        // IRaxApplicationLocale, the application's language. Hosted, it follows the host's.
        services.AddRaxWindowService();
        // The C# side of the catalog: the menu bar and the message box. It follows the application's language, matched
        // to the catalog's: a host in French shows the counter in English.
        services.AddSingleton(provider =>
        {
            var translations = TranslationContext.CreateBuilder().AddCatalog(CounterTextCatalog.Registration).Build();
            provider.GetRequiredService<IRaxApplicationLocale>().Follow((locale, token) => translations.SetLocaleAsync(
                LocaleNegotiation.Match(locale, translations.SupportedLocales) ?? CounterTextCatalog.DefaultLocale, token));
            return translations;
        });
        return services;
    }

    // The application's menu bar, in its language, set again after each switch. Hosted, the host shows it in the window
    // it opens for the counter, and the items the user chooses there run the Window's commands (CounterViewModel).
    public static void ShowMenuBar(this IServiceProvider services, DesktopHost desktop)
    {
        var text = new CounterText(services.GetRequiredService<TranslationContext>()).Messages;
        void Set() => desktop.SetMenuBar([
            new DesktopMenu(text.menu_counter, [
                new DesktopMenuItem(text.menu_increment, IncrementId) { Shortcut = new DesktopShortcut("I") },
                new DesktopMenuItem(text.menu_reset, ResetId),
            ]) { Role = DesktopMenuRole.File },
            new DesktopMenu(text.menu_help, [new DesktopMenuItem(text.menu_documentation, DocumentationId)]) { Role = DesktopMenuRole.Help },
        ]);
        services.GetRequiredService<IRaxApplicationLocale>().LocaleChanged += (_, _) => Set();
        Set();
    }
}
