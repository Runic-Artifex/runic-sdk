using System.Diagnostics;
using RunicArtifex.Desktop;

// --accessibility: the page a screen reader meets, read and changed through the platform's accessibility API by a
// separate process, tests/native/RunicArtifex.Desktop.AccessibilityProbe, as a screen reader reads it. The fixture opens the
// window, starts the probe with its process ID and does what the page asks of the host: AnnounceAsync. It passes when
// the probe passes and has pressed Finish. The GTK 4 smoke links this file for GTK 3 and GTK 4, and the WPF Windows
// tests for a RaxWebView, whose WPF window announces through WpfPlatformServices (announce).
internal static class AccessibilitySmoke
{
    // The page's controls; the probe looks for them by these names (AccessibilityProbe/Fixture.cs).
    internal const string Page = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><script src="webui.js"></script>
        <title>Runic accessibility fixture</title>
        <style>body { font: 16px system-ui; } [role=option][aria-selected=true] { font-weight: bold; }</style></head>
        <body><main><h1>Accessibility fixture</h1>
        <p><label for="volume">Volume</label> <input id="volume" type="range" min="0" max="10" step="1" value="3"></p>
        <p><label for="copies">Copies</label> <input id="copies" type="number" min="1" max="9" value="2"></p>
        <p><span id="keep" role="spinbutton" tabindex="0" aria-label="Restore points to keep"
              aria-valuenow="5" aria-valuemin="1" aria-valuemax="50" aria-valuetext="5 restore points">5</span>
           <button id="more" type="button">Keep more</button></p>
        <p><label for="fruit">Fruit</label>
           <select id="fruit" size="3"><option>Apple</option><option selected>Pear</option><option>Plum</option></select></p>
        <ul id="colour" role="listbox" aria-label="Colour" tabindex="0" aria-activedescendant="red">
          <li id="red" role="option" aria-selected="true">Red</li>
          <li id="green" role="option" aria-selected="false">Green</li>
          <li id="blue" role="option" aria-selected="false">Blue</li></ul>
        <button id="next-colour" type="button">Next colour</button>
        <p><output id="status" aria-live="polite">Nothing saved yet</output></p>
        <button id="save" type="button">Save</button>
        <button id="announce" type="button">Announce</button>
        <button id="alert" type="button">Alert</button>
        <button id="finish" type="button">Finish</button></main>
        <script>
        const keep = document.getElementById('keep');
        function setKeep(value) {
          value = Math.min(50, Math.max(1, value));
          keep.setAttribute('aria-valuenow', String(value));
          keep.setAttribute('aria-valuetext', value + ' restore points');
          keep.textContent = String(value);
        }
        keep.addEventListener('keydown', event => {
          const now = Number(keep.getAttribute('aria-valuenow'));
          const step = { ArrowUp: 1, ArrowDown: -1, PageUp: 10, PageDown: -10 }[event.key];
          if (step) setKeep(now + step);
          else if (event.key === 'Home') setKeep(1);
          else if (event.key === 'End') setKeep(50);
          else return;
          event.preventDefault();
        });
        document.getElementById('more').addEventListener('click', () => setKeep(Number(keep.getAttribute('aria-valuenow')) + 1));
        const colours = [...document.querySelectorAll('#colour [role=option]')];
        function selectColour(option) {
          for (const other of colours) other.setAttribute('aria-selected', String(other === option));
          document.getElementById('colour').setAttribute('aria-activedescendant', option.id);
        }
        for (const option of colours) option.addEventListener('click', () => selectColour(option));
        document.getElementById('next-colour').addEventListener('click', () => {
          const current = colours.findIndex(option => option.getAttribute('aria-selected') === 'true');
          selectColour(colours[(current + 1) % colours.length]);
        });
        let saved = 0;
        document.getElementById('save').addEventListener('click', () => {
          document.getElementById('status').textContent = 'Saved version ' + (++saved);
        });
        document.getElementById('announce').addEventListener('click', () => { window.__raxRequest = 'announce'; });
        document.getElementById('alert').addEventListener('click', () => { window.__raxRequest = 'alert'; });
        document.getElementById('finish').addEventListener('click', () => { window.__raxRequest = 'finish'; });
        </script></body></html>
        """;

    // --region: a host page whose region shows a guest's page in a cross-site frame, as region mode does (#866); the probe
    // (--region) finds and presses the guest's button inside the region through the accessibility API, then the host's
    // Finish. The guest's page tells the host page of the press.
    internal const string RegionPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><script src="webui.js"></script>
        <title>Runic accessibility fixture</title>
        <style>body { font: 16px system-ui; } iframe { width: 100%; height: 260px; border: 1px solid #888; }</style></head>
        <body><main><h1>Region fixture</h1>
        <iframe id="region" sandbox="allow-scripts allow-same-origin allow-forms" title="Region guest"></iframe>
        <button id="finish" type="button">Finish</button></main>
        <script>
        window.__regionPressed = false;
        const frame = document.getElementById('region');
        addEventListener('message', event => { if (event.source === frame.contentWindow && event.data === 'pressed') window.__regionPressed = true; });
        document.getElementById('finish').addEventListener('click', () => { window.__raxRequest = 'finish'; });
        </script></body></html>
        """;

