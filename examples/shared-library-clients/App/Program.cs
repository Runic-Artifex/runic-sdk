using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.CsWebUi;
using SharedLibraryApp;
using SharedUi;

var services = new ServiceCollection();
services.AddScoped<ShellViewModel>();
services.AddScoped<AboutViewModel>();
services.AddScoped<SupportViewModel>();
// The application's composition registers the Bridges of its own and SharedUi's ViewModels, and SharedUi's Views.
services.AddRaxViews();

using var provider = services.BuildServiceProvider(new ServiceProviderOptions
{
    ValidateScopes = true,
    ValidateOnBuild = true
});

return RaxCsWebUiHost.Run(provider, async host =>
{
    await using var window = await host.OpenWindowAsync<ShellWindow>();
    await window.WaitForCloseAsync();
    return 0;
});
