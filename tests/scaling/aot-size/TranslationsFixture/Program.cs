using AotSize;
using AotSize.Models;
using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.CsWebUi;

// ../Fixture/Program.cs with Translations: the application's context in German and Runic Artifex's own catalog.
var services = new ServiceCollection();
FixtureModels.Register(services);
services.AddRaxViews();
services.AddRaxTranslations(options => options.InitialLocale = "de");
services.AddRaxViewsTranslations();

using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

return RaxCsWebUiHost.Run(provider, async host =>
{
    await using var window = await host.OpenWindowAsync<ShellWindow>();
    await window.WaitForCloseAsync();
    return 0;
});
