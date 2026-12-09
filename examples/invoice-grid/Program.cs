using InvoiceGrid;
using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.CsWebUi;

var services = new ServiceCollection();
services.AddScoped<InvoiceViewModel>();
services.AddRaxViews();

using var provider = services.BuildServiceProvider(new ServiceProviderOptions
{
    ValidateScopes = true,
    ValidateOnBuild = true
});

return RaxCsWebUiHost.Run(provider, async host =>
{
    await using var window = await host.OpenWindowAsync<InvoiceWindow>();
    await window.WaitForCloseAsync();
    return 0;
});