    internal const string RegionGuestPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Region guest</title></head>
        <body><main><h1>System check</h1><button id="run" type="button">Run system check</button></main>
        <script>document.getElementById('run').addEventListener('click', () => parent.postMessage('pressed', '*'));</script></body></html>
        """;

    // --side-panel (sdk#864 P6): a page with a side panel open on its right edge (DesktopWindow.OpenSidePanelAsync). The
    // panel's page (#side-panel) is a named complementary landmark with one button; the page's Dock panel left asks the
    // fixture to move the panel (AccessibilityProbe/SidePanelScenario.cs). Every embedded host has the panel, so any
    // refusal fails.
    internal const string SidePanelPage = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><script src="webui.js"></script>
        <title>Runic accessibility fixture</title><style>body { font: 16px system-ui; }</style>
        <script>
        addEventListener('DOMContentLoaded', () => {
          if (location.hash !== '#side-panel') return;
          document.title = 'Side panel';
          document.body.innerHTML = '<aside aria-label="Debug tools"><button id="panel" type="button">Panel action</button></aside>';
        });
        </script></head>
        <body><main><h1>Side panel fixture</h1>
        <button id="page" type="button">Page action</button>
        <button id="dock" type="button">Dock panel left</button>
        <button id="finish" type="button">Finish</button></main>
        <script>
        document.getElementById('dock').addEventListener('click', () => { window.__raxRequest = 'dock-left'; });
        document.getElementById('finish').addEventListener('click', () => { window.__raxRequest = 'finish'; });
        </script></body></html>
        """;

    // The panel's width, which the side panel fixture's 440-wide window at x 280 leaves room for in a 1024-wide work area.
    private const int SidePanelWidth = 240;

