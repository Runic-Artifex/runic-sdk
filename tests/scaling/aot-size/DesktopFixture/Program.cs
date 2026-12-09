using AotSize;
using AotSize.Models;
using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;

// The CS-WebUI fixture's application (../Fixture/Program.cs) on the RunicArtifex.Desktop host: the shell is the one window it
// opens. measure.mjs publishes it with K = 0 only.
var services = new ServiceCollection();
FixtureModels.Register(services);
services.AddRaxViews();

using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

return RaxDesktopHost.Run(provider, async host =>
{
    await using var window = await host.OpenWindowAsync<ShellWindow>();
    await window.WaitForCloseAsync();
    return 0;
});
