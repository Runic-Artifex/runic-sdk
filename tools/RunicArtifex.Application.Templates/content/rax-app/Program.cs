using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
#if (desktopHost)
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Desktop;
using RunicArtifex.Platform;
#if (gtk4)
using RunicArtifex.Desktop.Gtk4;
#endif
#else
using RunicArtifex.Application.Views.CsWebUi;
#endif
using RaxWindowApp;

await using var provider = new ServiceCollection().AddWorkspace().BuildServiceProvider(new ServiceProviderOptions
{
    ValidateScopes = true,
    ValidateOnBuild = true
});

#if (desktopHost)
var developing = string.Equals(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"), "Development", StringComparison.OrdinalIgnoreCase);
// In Development, View ▸ Developer Tools opens the Window's developer tools: WebView2's DevTools on Windows, WebKit's
// Web Inspector on Linux. macOS opens WKWebView's Web Inspector from Safari ▸ Develop instead, so it gets no item.
DesktopMenu[] menuBar = developing && !OperatingSystem.IsMacOS()
    ? [new DesktopMenu("View", [new DesktopMenuItem("Developer Tools", DesktopMenuItem.OpenDevToolsCommandId)])]
    : [];

// Fallbacks and limitations, such as a missing WebKitGTK runtime, are written to standard error and to
// DiagnosticsLog.Path, since a Windows application has no console.
#if (gtk4)
// Linux embeds WebKitGTK 6 through GTK 4, with the application ID that the desktop entry is named after. Windows uses
// WebView2 and macOS WKWebView.
var options = new DesktopHostOptions { DiagnosticSink = ReportDiagnostic, MenuBar = menuBar }.WithGtk4(ApplicationIdentity.Id);
#else
// Linux embeds WebKitGTK 4.1 through GTK 3. Windows uses WebView2 and macOS WKWebView.
var options = new DesktopHostOptions
{
    Linux = new() { EmbeddedBackend = LinuxEmbeddedBackend.Gtk3WebKit41 },
    DiagnosticSink = ReportDiagnostic,
    MenuBar = menuBar,
};
#endif

// Outside Development, the Window's pages get a Content-Security-Policy: scripts and connections only from the
// application itself, no string evaluation, no plugins, no foreign <base> and no framing. The Views Bridge needs
// nothing more: its state arrives as data. Development (dotnet rax dev and its development server) sends none.
#if (frontend == "sveltekit")
// SvelteKit starts the page with an inline script. vite.config.ts makes it add a policy of its own that allows
// only that script by its hash; the browser enforces both policies. style-src-attr allows exactly the style attribute
// of SvelteKit's route announcer (root.svelte in @sveltejs/kit 3.0.0 to 3.5.0) by its hash; update it with SvelteKit.
const string contentSecurityPolicy = "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src-attr 'unsafe-hashes' 'sha256-S8qMpvofolR8Mpjy4kQvEm7m1q8clzU4dfDH0AmvZjo='; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
#elif (frontend == "angular")
// Angular adds component styles as <style> elements.
const string contentSecurityPolicy = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
#else
const string contentSecurityPolicy = "default-src 'self'; script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
#endif
var hostOptions = new RaxDesktopHostOptions { ContentSecurityPolicy = developing ? null : contentSecurityPolicy };

// Opens Windows natively with the embedded WebView, falling back to an installed browser, on the event loop
// this platform and backend need. Call it before any await. RaxCsWebUiHost.Run(provider, RunAsync), from
// RunicArtifex.Application.Views.CsWebUi, runs the same application on CS-WebUI.
return RaxDesktopHost.Run(provider, options, hostOptions, RunAsync);
#else
// Opens Windows in an installed browser in app mode, with the platform WebView as a fallback, while the main
// thread waits for WebUI. RaxDesktopHost.Run(provider, RunAsync), from RunicArtifex.Application.Views.Desktop, runs the same
// application in a native window.
return RaxCsWebUiHost.Run(provider, RunAsync);
#endif

// The application is the same on every host: open the Window, then wait until it closes.
#if (withTranslations)
async Task<int> RunAsync(IRaxWindowHost host)
{
    // The application's language: RAX_LOCALE (RAX_LOCALE=de dotnet run starts in German), else the best match for
    // the operating system's languages. Save the user's choice and pass it here to keep it across starts.
    await provider.StartLanguageAsync(Environment.GetEnvironmentVariable("RAX_LOCALE"));
#else
static async Task<int> RunAsync(IRaxWindowHost host)
{
#endif
    await using var window = await host.OpenWindowAsync<WorkspaceWindow>(new RaxWindowOptions { Width = 1000, Height = 700 });
    await window.WaitForCloseAsync();
    return 0;
}
#if (desktopHost)

static void ReportDiagnostic(DesktopDiagnostic diagnostic) =>
    DiagnosticsLog.Write($"{diagnostic.Severity} {diagnostic.Code}: {diagnostic.Message} {diagnostic.Remediation}".TrimEnd());
#endif
