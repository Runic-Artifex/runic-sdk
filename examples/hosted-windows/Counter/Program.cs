using CounterTool;
using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Desktop;
using RunicArtifex.Platform;
using RunicArtifex.Translations;

await using var provider = new ServiceCollection().AddCounter().BuildServiceProvider(new ServiceProviderOptions
{
    ValidateScopes = true,
    ValidateOnBuild = true,
});
// The C# catalog follows the application's language from its creation, so create it before Run: hosted, the language is
// the host's already when the body starts.
var translations = provider.GetRequiredService<TranslationContext>();

// Hosted mode is the counter's choice: it defines the parameter, `hosted`, which its usage would not list, and only this
// code path accepts a host. Runic Artifex defines no flag or environment variable for it, so an application without such a path
// cannot be hosted, and nothing the counter starts inherits it.
if (args is ["hosted"])
{
    try
    {
        // OpenWindowAsync returns without waiting for the host's window to connect the page, so the tests can run the
        // counter without a browser (Tests/HostedCounterTests.cs).
        return RaxDesktopHost.Run(provider, new DesktopHostOptions { WaitForConnection = false },
            new RaxDesktopHostOptions { Guest = RaxGuestOptions.FromStandardInput() with { ApplicationName = "Counter" } },
            async host =>
            {
                // No SetLocaleAsync: the application's language follows the host's (host.Guest.Locale).
                provider.ShowMenuBar(host.Desktop);
                return await RunWindowAsync(host);
            });
    }
    catch (RaxHostedApplicationException error)
    {
        // Started with `hosted` but not by a Runic Artifex host, such as from a terminal.
        Console.Error.WriteLine($"The counter runs hosted only when a Runic Artifex application starts it ({error.Code}): {error.Message}");
        return 1;
    }
}

return RaxDesktopHost.Run(provider, async host =>
{
    // On its own, the counter picks its language from the operating system's.
    await provider.GetRequiredService<IRaxApplicationLocale>().SetLocaleAsync(
        LocaleNegotiation.Negotiate(DesktopLanguages.Preferred, translations.SupportedLocales, CounterTextCatalog.DefaultLocale));
    provider.ShowMenuBar(host.Desktop);
    return await RunWindowAsync(host);
});

static async Task<int> RunWindowAsync(RaxDesktopHost host)
{
    // Hosted, a host that goes away while the Window opens or is open ends the body; Run then returns 0.
    await using var window = await host.OpenWindowAsync<CounterWindow>(new RaxWindowOptions { Width = 480, Height = 320 });
    await window.WaitForCloseAsync();
    return 0;
}
