using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Text.Json;
using RunicArtifex.Desktop;
using RunicArtifex.Platform;

// B12 (I-066, I-073) on the Windows and macOS runners: the host lists its monitors and watches them, a window opens on
// and moves to a monitor, enters and leaves full screen, and a placement saved full-screen opens full-screen. On
// Windows a right-to-left window has a mirrored frame (WS_EX_LAYOUTRTL) while WebView2 still renders and hit-tests
// the page where it is shown (#389), and the web view takes the window's Language. On macOS the standard menus take
// DesktopHostOptions.StandardMenuTitles and positions are top-left (B-3): a window moved to the work area's top touches
// the menu bar, placements round-trip, and one saved by 0.11 opens at the same place. The runners have one monitor;
// two monitors need a VM (I-099).
internal static partial class MonitorSmoke
{
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(20);

    // German titles, as an application would take them from its translations.
    internal static readonly DesktopStandardMenuTitles GermanTitles = new()
    {
        About = "Über {0}", Hide = "{0} ausblenden", HideOthers = "Andere ausblenden", ShowAll = "Alle einblenden",
        Quit = "{0} beenden", File = "Ablage", Close = "Schließen", Edit = "Bearbeiten", Undo = "Widerrufen",
        Redo = "Wiederholen", Cut = "Ausschneiden", Copy = "Kopieren", Paste = "Einsetzen", SelectAll = "Alles auswählen",
        View = "Darstellung", ActualSize = "Originalgröße", ZoomIn = "Vergrößern", ZoomOut = "Verkleinern", Window = "Fenster",
        Minimize = "Im Dock ablegen", Zoom = "Zoomen", BringAllToFront = "Alle nach vorne bringen",
        OpenRecent = "Benutzte Dokumente", ClearMenu = "Einträge löschen",
    };

    private const string Page = """
        <!doctype html><html dir="rtl" lang="ar"><head><meta charset="utf-8"><script src="webui.js"></script>
        <title>Runic monitors</title><style>html,body{margin:0;height:100%;background:#fff}
        #target{position:absolute;left:40px;top:40px;width:160px;height:100px;border:0;background:rgb(255,0,0)}</style></head>
        <body><button id="target" type="button">هدف</button>
        <script>window.clicks = 0; document.getElementById('target').addEventListener('click', () => window.clicks++);</script></body></html>
        """;

    internal static async Task<int> RunAsync(DesktopHost host)
    {
        var monitors = await CheckMonitorsAsync(host);
        var primary = monitors[0];
        await CheckWatchAsync(host, monitors);
        DesktopWindowPlacement saved;
        await using (var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions { Content = new DesktopContent.Html(Page) }))
        {
            var window = await surface.OpenWindowAsync(new DesktopWindowOptions
            {
                Browser = BrowserKind.Embedded, Width = 520, Height = 360, MonitorId = primary.Id,
            });
            Require(window.Capabilities.HasFlag(DesktopWindowCapabilities.FullScreen | DesktopWindowCapabilities.MonitorPlacement),
                $"the window advertises FullScreen and MonitorPlacement, not {window.Capabilities}");
            var opened = await WaitForAsync(window, state => state.MonitorId == primary.Id, $"the monitor {primary.Id}");
            RequireInside(opened, primary.WorkArea, "opened on the chosen monitor");
            Console.WriteLine($"Monitors: opened on {primary.DisplayName} at {opened.X},{opened.Y}.");

            await window.MoveAsync(primary.WorkArea.X + 10, primary.WorkArea.Y + 10);
            await window.MoveToMonitorAsync(primary.Id);
            var centered = await WaitForAsync(window, state => state.X != primary.WorkArea.X + 10, "the window centered on the monitor");
            RequireInside(centered, primary.WorkArea, "moved to the monitor");
            await RequireThrowsAsync<ArgumentException>(() => window.MoveToMonitorAsync("rax-no-such-monitor").AsTask(), "an unknown monitor");

            var windowed = window.State!;
            await window.SetFullScreenAsync(true);
            var full = await WaitForAsync(window, static state => state.IsFullScreen, "full screen");
            Require(full.Placement.FullScreen, "the placement of a full-screen window records FullScreen");
            Require(full.Placement with { FullScreen = false } == windowed.Placement with { FullScreen = false },
                $"full screen kept the windowed placement {windowed.Placement}, got {full.Placement}");
            if (OperatingSystem.IsWindows()) Windows.RequireCovers(window.NativeHandle, primary.Bounds, captioned: false);
            Console.WriteLine($"Monitors: full screen {full}.");
            await window.SetFullScreenAsync(true); // Already full-screen: nothing changes.
            await window.SetFullScreenAsync(false);
            var restored = await WaitForAsync(window, static state => !state.IsFullScreen, "leaving full screen");
            Require(Near(restored.Width, windowed.Width) && Near(restored.Height, windowed.Height),
                $"leaving full screen restored {windowed}, got {restored}");
            if (OperatingSystem.IsWindows()) Windows.RequireCaptioned(window.NativeHandle);

            await window.SetFullScreenAsync(true);
            saved = (await WaitForAsync(window, static state => state.IsFullScreen, "full screen again")).Placement;
            await window.CloseAsync();
            Require(window.State?.Placement.FullScreen == true, "a window closed full-screen saves a full-screen placement");
            // macOS animates out of the closed window's full-screen space before another window can enter one.
            if (OperatingSystem.IsMacOS()) await Task.Delay(1500);
        }

