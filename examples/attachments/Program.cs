using Attachments;
using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Desktop;

var services = new ServiceCollection();
services.AddScoped<ProfileViewModel>();
services.AddRaxViews();
await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

// RAX_APPLICATION_SERVE_ONLY=1 serves the surface without a window, for browser-smoke.mjs.
return RaxDesktopHost.Run(provider, new DesktopHostOptions(), new RaxDesktopHostOptions { MaximumUploadBytes = 50 * 1_048_576 },
    async host =>
    {
        await using var window = await host.OpenWindowAsync<ProfileWindow>(new RaxWindowOptions { Width = 640, Height = 640 });
        await window.WaitForCloseAsync();
        return 0;
    });
