using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Desktop;
using SidePanelSample;

var services = new ServiceCollection();
services.AddSidePanelSample();
services.AddRaxViews();
await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

// RAX_APPLICATION_SERVE_ONLY=1 serves the surface without a window, for browser-smoke.mjs: there the Window cannot
// grow (Unsupported), so the page shows the debug panel as an overlay.
return RaxDesktopHost.Run(provider, new DesktopHostOptions(), new RaxDesktopHostOptions(),
    async host =>
    {
        await using var window = await host.OpenWindowAsync<MainWindow>(new RaxWindowOptions { Width = 860, Height = 640 });
        await window.WaitForCloseAsync();
        return 0;
    });
