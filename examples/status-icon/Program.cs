using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Application.Views.ReactiveUI;
using RunicArtifex.Desktop;
using RunicArtifex.Platform;
using RunicArtifex.Platform.Runtime;
using StatusIconSample;

const string ApplicationId = "dev.rax.examples.StatusIcon";

// A second launch hands its arguments to the running instance and ends.
var claim = await ApplicationInstance.ClaimAsync(ApplicationId, ApplicationLaunch.FromProcess(args));
if (claim is PlatformResult<ApplicationInstanceClaim>.Success { Value: ApplicationInstanceClaim.Forwarded }) return 0;
// Without a per-user runtime directory the sample still runs, but every launch starts its own instance.
await using var instance = (claim as PlatformResult<ApplicationInstanceClaim>.Success)?.Value is ApplicationInstanceClaim.Primary primary
    ? primary.Instance : null;
// Activations and launches arrive on worker threads; the application loop below, which owns the windows, reads them.
// Subscribe before start-up: a launch waits for the first handler.
var events = Channel.CreateUnbounded<object>();
if (instance is not null) instance.Launched += (_, launch) => events.Writer.TryWrite(launch);

var services = new ServiceCollection();
services.AddRaxReactiveModelContext();
services.AddScoped<CounterViewModel>();
services.AddRaxBridges();
// IRaxWindowPresentation, which the counter's Hide command uses.
services.AddRaxWindowService();
// Registers the application's IDesktopStatusIcon and IDesktopLoginStartup, among the other platform services.
services.AddRaxPlatformServices(ApplicationId);
await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

// The application starts without a window: only the icon in the desktop's status area.
// The loop below ends on ShutdownRequested, so Ctrl+C and SIGTERM shut it down in order also without a window.
return RaxDesktopHost.Run(provider, new DesktopHostOptions { HandlesShutdownWithoutWindow = true }, async host =>
{
    var icon = provider.GetRequiredService<IDesktopStatusIcon>();
    var startup = provider.GetRequiredService<IDesktopLoginStartup>();
    icon.Activated += (_, activation) => events.Writer.TryWrite(activation);
    // Ctrl+C, SIGTERM (systemctl stop, logging out) and SIGHUP end the loop below as Quit does; the host closes the
    // counter if it is open. Without this the signal would not end a loop that waits for activations.
    using var shutdown = host.Desktop.ShutdownRequested.Register(() => events.Writer.TryComplete());

    // A sandbox can change login startup but not report it; without a provider it cannot change either.
    var known = await startup.IsEnabledAsync();
    bool startsAtLogin = known is PlatformResult<bool>.Success { Value: true };
    bool canChange = known is not PlatformResult<bool>.Unavailable(PlatformUnavailableReason.ProviderNotConfigured);
    DesktopStatusIconState State() => new(new DesktopIcon { IconName = "applications-system" }, "Status icon sample")
    {
        Tooltip = "Click to open the counter",
        Menu =
        [
            new DesktopMenuItem(Title: "Open window", CommandId: "open"),
            new DesktopMenuItem(Title: "Start at login", CommandId: "login") { IsChecked = startsAtLogin, IsEnabled = canChange },
            new DesktopMenuSeparator(),
            new DesktopMenuItem(Title: "Quit", CommandId: "quit"),
        ],
    };
    if (await icon.ShowAsync(State()) is not PlatformResult<PlatformUnit>.Success)
        Console.Error.WriteLine("No status area is showing the icon yet; it appears once one starts.");

    IRaxWindow? window = null;
    Task? closed = null;
    await foreach (var item in events.Reader.ReadAllAsync())
    {
        if (item is DesktopStatusIconActivation { CommandId: "quit" }) break;
        if (item is DesktopStatusIconActivation { CommandId: "login" })
        {
            var changed = startsAtLogin
                ? await startup.DisableAsync()
                : await startup.EnableAsync(new LoginStartupRequest([]) { Reason = "Show the status icon after you log in." });
            if (changed is PlatformResult<PlatformUnit>.Success) startsAtLogin = !startsAtLogin;
            else Console.Error.WriteLine($"Start at login was not changed: {changed}");
            await icon.ShowAsync(State());
            continue;
        }
        if (closed is { IsCompleted: true }) { await window!.DisposeAsync(); window = null; }
        // The primary click, "Open window" and a second launch open the counter, or bring the open one forward, also
        // when its Hide command hid it. The launch's or the click's activation token lets the desktop give it focus.
        var context = (item as ApplicationLaunch)?.PlatformContext ?? (item as DesktopStatusIconActivation)?.PlatformContext;
        if (item is ApplicationLaunch || item is DesktopStatusIconActivation { Kind: DesktopStatusIconActivationKind.Primary } or DesktopStatusIconActivation { CommandId: "open" })
        {
            if (window is null)
            {
                window = await host.OpenWindowAsync<CounterWindow>(new RaxWindowOptions { Width = 480, Height = 320 }, context);
                closed = window.WaitForCloseAsync().AsTask();
            }
            else
                await window.Presentation.PresentAsync(context);
        }
    }
    if (window is not null) await window.DisposeAsync();
    await icon.HideAsync();
    return 0;
});