        await using (var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions { Content = new DesktopContent.Html(Page) }))
        await using (var window = await surface.OpenWindowAsync(new DesktopWindowOptions { Browser = BrowserKind.Embedded, Placement = saved }))
        {
            await WaitForAsync(window, static state => state.IsFullScreen, "the full-screen placement restored full-screen");
            await window.SetFullScreenAsync(false);
            var windowed = await WaitForAsync(window, static state => !state.IsFullScreen, "leaving the restored full screen");
            Require(Near(windowed.Width, saved.Width) && Near(windowed.Height, saved.Height),
                $"the restored window left full screen to {saved}, got {windowed}");
            Console.WriteLine("PASS full-screen restore: a placement saved full-screen opened full-screen and left it to its bounds.");
        }

        // Before the kiosk window, which closes inside its own full-screen space: macOS animates out of that space after
        // the window has gone, and a window shown meanwhile is put back at the frame it was shown at once the space is
        // gone, seconds later and after any move made in between (#1000: the top-left window back at its placement's
        // 30,71 after MoveAsync). The restored window above left full screen (windowDidExitFullScreen:) before it closed.
        if (OperatingSystem.IsMacOS())
        {
            await MacOS.CheckTopLeftAsync(host, primary);
            await MacOS.CheckTitlesAsync(host);
        }

        await using (var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions { Content = new DesktopContent.Html(Page) }))
        await using (var kiosk = await surface.OpenWindowAsync(new DesktopWindowOptions { Browser = BrowserKind.Embedded, Kiosk = true }))
        {
            await RequireThrowsAsync<InvalidOperationException>(() => kiosk.SetFullScreenAsync(false).AsTask(), "a kiosk window leaving full screen");
            // A borderless AppKit window may refuse its own full-screen space (windowDidFailToEnterFullScreen:), as on
            // the macOS runner; Kiosk on macOS predates B12 and is reported, not required, here.
            var state = OperatingSystem.IsMacOS()
                ? await TryWaitForAsync(kiosk, static state => state.IsFullScreen, TimeSpan.FromSeconds(10))
                : await WaitForAsync(kiosk, static state => state.IsFullScreen, "the kiosk window full-screen");
            if (state is null) Console.WriteLine($"Monitors: the macOS kiosk window did not enter full screen: {kiosk.State}.");
            Require(kiosk.State?.Placement.FullScreen != true, "a kiosk window does not save a full-screen placement");
        }

        if (OperatingSystem.IsWindows())
        {
            await Windows.RightToLeftAsync(host);
        }
        Console.WriteLine("PASS monitors: list, watch, open and move on a monitor, full screen and its restore.");
        return 0;
    }

    private static async Task<ImmutableArray<DesktopMonitor>> CheckMonitorsAsync(DesktopHost host)
    {
        var result = await host.Monitors.ListAsync();
        if (result is not PlatformResult<ImmutableArray<DesktopMonitor>>.Success { Value: var monitors })
            throw new InvalidOperationException($"The host did not list its monitors: {result}.");
        foreach (var monitor in monitors) Console.WriteLine($"Monitors: {monitor}.");
        Require(monitors.Length > 0, "at least one monitor");
        Require(monitors[0].IsPrimary && monitors.Count(static monitor => monitor.IsPrimary) == 1, "one primary monitor, listed first");
        Require(monitors.Select(static monitor => monitor.Id).Distinct().Count() == monitors.Length
            && monitors.All(static monitor => monitor.Id.Length > 0 && monitor.DisplayName.Length > 0), "distinct identifiers and names");
        foreach (var monitor in monitors)
        {
            Require(monitor.Scale > 0 && monitor.Bounds.Width > 0 && monitor.Bounds.Height > 0, $"{monitor.Id} has a size and scale");
            Require(monitor.WorkArea.X >= monitor.Bounds.X && monitor.WorkArea.Y >= monitor.Bounds.Y
                && monitor.WorkArea.X + monitor.WorkArea.Width <= monitor.Bounds.X + monitor.Bounds.Width
                && monitor.WorkArea.Y + monitor.WorkArea.Height <= monitor.Bounds.Y + monitor.Bounds.Height,
                $"{monitor.Id}'s work area lies inside its bounds");
        }
        if (OperatingSystem.IsWindows()) Windows.RequireMatchesSystem(monitors);
        return monitors;
    }

    private static async Task CheckWatchAsync(DesktopHost host, ImmutableArray<DesktopMonitor> monitors)
    {
        using var cancellation = TestTimeouts.Cancellation(TimeSpan.FromSeconds(60));
        await using var watch = host.Monitors.WatchAsync(cancellation.Token).GetAsyncEnumerator(cancellation.Token);
        Require(await watch.MoveNextAsync(), "the watch reports");
        if (watch.Current is not PlatformResult<ImmutableArray<DesktopMonitor>>.Success { Value: var first })
            throw new InvalidOperationException($"Monitors: the watch did not start with a list: {watch.Current}.");
        if (!first.SequenceEqual(monitors))
        {
            // The work area can change between the two reads, as when the application finishes launching meanwhile: the
            // watch starts with the monitors at its start, which a new list then shows too.
            var now = await host.Monitors.ListAsync(cancellation.Token);
            Console.WriteLine($"Monitors: the watch started with {Describe(watch.Current)}; the list before it was {string.Join("; ", monitors)}; now {Describe(now)}.");
            Require(now is PlatformResult<ImmutableArray<DesktopMonitor>>.Success { Value: var current } && first.SequenceEqual(current),
                "the watch starts with the current monitors");
        }
        // A resolution change is a monitor change; it alters the session's display, so only on a disposable runner.
        if (OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("RAX_TEST_DISPLAY_SCALING") == "1")
        {
            var resolution = WindowsDpiSmoke.CurrentResolution();
            var (width, height) = resolution.Width == 1024 ? (1280, 1024) : (1024, 768);
            try
            {
                Require(WindowsDpiSmoke.SetResolution(width, height) == 0, $"the display accepts {width}x{height}");
                Require(await watch.MoveNextAsync() && watch.Current is PlatformResult<ImmutableArray<DesktopMonitor>>.Success { Value: var changed }
                    && changed[0].Bounds.Width == width && changed[0].Bounds.Height == height,
                    $"the watch reports the primary monitor at {width}x{height}: {watch.Current}");
                Console.WriteLine($"Monitors: the watch reported the resolution change to {width}x{height}.");
            }
            finally
            {
                _ = WindowsDpiSmoke.SetResolution(resolution.Width, resolution.Height);
            }
            Require(await watch.MoveNextAsync(), "the watch reports the resolution restored");
        }
        Console.WriteLine("PASS monitors watch.");
    }

    private static string Describe(PlatformResult<ImmutableArray<DesktopMonitor>> result) =>
        result is PlatformResult<ImmutableArray<DesktopMonitor>>.Success { Value: var list } ? string.Join("; ", list) : result.ToString();

    private static void RequireInside(DesktopWindowState state, DesktopRect area, string what)
    {
        Require(state.X is { } x && state.Y is { } y && x >= area.X - 16 && y >= area.Y - 16
            && x < area.X + area.Width && y < area.Y + area.Height, $"{what}: {state} inside {area}");
    }

    private static bool Near(int actual, int expected) => Math.Abs((long)actual - expected) <= 2;

    private static void Require(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("Monitors: expected " + what + ".");
    }

    private static async Task RequireThrowsAsync<T>(Func<Task> action, string what) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException($"Monitors: {what} did not throw {typeof(T).Name}.");
    }

    private static async Task<DesktopWindowState> WaitForAsync(DesktopWindow window, Func<DesktopWindowState, bool> condition, string expected)
    {
        var wait = TestTimeouts.Start(Deadline);
        var state = await TryWaitForAsync(window, condition, wait.Limit)
            ?? throw new TimeoutException($"Monitors: the window did not report {expected}; last state: {window.State?.ToString() ?? "<none>"}.");
        wait.Succeeded();
        return state;
    }

    private static async Task<DesktopWindowState?> TryWaitForAsync(DesktopWindow window, Func<DesktopWindowState, bool> condition, TimeSpan timeout)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (elapsed.Elapsed < timeout)
        {
            if (window.State is { } state && condition(state)) return state;
            await Task.Delay(50);
        }
        return null;
    }

    private static async Task<string?> ScriptAsync(DesktopSurface surface, string script) =>
        await surface.ExecuteJavaScriptAsync(script, TimeSpan.FromSeconds(15));

    private static partial class Windows
    {
        private const int GwlStyle = -16, GwlExStyle = -20;
        private const long WsCaption = 0x00C00000, WsExLayoutRtl = 0x00400000;

        internal static void RequireMatchesSystem(ImmutableArray<DesktopMonitor> monitors) =>
            Require(GetSystemMetrics(80) == monitors.Length, $"{GetSystemMetrics(80)} monitors (SM_CMONITORS), as listed");

        internal static void RequireCovers(nint window, DesktopRect bounds, bool captioned)
        {
            using var aware = new PerMonitorAware();
            Require(GetWindowRect(window, out var rect) != 0 && rect.Left == bounds.X && rect.Top == bounds.Y
                && rect.Right - rect.Left == bounds.Width && rect.Bottom - rect.Top == bounds.Height,
                $"the full-screen frame covers {bounds}, got {rect.Left},{rect.Top} {rect.Right - rect.Left}x{rect.Bottom - rect.Top}");
            Require(((long)GetWindowLongPtr(window, GwlStyle) & WsCaption) == 0 == !captioned, "a full-screen window without its caption");
        }

        internal static void RequireCaptioned(nint window) =>
            Require(((long)GetWindowLongPtr(window, GwlStyle) & WsCaption) == WsCaption, "the caption back after full screen");

        // #389: a mirrored frame (WS_EX_LAYOUTRTL) whose WebView2 child keeps its layout, renders the page where it is
        // shown and hit-tests a click where the user sees the page's element.
        internal static async Task RightToLeftAsync(DesktopHost host)
        {
            await using var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions { Content = new DesktopContent.Html(Page) });
            await using var window = await surface.OpenWindowAsync(new DesktopWindowOptions
            {
                Browser = BrowserKind.Embedded, Width = 520, Height = 360, Centered = true,
                LayoutDirection = DesktopLayoutDirection.RightToLeft, Language = "ar-EG",
            });
            var handle = window.NativeHandle;
            Require(((long)GetWindowLongPtr(handle, GwlExStyle) & WsExLayoutRtl) != 0, "WS_EX_LAYOUTRTL on the right-to-left window");
            var child = GetWindow(handle, 5); // GW_CHILD
            Require(child != 0, "the WebView2 child window");
            Require(((long)GetWindowLongPtr(child, GwlExStyle) & WsExLayoutRtl) == 0, "a WebView2 child without WS_EX_LAYOUTRTL");
            // WebView2 takes the closest language it ships for its UI and navigator.language: ar for ar-EG.
            var language = await ScriptAsync(surface, "return navigator.language;");
            var languages = await ScriptAsync(surface, "return JSON.stringify(navigator.languages);");
            Console.WriteLine($"Right to left: navigator.language {language}, navigator.languages {languages}.");
            Require(language is not null && (language == "ar" || language.StartsWith("ar-", StringComparison.Ordinal)),
                $"navigator.language in Arabic for Language ar-EG, got {language}");

            var ltr = await ProbeAsync(host, rightToLeft: false);
            var rtl = await ProbeAsync(surface, window);
            Console.WriteLine($"Right to left: left-to-right window {ltr}; right-to-left window {rtl}.");
            // Like the file drop smoke (#391): a runner whose desktop neither shows the window's pixels nor delivers its
            // input cannot check either direction.
            if (!ltr.ShownAtPage || !ltr.ClickedAtPage)
            {
                Console.WriteLine($"Right to left: rendering and hit-testing unverified on this runner: the left-to-right baseline failed too ({ltr}).");
                return;
            }
            // The red button where the page placed it: WebView2 does not render a mirrored page, and a click there reaches it.
            Require(rtl.ShownAtPage, $"the page's red button rendered at its own position in the right-to-left window: {rtl}");
            Require(rtl.ClickedAtPage, $"a click at the button's screen position in the right-to-left window reached it: {rtl}");
            Console.WriteLine("PASS right to left: mirrored frame, WebView2 renders and hit-tests the page unmirrored, Language reaches navigator.language.");
        }

        // What a user sees and where a click lands: the pixel at the button's page position and at its mirror image in
        // the WebView2 child, and whether a click at each reached the button.
        internal readonly record struct Probe(uint PagePixel, uint MirroredPixel, bool ClickedAtPage, bool ClickedAtMirror)
        {
            internal bool ShownAtPage => IsRed(PagePixel);
            public override string ToString() =>
                $"page position 0x{PagePixel:X6}{(IsRed(PagePixel) ? " (red)" : "")}, mirrored 0x{MirroredPixel:X6}{(IsRed(MirroredPixel) ? " (red)" : "")}, " +
                $"click at page position {(ClickedAtPage ? "reached" : "missed")}, at mirror {(ClickedAtMirror ? "reached" : "missed")}";
        }

        private static bool IsRed(uint pixel) => (pixel & 0xFF) > 200 && ((pixel >> 8) & 0xFF) < 80 && ((pixel >> 16) & 0xFF) < 80;

        private static async Task<Probe> ProbeAsync(DesktopHost host, bool rightToLeft)
        {
            await using var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions { Content = new DesktopContent.Html(Page) });
            await using var window = await surface.OpenWindowAsync(new DesktopWindowOptions
            {
                Browser = BrowserKind.Embedded, Width = 520, Height = 360, Centered = true,
                LayoutDirection = rightToLeft ? DesktopLayoutDirection.RightToLeft : DesktopLayoutDirection.LeftToRight,
            });
            return await ProbeAsync(surface, window);
        }

        private static async Task<Probe> ProbeAsync(DesktopSurface surface, DesktopWindow window)
        {
            await window.FocusAsync();
            // The runner's console can keep the foreground; topmost puts the window above it for the pixel and the click.
            await window.InvokeNativeAsync(handle => _ = SetWindowPos(handle, -1, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0040)); // HWND_TOPMOST, NOSIZE|NOMOVE|SHOWWINDOW
            var geometry = JsonElement.Parse(await ScriptAsync(surface,
                "const r = document.getElementById('target').getBoundingClientRect(); return JSON.stringify({ x: r.left + r.width / 2, y: r.top + r.height / 2, ratio: devicePixelRatio });")
                ?? "{}");
            double pageX = geometry.GetProperty("x").GetDouble(), pageY = geometry.GetProperty("y").GetDouble();
            double ratio = geometry.GetProperty("ratio").GetDouble();
            var child = GetWindow(window.NativeHandle, 5); // GW_CHILD
            Rect view;
            using (new PerMonitorAware()) Require(GetWindowRect(child, out view) != 0, "the WebView2 child's rectangle");
            int pageScreenX = view.Left + (int)Math.Round(pageX * ratio);
            int mirrorScreenX = view.Right - (int)Math.Round(pageX * ratio);
            int screenY = view.Top + (int)Math.Round(pageY * ratio);
            uint pagePixel = 0, mirroredPixel = 0;
            // The first frame may still be on its way.
            for (var waited = 0; waited < 3000; waited += 250)
            {
                await Task.Delay(250);
                using (new PerMonitorAware())
                {
                    var screen = GetDC(0);
                    pagePixel = GetPixel(screen, pageScreenX, screenY);
                    mirroredPixel = GetPixel(screen, mirrorScreenX, screenY);
                    _ = ReleaseDC(0, screen);
                }
                if (IsRed(pagePixel) || IsRed(mirroredPixel)) break;
            }
            Console.WriteLine($"Right to left: WebView2 child at {view.Left},{view.Top}-{view.Right},{view.Bottom}; button at page {pageX},{pageY} x{ratio}.");
            var atPage = await ClickAsync(surface, pageScreenX, screenY);
            var atMirror = !atPage && await ClickAsync(surface, mirrorScreenX, screenY);
            return new Probe(pagePixel, mirroredPixel, atPage, atMirror);
        }

        private static async Task<bool> ClickAsync(DesktopSurface surface, int x, int y)
        {
            var before = await ScriptAsync(surface, "return String(window.clicks);");
            using (new PerMonitorAware())
            {
                Require(SetCursorPos(x, y) != 0, "the pointer on the window");
                mouse_event(0x0002, 0, 0, 0, 0); // MOUSEEVENTF_LEFTDOWN
                mouse_event(0x0004, 0, 0, 0, 0); // MOUSEEVENTF_LEFTUP
            }
            for (var waited = 0; waited < 2000; waited += 100)
            {
                await Task.Delay(100);
                if (await ScriptAsync(surface, "return String(window.clicks);") != before) return true;
            }
            return false;
        }

        private readonly struct PerMonitorAware : IDisposable
        {
            private readonly nint _previous;
            public PerMonitorAware() => _previous = SetThreadDpiAwarenessContext(-4);
            public void Dispose() => _ = SetThreadDpiAwarenessContext(_previous);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static partial nint GetWindowLongPtr(nint window, int index);
        [LibraryImport("user32.dll")] private static partial nint GetWindow(nint window, uint command);
        [LibraryImport("user32.dll")] private static partial int GetWindowRect(nint window, out Rect rect);
        [LibraryImport("user32.dll")] private static partial int GetSystemMetrics(int index);
        [LibraryImport("user32.dll")] private static partial nint SetThreadDpiAwarenessContext(nint context);
        [LibraryImport("user32.dll")] private static partial int SetCursorPos(int x, int y);
        [LibraryImport("user32.dll")] private static partial void mouse_event(uint flags, int dx, int dy, int data, nint extra);
        [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);
        [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint context);
        [LibraryImport("gdi32.dll")] private static partial uint GetPixel(nint context, int x, int y);
        [LibraryImport("user32.dll")] private static partial int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    }

    private static partial class MacOS
    {
        // B-3 (D045.3): X and Y are the frame's top-left corner in points, measured down from the primary screen's top,
        // and placements say so with Origin; AppKit's frames are read here to check the conversion.
        internal static async Task CheckTopLeftAsync(DesktopHost host, DesktopMonitor primary)
        {
            var work = primary.WorkArea;
            Require(primary.Bounds.X == 0 && primary.Bounds.Y == 0, $"the primary screen's bounds at 0,0: {primary.Bounds}");
            Console.WriteLine($"Coordinates: primary bounds {primary.Bounds}, work area {work} (the menu bar is {work.Y} points high).");
            var target = new DesktopWindowPlacement
            {
                X = work.X + 30, Y = work.Y + 40, Width = 480, Height = 300, Origin = DesktopCoordinateOrigin.TopLeft,
            };
            DesktopWindowPlacement saved;
            NSRect savedFrame;
            await using (var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions { Content = new DesktopContent.Html(Page) }))
            {
                var window = await surface.OpenWindowAsync(new DesktopWindowOptions { Browser = BrowserKind.Embedded, Placement = target });
                // #1000: each step prints AppKit's frame right after it, and a failure prints every state and monitor
                // change since the window opened.
                await using var timeline = new Timeline(host, window);
                await LogStepAsync(window, timeline, "opened");
                var opened = await WaitForAsync(window, state => state.X == target.X && state.Y == target.Y,
                    $"the top-left placement's position {target.X},{target.Y}");
                Require(opened.Placement.Origin == DesktopCoordinateOrigin.TopLeft, $"a top-left placement reported: {opened.Placement}");
                await RequireReportedTopAsync(window, "opened from a top-left placement");
                await LogStepAsync(window, timeline, $"at the placement's position {target.X},{target.Y}");
                // A resize keeps the top-left corner, as on Windows and GTK; AppKit alone would keep the bottom-left one.
                await window.ResizeAsync(520, 340);
                await LogStepAsync(window, timeline, "after ResizeAsync(520, 340)");
                var resized = await WaitForAsync(window, static state => Near(state.Width, 520) && Near(state.Height, 340), "the size 520x340");
                Require(resized.X == target.X && resized.Y == target.Y, $"a resize kept the top-left corner {target.X},{target.Y}: {resized}");
                await window.ResizeAsync(target.Width, target.Height);
                await LogStepAsync(window, timeline, $"after ResizeAsync({target.Width}, {target.Height})");
                await WaitForAsync(window, state => Near(state.Width, target.Width) && Near(state.Height, target.Height), "the size back");

                // The work area's top is the menu bar's bottom edge: the frame's top touches the visible frame's top.
                await window.MoveAsync(work.X + 20, work.Y);
                await LogStepAsync(window, timeline, $"after MoveAsync({work.X + 20}, {work.Y})");
                await WaitForAsync(window, state => state.X == work.X + 20 && state.Y == work.Y, $"the position {work.X + 20},{work.Y}");
                var atTop = await RequireReportedTopAsync(window, "moved to the work area's top");
                Require(Math.Abs(atTop.Frame.MaxY - atTop.Visible.MaxY) < 1,
                    $"the frame's top ({atTop.Frame}) at the top of the primary screen's visible frame, below the menu bar ({atTop.Visible})");
                Console.WriteLine($"PASS top-left: MoveAsync({work.X + 20}, {work.Y}) put the frame's top below the menu bar ({atTop.Frame}).");

                // y = 0 is the primary screen's top edge, behind the menu bar. MoveAsync puts the title bar below the
                // menu bar itself (the work area's top, 0 with the menu bar hidden), and the window keeps it there.
                await window.MoveAsync(work.X + 20, 0);
                await LogStepAsync(window, timeline, $"after MoveAsync({work.X + 20}, 0)");
                if (await TryWaitForAsync(window, state => state.X == work.X + 20 && state.Y == work.Y, TimeSpan.FromSeconds(10)) is null)
                    throw new InvalidOperationException($"Monitors: MoveAsync({work.X + 20}, 0) did not put the window below the menu bar at "
                        + $"{work.X + 20},{work.Y}: {window.State} ({await DescribeFramesAsync(window)}).{timeline.Report()}");
                var kept = System.Diagnostics.Stopwatch.StartNew();
                while (kept.Elapsed < TimeSpan.FromSeconds(3))
                {
                    if (window.State is not { } state || state.X != work.X + 20 || state.Y != work.Y)
                        throw new InvalidOperationException($"Monitors: after MoveAsync({work.X + 20}, 0) the window left {work.X + 20},{work.Y} "
                            + $"after {kept.ElapsedMilliseconds} ms: {window.State} ({await DescribeFramesAsync(window)}).{timeline.Report()}");
                    await Task.Delay(100);
                }
                var zero = await RequireReportedTopAsync(window, "moved to y 0");
                Require(Math.Abs(zero.Frame.MaxY - zero.Visible.MaxY) < 1,
                    $"MoveAsync(x, 0) kept the title bar out from behind the menu bar ({await DescribeFramesAsync(window)})");
                Console.WriteLine($"PASS top-left: MoveAsync({work.X + 20}, 0) put the frame's top below the menu bar and kept it there ({zero.Frame}).");

                await window.MoveAsync(target.X!.Value, target.Y!.Value);
                await LogStepAsync(window, timeline, $"after MoveAsync({target.X}, {target.Y})");
                await WaitForAsync(window, state => state.X == target.X && state.Y == target.Y, "the position back");
                savedFrame = (await ReadFramesAsync(window)).Frame;
                await window.CloseAsync();
                saved = window.State!.Placement;
            }
            Require(saved.X == target.X && saved.Y == target.Y && saved.Origin == DesktopCoordinateOrigin.TopLeft,
                $"the saved placement at {target.X},{target.Y}, top-left: {saved}");

            // Saved and restored: the same position, top-left.
            await RequireRestoresAsync(host, saved, saved, savedFrame, "a saved top-left placement");
            // As Runic Artifex 0.11 saved it: the frame's AppKit bottom-left corner and no Origin. It opens at the same place and
            // then reports the top-left placement.
            var legacy = new DesktopWindowPlacement
            {
                X = (int)Math.Round(savedFrame.X), Y = (int)Math.Round(savedFrame.Y), Width = saved.Width, Height = saved.Height,
            };
            await RequireRestoresAsync(host, legacy, saved, savedFrame, "a bottom-left placement saved by 0.11");
            Console.WriteLine($"PASS top-left: the placement {saved} round-tripped, and the 0.11 placement {legacy} opened at the same place.");
        }

        private static async Task RequireRestoresAsync(DesktopHost host, DesktopWindowPlacement placement, DesktopWindowPlacement expected,
            NSRect frame, string what)
        {
            await using var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions { Content = new DesktopContent.Html(Page) });
            await using var window = await surface.OpenWindowAsync(new DesktopWindowOptions { Browser = BrowserKind.Embedded, Placement = placement });
            var restored = await WaitForAsync(window, state => state.X == expected.X && state.Y == expected.Y,
                $"{what} restored at {expected.X},{expected.Y}");
            Require(restored.Placement.Origin == DesktopCoordinateOrigin.TopLeft && restored.Placement.X == expected.X
                && restored.Placement.Y == expected.Y && Near(restored.Placement.Width, expected.Width)
                && Near(restored.Placement.Height, expected.Height), $"{what} reported as {expected}, got {restored.Placement}");
            var now = (await ReadFramesAsync(window)).Frame;
            Require(Math.Abs(now.X - frame.X) < 1 && Math.Abs(now.Y - frame.Y) < 1, $"{what} at the AppKit frame {frame}, got {now}");
        }

        // The frame and the reported state agree: Y is the primary screen's height less the frame's top.
        private static async Task<Frames> RequireReportedTopAsync(DesktopWindow window, string what)
        {
            var frames = await ReadFramesAsync(window);
            var state = window.State!;
            Require(state.X is { } x && state.Y is { } y && Math.Abs(frames.Frame.X - x) < 1
                && Math.Abs(frames.Primary.MaxY - frames.Frame.MaxY - y) < 1,
                $"{what}: the state {state} as the top-left corner of the AppKit frame {frames.Frame} on a primary screen {frames.Primary}");
            return frames;
        }

        private readonly record struct Frames(NSRect Frame, NSRect Primary, NSRect Visible, Space Space);

        // Where the window is among the Spaces, which a full-screen space closing changes (#1000).
        private readonly record struct Space(bool OnActiveSpace, bool Key, bool ApplicationActive, nint PresentationOptions)
        {
            public override string ToString() => $"on the active space {OnActiveSpace}, key {Key}, application active "
                + $"{ApplicationActive}, presentation options 0x{PresentationOptions:x}";
        }

        // For a failure: AppKit's frame and the primary screen's frame and visible frame, bottom-left coordinates.
        private static async Task<string> DescribeFramesAsync(DesktopWindow window)
        {
            var frames = await ReadFramesAsync(window);
            return $"AppKit frame {frames.Frame}, primary screen {frames.Primary}, visible frame {frames.Visible}, {frames.Space}";
        }

        // #1000: AppKit's frame right after a step's setFrameOrigin: or setContentSize:, the primary screen's visible
        // frame, the window's Space and its reported state and placement, printed and kept on the timeline.
        private static async Task LogStepAsync(DesktopWindow window, Timeline timeline, string step)
        {
            var frames = await ReadFramesAsync(window);
            var line = $"{step}: AppKit frame {frames.Frame}, visible frame {frames.Visible}, {frames.Space}; state {Brief(window.State)}";
            Console.WriteLine($"Coordinates: {timeline.Add(line)}.");
        }

        // The window's frame and the primary screen's frame and visible frame, in AppKit's bottom-left coordinates.
        private static async Task<Frames> ReadFramesAsync(DesktopWindow window)
        {
            Frames frames = default;
            await window.InvokeNativeAsync(handle =>
            {
                var screens = Send(Class("NSScreen"), Sel("screens"));
                var primary = Arg(screens, Sel("objectAtIndex:"), 0);
                var application = Send(Class("NSApplication"), Sel("sharedApplication"));
                var space = new Space(SendBool(handle, Sel("isOnActiveSpace")) != 0, SendBool(handle, Sel("isKeyWindow")) != 0,
                    SendBool(application, Sel("isActive")) != 0, Send(application, Sel("currentSystemPresentationOptions")));
                frames = new Frames(RectOf(handle, "frame"), RectOf(primary, "frame"), RectOf(primary, "visibleFrame"), space);
            });
            return frames;
        }

        private static string Brief(DesktopWindowState? state) => state is null ? "<none>"
            : $"{state.X},{state.Y} {state.Width}x{state.Height}{(state.IsMaximized ? " maximized" : "")}{(state.IsFullScreen ? " full-screen" : "")}, "
                + $"placement {state.Placement.X},{state.Placement.Y} {state.Placement.Width}x{state.Placement.Height}";

        // #1000: the window's state changes and the monitor changes since the window opened, in order, for a failure.
        private sealed class Timeline : IAsyncDisposable
        {
            private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
            private readonly List<string> _entries = [];
            private readonly CancellationTokenSource _stop = new();
            private readonly DesktopWindow _window;
            private readonly Task _monitors;

            internal Timeline(DesktopHost host, DesktopWindow window)
            {
                _window = window;
                window.StateChanged += OnStateChanged;
                Add($"state {Brief(window.State)}");
                _monitors = WatchMonitorsAsync(host, _stop.Token);
            }

            // Adds an entry and returns it with its time.
            internal string Add(string entry)
            {
                var timed = $"+{_clock.ElapsedMilliseconds} ms {entry}";
                lock (_entries) _entries.Add(timed);
                return timed;
            }

            internal string Report()
            {
                lock (_entries) return Environment.NewLine + "Since the window opened:" + Environment.NewLine + "  "
                    + string.Join(Environment.NewLine + "  ", _entries);
            }

            private void OnStateChanged(object? sender, DesktopWindowStateChangedEventArgs args) => Add($"state {Brief(args.State)}");

            private async Task WatchMonitorsAsync(DesktopHost host, CancellationToken cancellationToken)
            {
                try
                {
                    await foreach (var monitors in host.Monitors.WatchAsync(cancellationToken).WithCancellation(cancellationToken))
                        Add($"monitors {Describe(monitors)}");
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                }
                catch (Exception error)
                {
                    Add($"the monitor watch failed: {error.GetType().Name}: {error.Message}");
                }
            }

            public async ValueTask DisposeAsync()
            {
                _window.StateChanged -= OnStateChanged;
                await _stop.CancelAsync();
                await _monitors;
                _stop.Dispose();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal readonly record struct NSRect(double X, double Y, double Width, double Height)
        {
            internal double MaxY => Y + Height;
        }

        // Apple silicon returns the rectangle in registers through objc_msgSend; x86-64 needs objc_msgSend_stret.
        private static NSRect RectOf(nint target, string selector) => RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? SendRect(target, Sel(selector))
            : SendRectStret(target, Sel(selector));

        // The standard menus Runic Artifex completed carry the application's titles, and DesktopHost.SetStandardMenuTitles
        // retitles them while the application runs (S3).
        internal static async Task CheckTitlesAsync(DesktopHost host)
        {
            await using var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions { Content = new DesktopContent.Html(Page) });
            await using var window = await surface.OpenWindowAsync(new DesktopWindowOptions { Browser = BrowserKind.Embedded });
            var found = await ReadMenusAsync(window);
            foreach (var line in found) Console.WriteLine($"Menu titles: {line}");
            string[] expected = ["Bearbeiten: Widerrufen, Wiederholen, , Ausschneiden, Kopieren, Einsetzen, Alles auswählen",
                "Ablage: Schließen", "Fenster: Im Dock ablegen, Zoomen, , Alle nach vorne bringen"];
            // AppKit appends its own items, such as AutoFill and Dictation to Edit and the windows to Window.
            foreach (var menu in expected)
                Require(found.Any(line => line.StartsWith(menu, StringComparison.Ordinal)), $"the menu \"{menu}\"");
            Require(found.Any(static line => line.StartsWith("Darstellung: Originalgröße, Vergrößern", StringComparison.Ordinal)), "the Darstellung menu");
            Require(found.Any(static line => line.Contains("ausblenden, Andere ausblenden, Alle einblenden", StringComparison.Ordinal)
                && line.Contains(" beenden", StringComparison.Ordinal) && line.Contains("Über ", StringComparison.Ordinal)),
                "the application menu with the name in place of {0}");
            Console.WriteLine("PASS macOS menu titles: the standard menus took DesktopHostOptions.StandardMenuTitles.");

            host.SetStandardMenuTitles(null);
            string[] english = ["Edit: Undo, Redo, , Cut, Copy, Paste, Select All", "File: Close", "Window: Minimize, Zoom, , Bring All to Front",
                "View: Actual Size, Zoom In"];
            for (var waited = 0; ; waited += 100)
            {
                found = await ReadMenusAsync(window);
                if (english.All(menu => found.Any(line => line.StartsWith(menu, StringComparison.Ordinal)))
                    && found.Any(static line => line.Contains("Hide Others, Show All", StringComparison.Ordinal) && line.Contains("Quit ", StringComparison.Ordinal)))
                    break;
                if (waited > 5000)
                {
                    foreach (var line in found) Console.WriteLine($"Menu titles after SetStandardMenuTitles: {line}");
                    throw new InvalidOperationException("Menu titles: SetStandardMenuTitles(null) did not return the standard menus to English.");
                }
                await Task.Delay(100);
            }
            host.SetStandardMenuTitles(GermanTitles);
            for (var waited = 0; !(await ReadMenusAsync(window)).Any(static line => line.StartsWith("Bearbeiten: Widerrufen", StringComparison.Ordinal)); waited += 100)
            {
                if (waited > 5000) throw new InvalidOperationException("Menu titles: SetStandardMenuTitles did not apply the German titles again.");
                await Task.Delay(100);
            }
            Console.WriteLine("PASS macOS menu titles: DesktopHost.SetStandardMenuTitles retitled the open standard menus.");
        }

        private static async Task<List<string>> ReadMenusAsync(DesktopWindow window)
        {
            string? failure = null;
            List<string> found = [];
            await window.InvokeNativeAsync(_ =>
            {
                try
                {
                    var mainMenu = Send(Send(Class("NSApplication"), Sel("sharedApplication")), Sel("mainMenu"));
                    foreach (var item in Items(mainMenu))
                    {
                        var submenu = Send(item, Sel("submenu"));
                        found.Add(Text(Send(item, Sel("title"))) + ": " + string.Join(", ", Items(submenu).Select(static entry => Text(Send(entry, Sel("title"))))));
                    }
                }
                catch (Exception error) { failure = error.ToString(); }
            });
            if (failure is not null) throw new InvalidOperationException("Menu titles: " + failure);
            return found;
        }

        private static IEnumerable<nint> Items(nint menu)
        {
            if (menu == 0) yield break;
            for (nint index = 0, count = Send(menu, Sel("numberOfItems")); index < count; index++)
                yield return Arg(menu, Sel("itemAtIndex:"), index);
        }

        private static string Text(nint value) => value == 0 ? "" : Marshal.PtrToStringUTF8(Send(value, Sel("UTF8String"))) ?? "";

        private const string ObjC = "/usr/lib/libobjc.A.dylib";
        [LibraryImport(ObjC, EntryPoint = "objc_getClass", StringMarshalling = StringMarshalling.Utf8)] private static partial nint Class(string name);
        [LibraryImport(ObjC, EntryPoint = "sel_registerName", StringMarshalling = StringMarshalling.Utf8)] private static partial nint Sel(string name);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Send(nint target, nint selector);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial nint Arg(nint target, nint selector, nint value);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial byte SendBool(nint target, nint selector);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend")] private static partial NSRect SendRect(nint target, nint selector);
        [LibraryImport(ObjC, EntryPoint = "objc_msgSend_stret")] private static partial NSRect SendRectStret(nint target, nint selector);
    }
}
