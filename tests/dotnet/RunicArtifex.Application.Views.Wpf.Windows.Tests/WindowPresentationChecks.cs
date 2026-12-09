using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Extensions.Logging;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Wpf;
using RunicArtifex.Desktop.Internal;
using RunicArtifex.Platform;
using TUnit.Core;

// B1 and B2 in WPF: WpfPlatformServices.ForWindowPresentation follows the window's activity, minimizes, hides and
// full-screens it, switches its title bar and its RaxWebViews' scheme, also before the window has a handle and for a
// view added later, logs a handler that throws and raises a change a handler causes after that handler.
internal sealed partial class WindowPresentationChecks
{
    [Test, NotInParallel("WpfSuite", Order = 41)]
    public async Task ThePresentationFollowsAndControlsTheWindow()
    {
        var log = new EventLog();
        var window = new Window { Width = 320, Height = 200, Title = "Runic WPF presentation" };
        var presentation = WpfPlatformServices.ForWindowPresentation(window, log);
        Program.Check(ReferenceEquals(presentation, WpfPlatformServices.ForWindowPresentation(window)),
            "A second call created another presentation for the window.");
        Program.Check(presentation.Features.HasFlag(RaxWindowPresentationFeatures.Activity | RaxWindowPresentationFeatures.PerWindowColorScheme),
            $"Features: {presentation.Features}.");
        try
        {
            // Before the window has a handle: the title bar follows once it has one.
            Program.Check(await presentation.SetColorSchemeAsync(DesktopColorScheme.Dark) is PlatformResult<PlatformUnit>.Success,
                "Setting the scheme before the window had a handle failed.");
            window.Show();
            var handle = new WindowInteropHelper(window).Handle;
            Program.Check(DarkMode(handle) == 1, $"The title bar of a window shown after the scheme was set is not dark: {DarkMode(handle)}.");
            Program.Check(presentation.ColorScheme == DesktopColorScheme.Dark, "The presentation does not report its scheme.");
            // A view added after the scheme was set opens with it.
            using var child = new RaxWebView();
            window.Content = child;
            Program.Check(child.OpeningColorScheme(DesktopColorScheme.Light) == (DesktopColorScheme.Dark, true),
                "A RaxWebView added later does not take the window's scheme.");

            // A handler that throws is logged; a change a handler causes comes after that handler.
            List<string> order = [];
            presentation.ActivityChanged += (_, _) => throw new InvalidOperationException("handler failure");
            presentation.ActivityChanged += (_, e) =>
            {
                order.Add($"start {e.Activity.IsMinimized}");
                if (e.Activity.IsMinimized) window.WindowState = WindowState.Normal;
                order.Add($"end {e.Activity.IsMinimized}");
            };
            Program.Check(await presentation.MinimizeAsync() is PlatformResult<PlatformUnit>.Success, "Minimizing failed.");
            Program.Check(order.Take(2).SequenceEqual(["start True", "end True"]) && order.Contains("start False"),
                $"Order: {string.Join(", ", order)}.");
            Program.Check(log.Events.Contains(1130), "A throwing handler was not logged as event 1130.");

            Program.Check(await presentation.SetVisibleAsync(false) is PlatformResult<PlatformUnit>.Success && !presentation.IsVisible && !window.IsVisible,
                "Hiding did not hide the window.");
            Program.Check(await presentation.SetVisibleAsync(true) is PlatformResult<PlatformUnit>.Success && presentation.IsVisible,
                "Showing did not show the window.");
            Program.Check(await presentation.SetFullScreenAsync(true) is PlatformResult<PlatformUnit>.Success
                && window.WindowStyle == WindowStyle.None && window.WindowState == WindowState.Maximized, "Full screen did not fill the monitor.");
            Program.Check(await presentation.SetFullScreenAsync(false) is PlatformResult<PlatformUnit>.Success
                && window.WindowStyle == WindowStyle.SingleBorderWindow && window.WindowState == WindowState.Normal, "Leaving full screen did not restore the window.");
            Program.Check(await presentation.SetDocumentEditedAsync(true) is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.BackendUnavailable },
                "WPF reported an edited mark.");
            await presentation.SetColorSchemeAsync(DesktopColorScheme.Light);
            Program.Check(DarkMode(handle) == 0, "The title bar did not turn light.");

            // #888: NoPreference gives the title bar the system's app mode, and again after the system announces a change
            // of it (here a title bar set the other way, then WM_SETTINGCHANGE "ImmersiveColorSet"); Light keeps its own.
            var system = WindowsWebView2Host.TitleBarDarkMode(DesktopColorScheme.NoPreference, WindowsWebView2Host.SystemUsesDarkTheme(),
                WebUiSystemTheme.IsHighContrast);
            await presentation.SetColorSchemeAsync(DesktopColorScheme.NoPreference);
            Program.Check(DarkMode(handle) == system, $"With NoPreference the title bar is {DarkMode(handle)}, the system's app mode {system}.");
            WindowsWebView2Host.SetImmersiveDarkMode(handle, 1 - system);
            AnnounceAppModeChange(handle);
            Program.Check(DarkMode(handle) == system, $"After an app mode change the title bar is {DarkMode(handle)}, the system's app mode {system}.");
            await presentation.SetColorSchemeAsync(DesktopColorScheme.Light);
            AnnounceAppModeChange(handle);
            Program.Check(DarkMode(handle) == 0, "An app mode change reached a title bar with Light.");
        }
        finally { window.Close(); }
        Program.Check(presentation.Activity == RaxWindowActivity.Closed, $"A closed window reported {presentation.Activity}.");
        Program.Check(await presentation.PresentAsync() is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.OwnerClosed },
            "A closed window did not report the owner closed.");
    }

    // sdk#897, W1b: maximize, restore and placement of a WPF window, in WPF's device-independent pixels.
    [Test, NotInParallel("WpfSuite", Order = 42)]
    public async Task ThePresentationMaximizesRestoresAndPlacesTheWindow()
    {
        var window = new Window
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 100, Top = 120, Width = 400, Height = 300,
            Title = "Runic WPF placement",
        };
        var presentation = WpfPlatformServices.ForWindowPresentation(window);
        Program.Check(presentation.Features.HasFlag(RaxWindowPresentationFeatures.Maximize | RaxWindowPresentationFeatures.Placement),
            $"Features: {presentation.Features}.");
        var changes = 0;
        presentation.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IRaxWindowPresentation.Placement)) changes++;
        };
        try
        {
            window.Show();
            RequirePlacement(presentation, 100, 120, 400, 300, maximized: false, "at open");

            Program.Check(await presentation.MaximizeAsync() is PlatformResult<PlatformUnit>.Success && window.WindowState == WindowState.Maximized,
                "Maximizing did not maximize the window.");
            RequirePlacement(presentation, 100, 120, 400, 300, maximized: true, "maximized");
            Program.Check(await presentation.MaximizeAsync() is PlatformResult<PlatformUnit>.Success && window.WindowState == WindowState.Maximized,
                "A second maximize did not keep the window maximized.");
            Program.Check(await presentation.RestoreAsync() is PlatformResult<PlatformUnit>.Success && window.WindowState == WindowState.Normal,
                "Restoring did not return the window to normal.");
            RequirePlacement(presentation, 100, 120, 400, 300, maximized: false, "restored");
            Program.Check(changes >= 2, $"PropertyChanged reported {changes} placement changes.");

            // New restored bounds for a window that the placement maximizes; restoring then returns to them.
            Program.Check(await presentation.SetPlacementAsync(new RaxWindowPlacement { X = 150, Y = 160, Width = 500, Height = 350, Maximized = true })
                is PlatformResult<PlatformUnit>.Success && window.WindowState == WindowState.Maximized, "The placement did not maximize the window.");
            RequirePlacement(presentation, 150, 160, 500, 350, maximized: true, "placed maximized");
            await presentation.RestoreAsync();
            Program.Check(Near(window.Left, 150) && Near(window.Top, 160) && Near(window.ActualWidth, 500) && Near(window.ActualHeight, 350),
                $"The window restored to {window.Left}, {window.Top}, {window.ActualWidth} x {window.ActualHeight}.");

            // Maximize leaves full screen; a window minimized while maximized restores to normal (D064.13).
            await presentation.SetFullScreenAsync(true);
            Program.Check(presentation.Placement is { FullScreen: true }, $"Full screen is not in {presentation.Placement}.");
            await presentation.MaximizeAsync();
            Program.Check(window.WindowStyle == WindowStyle.SingleBorderWindow && window.WindowState == WindowState.Maximized
                && presentation.Placement is { FullScreen: false, Maximized: true }, "Maximizing did not leave full screen.");
            await presentation.MinimizeAsync();
            await presentation.RestoreAsync();
            Program.Check(window.WindowState == WindowState.Normal, $"Restoring a minimized maximized window left it {window.WindowState}.");

            try
            {
                await presentation.SetPlacementAsync(new RaxWindowPlacement { X = 1 });
                throw new InvalidOperationException("A placement with X alone was accepted.");
            }
            catch (ArgumentException) { }
        }
        finally { window.Close(); }
        Program.Check(await presentation.MaximizeAsync() is PlatformResult<PlatformUnit>.Unavailable { Reason: PlatformUnavailableReason.OwnerClosed },
            "A closed window did not report the owner closed.");
    }

    private static bool Near(double actual, int expected) => Math.Abs(actual - expected) <= 1;

    private static void RequirePlacement(IRaxWindowPresentation presentation, int x, int y, int width, int height, bool maximized, string when) =>
        Program.Check(presentation.Placement is { X: { } px, Y: { } py } placement && Near(px, x) && Near(py, y) && Near(placement.Width, width)
            && Near(placement.Height, height) && placement.Maximized == maximized && !placement.FullScreen,
            $"The placement {when} is {presentation.Placement}.");

    // DWMWA_USE_IMMERSIVE_DARK_MODE, or its number before Windows 10 20H1.
    private static int DarkMode(nint handle) =>
        DwmGetWindowAttribute(handle, 20, out var value, sizeof(int)) >= 0 || DwmGetWindowAttribute(handle, 19, out value, sizeof(int)) >= 0 ? value : -1;

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    // The WM_SETTINGCHANGE that Windows broadcasts when the app mode changes, to this window only.
    private static void AnnounceAppModeChange(nint handle)
    {
        var area = Marshal.StringToHGlobalUni("ImmersiveColorSet");
        try { _ = SendMessage(handle, 0x001A, 0, area); }
        finally { Marshal.FreeHGlobal(area); }
    }

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint window, uint message, nuint wParam, nint lParam);

    private sealed class EventLog : ILoggerFactory
    {
        public List<int> Events { get; } = [];
        public ILogger CreateLogger(string categoryName) => new Logger(this);
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }

        private sealed class Logger(EventLog owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                owner.Events.Add(eventId.Id);
        }
    }
}
