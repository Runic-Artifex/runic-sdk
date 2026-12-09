using Acme.App;
using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Desktop;

await using var provider = new ServiceCollection().AddAcmeApp().BuildServiceProvider(new ServiceProviderOptions
{
    ValidateScopes = true,
    ValidateOnBuild = true
});

// WebView2 on Windows, WebKitGTK 4.1 on Linux, WKWebView on macOS.
var options = new DesktopHostOptions { Linux = new() { EmbeddedBackend = LinuxEmbeddedBackend.Gtk3WebKit41 } };
var hostOptions = new RaxDesktopHostOptions
{
    ContentSecurityPolicy = "default-src 'self'; script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'"
};
return RaxDesktopHost.Run(provider, options, hostOptions, RunAsync);

static async Task<int> RunAsync(IRaxWindowHost host)
{
    await using var window = await host.OpenWindowAsync<CounterWindow>(new RaxWindowOptions { Width = 480, Height = 320 });
    await window.WaitForCloseAsync();
    return 0;
}