    // The window's bounds and the work areas of the monitors, for a refusal's message.
    internal static async Task<string> DescribeRoomAsync(DesktopHost host, DesktopWindow window)
    {
        var state = window.State;
        var monitors = await host.Monitors.ListAsync();
        var areas = monitors is RunicArtifex.Platform.PlatformResult<System.Collections.Immutable.ImmutableArray<RunicArtifex.Platform.DesktopMonitor>>.Success { Value: var list }
            ? string.Join("; ", list.Select(monitor => $"{monitor.Id}{(monitor.Id == state?.MonitorId ? " (the window's)" : "")} work area {monitor.WorkArea} at scale {monitor.Scale}"))
            : $"monitors unavailable ({monitors})";
        return $"window bounds {state?.Bounds}, visible {state?.VisibleBounds}, maximized {state?.IsMaximized}, snapped {state?.IsSnapped}; {areas}";
    }

    internal const string PoliteAnnouncement = "Runic polite announcement";
    internal const string AssertiveAnnouncement = "Runic assertive announcement";

    // probe: the probe's command and its own arguments, everything after --probe, e.g.
    // "--probe dotnet path/RunicArtifex.Desktop.AccessibilityProbe.dll --receipt receipt.json"; the fixture adds --pid and
    // --host: gtk3, gtk4, webview2, wkwebview or wpf, which selects the probe's expectations.
    internal static IReadOnlyList<string> ProbeCommand(string[] args)
    {
        var index = Array.IndexOf(args, "--probe");
        return index >= 0 && index + 1 < args.Length
            ? args[(index + 1)..]
            : throw new ArgumentException("--accessibility needs --probe <command> [arguments].");
    }

    // announce: how the host announces, when not through the window's DesktopWindow.AnnounceAsync. focusWindowItself:
    // puts the keyboard focus on the window itself before the assertive message and reports whether it is there
    // (WindowsAnnouncementFocus, sdk#1181). pageTakesFocusBack: reports whether the page then took the focus back by
    // itself (sdk#1204); without it, the fixture gives the focus back to the page after the message.
    internal static async Task<int> RunAsync(DesktopHost host, string hostName, IReadOnlyList<string> probe,
        Func<string, DesktopAnnouncementPriority, CancellationToken, Task>? announce = null, bool region = false, bool sidePanel = false,
        Func<DesktopWindow, bool, ValueTask>? pressTab = null, Func<DesktopWindow, ValueTask<bool>>? focusWindowItself = null,
        Func<DesktopWindow, ValueTask<bool>>? pageTakesFocusBack = null)
    {
        if (region) probe = [.. probe, "--region"];
        if (sidePanel) probe = [.. probe, "--side-panel"];
        // The probe starts first and registers for events, as a screen reader runs before the application: WebKitGTK's
        // web process reads the registered events when it starts.
        var start = new ProcessStartInfo(probe[0]) { UseShellExecute = false, RedirectStandardOutput = true };
        foreach (var argument in probe.Skip(1)) start.ArgumentList.Add(argument);
        start.ArgumentList.Add("--pid");
        start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--host");
        start.ArgumentList.Add(hostName);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("The probe did not start.");
        var listening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // "PROBE REQUEST tab" or "shift-tab": the side panel scenario asks the fixture to press Tab or Shift+Tab as a user
        // does (pressTab), which the probe cannot post to another process's window.
        var keyRequests = System.Threading.Channels.Channel.CreateUnbounded<bool>();
        var output = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                Console.WriteLine(line);
                if (line == "PROBE LISTENING") listening.TrySetResult();
                else if (line is "PROBE REQUEST tab" or "PROBE REQUEST shift-tab") keyRequests.Writer.TryWrite(line.EndsWith("shift-tab", StringComparison.Ordinal));
            }
            listening.TrySetException(new InvalidOperationException("The probe exited before it listened for events."));
        });
        await listening.Task.WaitScaledAsync(TimeSpan.FromSeconds(60));

        await using var guest = region ? await host.CreateSurfaceAsync(new DesktopSurfaceOptions { Content = new DesktopContent.Html(RegionGuestPage) }) : null;
        await using var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions { Content = new DesktopContent.Html(region ? RegionPage : sidePanel ? SidePanelPage : Page) });
        // The side panel needs room beside the window in any runner's work area (1024 wide or more): a small window
        // at an explicit position, as --side-panel opens it.
        await using var window = await surface.OpenWindowAsync(sidePanel
            ? new DesktopWindowOptions { Browser = BrowserKind.Embedded, Width = 440, Height = 360, X = 280, Y = 120 }
            : new DesktopWindowOptions { Browser = BrowserKind.Embedded, Width = 720, Height = 640 });
        await window.FocusAsync();
        if (announce is null && !window.Capabilities.HasFlag(DesktopWindowCapabilities.Announcements))
            throw new InvalidOperationException("The embedded window does not report announcements.");
        announce ??= (message, priority, cancellationToken) => window.AnnounceAsync(message, priority, cancellationToken).AsTask();
        if (await surface.ExecuteJavaScriptAsync("return document.title;", TimeSpan.FromSeconds(20)) != "Runic accessibility fixture")
            throw new InvalidOperationException("The fixture page did not load.");
        if (guest is not null)
        {
            // The guest's frame launch address on the other loopback family, as region mode's guest answers region-attach.
            var launch = await guest.BeginFrameLaunchAsync(RunicArtifex.Desktop.Internal.RegionFrames.Origin(surface.Url), allowSameSite: true,
                measuresHeight: false, CancellationToken.None);
            await surface.ExecuteJavaScriptAsync(
                $"document.getElementById('region').src = {System.Text.Json.Nodes.JsonValue.Create(launch.Url.AbsoluteUri).ToJsonString()}; return '';");
            Console.WriteLine($"ACCESSIBILITY region frame from {RunicArtifex.Desktop.Internal.RegionFrames.Origin(launch.Url)}{(launch.SameSite ? " (same-site)" : "")}.");
        }
        if (sidePanel)
        {
            // CheckSidePanel answers from the last reported state, which arrives after the window opened.
            await TestTimeouts.UntilAsync(() => window.State?.Bounds is not null, TimeSpan.FromSeconds(10), TimeSpan.FromMilliseconds(50),
                CancellationToken.None);
            await Task.Delay(600);
            var check = window.CheckSidePanel(DesktopWindowEdge.Right, SidePanelWidth);
            // Any refusal fails: every embedded host has the panel (Unsupported would be a regression), and the fixture fits
            // the runner's work area (NoRoom).
            if (check is not null)
                throw new InvalidOperationException($"The side panel fixture's panel would be refused ({check}): {await DescribeRoomAsync(host, window)}.");
            var opened = await window.OpenSidePanelAsync(new DesktopSidePanelOptions { Edge = DesktopWindowEdge.Right, Width = SidePanelWidth, Path = "#side-panel" });
            if (opened is not DesktopSidePanelResult.Opened)
                throw new InvalidOperationException($"The side panel fixture's panel did not open ({opened}): {await DescribeRoomAsync(host, window)}.");
            Console.WriteLine("ACCESSIBILITY side panel open on the right edge.");
        }
        Console.WriteLine($"ACCESSIBILITY READY host={hostName}.");
        using var deadline = TestTimeouts.Cancellation(TimeSpan.FromMinutes(5));
        var exited = process.WaitForExitAsync(deadline.Token);
        var finished = false;
        while (!exited.IsCompleted)
        {
            while (keyRequests.Reader.TryRead(out var shift))
            {
                if (pressTab is null) throw new InvalidOperationException("The probe asked for Tab, which this fixture cannot press.");
                await pressTab(window, shift);
                Console.WriteLine($"ACCESSIBILITY pressed {(shift ? "Shift+Tab" : "Tab")}.");
            }
            var request = await surface.ExecuteJavaScriptAsync(
                "const request = window.__raxRequest || ''; window.__raxRequest = ''; return request;",
                TimeSpan.FromSeconds(20), cancellationToken: deadline.Token);
            if (request == "announce")
            {
                await announce(PoliteAnnouncement, DesktopAnnouncementPriority.Polite, deadline.Token);
                Console.WriteLine("ACCESSIBILITY announced the polite message.");
            }
            else if (request == "alert")
            {
                var onWindow = focusWindowItself is not null && await focusWindowItself(window);
                await announce(AssertiveAnnouncement, DesktopAnnouncementPriority.Assertive, deadline.Token);
                Console.WriteLine("ACCESSIBILITY announced the assertive message"
                    + (focusWindowItself is null ? "." : onWindow ? " after the focus was on the window itself." : "; the focus did not go to the window itself."));
                if (onWindow && pageTakesFocusBack is not null)
                {
                    // Keys typed after a screen reader's activation reach the page, not the window (sdk#1204).
                    if (!await pageTakesFocusBack(window))
                        throw new InvalidOperationException("The keyboard focus stayed on the window itself instead of returning to the page (sdk#1204).");
                    Console.WriteLine("ACCESSIBILITY the page took the keyboard focus back from the window itself.");
                }
                else if (focusWindowItself is not null)
                {
                    await window.FocusAsync(deadline.Token);
                }
            }
            else if (request == "dock-left")
            {
                var refusal = await window.SidePanel!.MoveToEdgeAsync(DesktopWindowEdge.Left, deadline.Token);
                if (refusal is not null) throw new InvalidOperationException($"The side panel fixture's panel did not move to the left edge: {refusal}.");
                Console.WriteLine("ACCESSIBILITY side panel moved to the left edge.");
            }
            else if (request == "finish")
            {
                finished = true;
            }
            await Task.WhenAny(exited, Task.Delay(50, deadline.Token));
        }
        await exited;
        await output;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"The accessibility probe failed with exit code {process.ExitCode}.");
        // The probe pressed Finish through the accessibility API before it exited.
        if (!finished && await surface.ExecuteJavaScriptAsync("return window.__raxRequest || '';") != "finish")
            throw new InvalidOperationException("The probe exited without pressing Finish through the accessibility API.");
        if (region && await surface.ExecuteJavaScriptAsync("return String(window.__regionPressed);") != "true")
            throw new InvalidOperationException("The probe's press of the guest's button in the region did not reach the guest's page.");
        if (sidePanel)
        {
            Console.WriteLine($"PASS {hostName} accessibility side panel: the probe read the panel beside the page through the platform accessibility API.");
            return 0;
        }
        if (region)
        {
            Console.WriteLine($"PASS {hostName} accessibility region: the probe found and pressed the guest's button inside the region through the platform accessibility API.");
            return 0;
        }
        Console.WriteLine($"PASS {hostName} accessibility fixture: the probe read and changed the page through the platform accessibility API.");
        return 0;
    }
}
