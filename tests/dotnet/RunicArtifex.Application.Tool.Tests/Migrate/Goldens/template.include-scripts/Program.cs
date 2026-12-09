using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Desktop;
using RunicArtifex.Platform;
using Notes;

await using var provider = new ServiceCollection().AddWorkspace().BuildServiceProvider(new ServiceProviderOptions
{
    ValidateScopes = true,
    ValidateOnBuild = true
});

var developing = string.Equals(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"), "Development", StringComparison.OrdinalIgnoreCase);
// In Development, View ▸ Developer Tools opens the Window's developer tools: WebView2's DevTools on Windows, WebKit's
// Web Inspector on Linux. macOS opens WKWebView's Web Inspector from Safari ▸ Develop instead, so it gets no item.
DesktopMenu[] menuBar = developing && !OperatingSystem.IsMacOS()
    ? [new DesktopMenu("View", [new DesktopMenuItem("Developer Tools", DesktopMenuItem.OpenDevToolsCommandId)])]
    : [];

// Fallbacks and limitations, such as a missing WebKitGTK runtime, are written to standard error and to
// DiagnosticsLog.Path, since a Windows application has no console.
// Linux embeds WebKitGTK 4.1 through GTK 3. Windows uses WebView2 and macOS WKWebView.
var options = new DesktopHostOptions
{
    Linux = new() { EmbeddedBackend = LinuxEmbeddedBackend.Gtk3WebKit41 },
    DiagnosticSink = ReportDiagnostic,
    MenuBar = menuBar,
};

// Outside Development, the Window's pages get a Content-Security-Policy: scripts and connections only from the
// application itself, no string evaluation, no plugins, no foreign <base> and no framing. The Views Bridge needs
// nothing more: its state arrives as data. Development (dotnet runic dev and its development server) sends none.
const string contentSecurityPolicy = "default-src 'self'; script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
var hostOptions = new RaxDesktopHostOptions { ContentSecurityPolicy = developing ? null : contentSecurityPolicy };

// Opens Windows natively with the embedded WebView, falling back to an installed browser, on the event loop
// this platform and backend need. Call it before any await. RaxCsWebUiHost.Run(provider, RunAsync), from
// RunicArtifex.Application.Views.CsWebUi, runs the same application on CS-WebUI.
return RaxDesktopHost.Run(provider, options, hostOptions, RunAsync);

// The application is the same on every host: open the Window, then wait until it closes.
async Task<int> RunAsync(IRaxWindowHost host)
{
    // The application's language: RUNIC_LOCALE (RUNIC_LOCALE=de dotnet run starts in German), else the best match for
    // the operating system's languages. Save the user's choice and pass it here to keep it across starts.
    await provider.StartLanguageAsync(Environment.GetEnvironmentVariable("RUNIC_LOCALE"));
    await using var window = await host.OpenWindowAsync<WorkspaceWindow>(new RaxWindowOptions { Width = 1000, Height = 700 });
    await window.WaitForCloseAsync();
    return 0;
}

static void ReportDiagnostic(DesktopDiagnostic diagnostic) =>
    DiagnosticsLog.Write($"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message} {diagnostic.Remediation}".TrimEnd());
