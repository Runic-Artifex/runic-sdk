using Microsoft.Extensions.DependencyInjection;
using QueryCollectionsExample;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Application.Views.ReactiveUI;
using RunicArtifex.Desktop;

var services = new ServiceCollection();
services.AddRaxReactiveModelContext();
services.AddSingleton<ProductStore>();
services.AddScoped<CatalogViewModel>();
services.AddRaxBridges();
await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

// RAX_APPLICATION_SERVE_ONLY=1 serves the surface without opening a window, for a browser.
return RaxDesktopHost.Run(provider, new DesktopHostOptions(), async host =>
{
    await using var window = await host.OpenWindowAsync<CatalogWindow>(new RaxWindowOptions { Width = 960, Height = 760 });
    Console.WriteLine(((DesktopBridgeWindow<CatalogViewModel>)window.Host).Surface.Url.AbsoluteUri);
    await window.WaitForCloseAsync();
    return 0;
});
