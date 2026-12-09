using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using RunicArtifex.Desktop;
using WebView2Host = RunicArtifex.Desktop.Internal.WindowsWebView2Host;

// sdk#1043 on the Windows runners: DesktopHostOptions.DevToolsExtensions and DesktopWindow.OpenDevToolsAsync. The smoke
// writes an unpacked extension whose content script marks the page. In Production the window has no Open DevTools item
// in its system menu, OpenDevToolsAsync returns false and the extension does not run. In Development the extension runs
// in the first page, the system menu has the item, its WM_SYSCOMMAND and OpenDevToolsAsync open the DevTools window,
// and no devtools-extension-failed diagnostic is reported; a second window of the same profile then opens too.
//
// Each phase runs in a process of its own (--devtools-phase), started with its DOTNET_ENVIRONMENT as an application is,
// and with a user data folder of its own. Every step has a deadline and logs its start and end, so a hang names its step.
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal static partial class DevToolsSmoke
{
    private const string Marker = "data-rax-devtools-smoke";
    private const uint WmSysCommand = 0x0112;
    private const uint MfByCommand = 0;
    private static readonly TimeSpan PhaseDeadline = TimeSpan.FromSeconds(75);
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private const string ExtraMarker = "data-rax-devtools-smoke-extra";
    private const string RootVariable = "RAX_DEVTOOLS_SMOKE_ROOT";
    // Development with the second extension no longer listed, in the same user data folder (D067.6).
    private const string Pruned = "Pruned";

    // The Runic DevTools extension (#1044) as the RunicArtifex.Tool tool ships it: its Release build output, with the stamped
    // manifest, which the native job builds on win-x64 before this step. Its fixed key gives it this id in WebView2 too.
    private const string RaxExtensionId = "cddbfcinbkaindmfgcfdgapddkjeadgh";

    private static string? FindRaxExtension()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var folder = Path.Combine(directory.FullName, "tools", "RunicArtifex.Tool", "bin", "Release", "net10.0", "devtools-extension");
            if (File.Exists(Path.Combine(folder, "manifest.json"))) return folder;
            if (File.Exists(Path.Combine(directory.FullName, "global.json"))) break;
        }
        // The native job builds the tool on win-x64 only.
        if (RuntimeInformation.OSArchitecture == Architecture.X64)
            throw new InvalidOperationException("DevTools smoke: the RunicArtifex.Tool tool's Release build has no devtools-extension folder.");
        return null;
    }

    // --devtools, and the end of --menus: the phases, each in a child process, sharing the extensions and, for the
    // Development phases, the user data folder in one temporary folder.
    internal static async Task RunAsync()
    {
        var root = Directory.CreateTempSubdirectory("rax-devtools-smoke-");
        try
        {
            WriteExtension(root.CreateSubdirectory("extension").FullName, Marker);
            WriteExtension(root.CreateSubdirectory("extra").FullName, ExtraMarker);
            foreach (var phase in (string[])["Production", "Development", Pruned])
            {
                // The child has its own deadline below the smoke's watchdog.
                SmokeSoak.Watchdog?.Change(TimeSpan.FromSeconds(180), Timeout.InfiniteTimeSpan);
                await RunChildAsync(phase, root.FullName);
            }
        }
        finally
        {
            // WebView2's processes may still hold the profile folders for a moment.
            try { root.Delete(recursive: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        Console.WriteLine("DevTools passed: in Production no extension runs and no DevTools window opens; in Development the " +
            "unpacked extensions run in the first page, a second window of the profile opens, and the system menu item and " +
            "OpenDevToolsAsync open the DevTools window; an extension no longer listed is removed from the profile.");
    }

    private static async Task RunChildAsync(string phase, string root)
    {
        var entry = Environment.GetCommandLineArgs()[0];
        var start = new ProcessStartInfo { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        if (entry.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            start.FileName = Environment.ProcessPath ?? "dotnet";
            start.ArgumentList.Add(entry);
        }
        else
        {
            start.FileName = Environment.ProcessPath ?? entry;
        }
        start.ArgumentList.Add("--devtools-phase");
        start.ArgumentList.Add(phase);
        start.Environment["DOTNET_ENVIRONMENT"] = phase == Pruned ? "Development" : phase;
        start.Environment[RootVariable] = root;
        start.Environment.Remove("ASPNETCORE_ENVIRONMENT");
        start.Environment.Remove(RunicArtifex.Desktop.Internal.DevToolsExtensionFolders.Variable);
        Log(phase, "starting its process");
        using var child = Process.Start(start) ?? throw new InvalidOperationException($"DevTools smoke: the {phase} process did not start.");
        child.OutputDataReceived += (_, line) => { if (line.Data is not null) Console.WriteLine("  " + line.Data); };
        child.ErrorDataReceived += (_, line) => { if (line.Data is not null) Console.Error.WriteLine("  " + line.Data); };
        child.BeginOutputReadLine();
        child.BeginErrorReadLine();
        using var deadline = new CancellationTokenSource(PhaseDeadline);
        try
        {
            await child.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            try { child.Kill(entireProcessTree: true); }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            throw new TimeoutException($"DevTools smoke: the {phase} process exceeded {PhaseDeadline.TotalSeconds:0} s; its last step is logged above.");
        }
        child.WaitForExit(); // The redirected output is complete.
        if (child.ExitCode != 0) throw new InvalidOperationException($"DevTools smoke: the {phase} process failed with exit code {child.ExitCode}.");
        Log(phase, "passed");
    }

    // --devtools-phase Production|Development|Pruned, in the process that RunAsync started.
    internal static async Task RunPhaseAsync(DesktopHostOptions options, string phase)
    {
        var development = phase != "Production";
        Check(development == string.Equals(Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT"), "Development", StringComparison.Ordinal),
            $"{phase}: DOTNET_ENVIRONMENT is {Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")}");
        var root = Environment.GetEnvironmentVariable(RootVariable) ?? throw new InvalidOperationException($"{RootVariable} is not set.");
        var extension = Path.Combine(root, "extension");
        var extra = Path.Combine(root, "extra");
        var profile = Path.Combine(root, development ? "development-profile" : "production-profile");
        var rax = phase == Pruned ? null : FindRaxExtension();
        if (phase == Pruned) await CheckPrunedAsync(options, extension, profile);
        else await CheckAsync(options, phase, rax is null ? [extension, extra] : [extension, extra, rax], profile, development, rax);
    }

    // The second extension, which Runic Artifex installed in the Development phase, is removed: its script no longer runs, and
    // the profile's record names the first extension only.
    private static async Task CheckPrunedAsync(DesktopHostOptions options, string extension, string profile)
    {
        var diagnostics = new ConcurrentQueue<DesktopDiagnostic>();
        var host = await StartHostAsync(options, Pruned, [extension], diagnostics);
        await using var hostScope = host;
        var surface = await StepAsync(Pruned, "create the surface", TimeSpan.FromSeconds(30), () => host.CreateSurfaceAsync(new DesktopSurfaceOptions
        {
            Content = new DesktopContent.Html(PageHtml),
        }).AsTask());
        await using var surfaceScope = surface;
        var window = await StepAsync(Pruned, "open the window", TimeSpan.FromSeconds(50), () => surface.OpenWindowAsync(Window(profile)).AsTask());
        var mark = await ReadMarkAsync(surface, Pruned, Marker, TimeSpan.FromSeconds(15));
        var extra = await ReadMarkAsync(surface, Pruned, ExtraMarker, TimeSpan.FromSeconds(2));
        Check(mark == "loaded" && extra == "none", $"{Pruned}: the listed extension left {mark}, the removed one {extra}");
        CheckNoFailures(diagnostics, Pruned);
        var record = RunicArtifex.Desktop.Internal.DevToolsExtensionRecord.Read(profile);
        Check(record.Count == 1 && record.Values.Single() == extension, $"{Pruned}: the record holds {string.Join(", ", record.Values)}");
        Log(Pruned, $"extension {mark}, removed extension {extra}, record {record.Count}");
        await StepAsync(Pruned, "close the window", TimeSpan.FromSeconds(20), () => window.CloseAsync().AsTask());
    }

    private const string PageHtml = "<!doctype html><html><head><meta charset=\"utf-8\"><script src=\"webui.js\"></script><title>DevTools smoke</title></head><body><p>DevTools</p></body></html>";

    private static Task<DesktopHost> StartHostAsync(DesktopHostOptions options, string phase, IReadOnlyList<string> extensions,
        ConcurrentQueue<DesktopDiagnostic> diagnostics) =>
        StepAsync(phase, "start the host", TimeSpan.FromSeconds(30), () => DesktopHost.StartAsync(options with
        {
            DevToolsExtensions = extensions,
            ConnectionTimeout = TimeSpan.FromSeconds(40),
            DiagnosticSink = diagnostic =>
            {
                diagnostics.Enqueue(diagnostic);
                options.DiagnosticSink?.Invoke(diagnostic);
            },
        }).AsTask());

    // The marker's value, waiting up to wait for "loaded".
    private static async Task<string> ReadMarkAsync(DesktopSurface surface, string phase, string marker, TimeSpan wait)
    {
        var deadline = Clock.Elapsed + wait;
        return await StepAsync(phase, $"read {marker}", wait + TimeSpan.FromSeconds(15), async () =>
        {
            string mark;
            do
            {
                mark = await surface.ExecuteJavaScriptAsync($"return document.documentElement.getAttribute('{marker}') ?? 'none';", TimeSpan.FromSeconds(10));
                if (mark == "loaded") break;
                await Task.Delay(250);
            }
            while (Clock.Elapsed < deadline);
            return mark;
        });
    }

    private static void CheckNoFailures(ConcurrentQueue<DesktopDiagnostic> diagnostics, string phase)
    {
        var failures = diagnostics.Where(static diagnostic => diagnostic.Code == WebView2Host.DevToolsExtensionFailedCode).ToArray();
        Check(failures.Length == 0, $"{phase}: {string.Join("; ", failures.Select(static failure => failure.Message))}");
    }

    private static async Task CheckAsync(DesktopHostOptions options, string phase, IReadOnlyList<string> extensions, string profile, bool development,
        string? rax)
    {
        var diagnostics = new ConcurrentQueue<DesktopDiagnostic>();
        var host = await StartHostAsync(options, phase, extensions, diagnostics);
        await using var hostScope = host;
        var surface = await StepAsync(phase, "create the surface", TimeSpan.FromSeconds(30), () => host.CreateSurfaceAsync(new DesktopSurfaceOptions
        {
            Content = new DesktopContent.Html(PageHtml),
        }).AsTask());
        await using var surfaceScope = surface;
        var window = await StepAsync(phase, "open the window", TimeSpan.FromSeconds(50), () => surface.OpenWindowAsync(Window(profile)).AsTask());

        var mark = await ReadMarkAsync(surface, phase, Marker, TimeSpan.FromSeconds(development ? 15 : 2));
        var extra = await ReadMarkAsync(surface, phase, ExtraMarker, TimeSpan.FromSeconds(development ? 5 : 1));
        var expected = development ? "loaded" : "none";
        Check(mark == expected && extra == expected, $"{phase}: the extensions' content scripts left {mark} and {extra}");
        CheckNoFailures(diagnostics, phase);
        if (development)
        {
            var record = RunicArtifex.Desktop.Internal.DevToolsExtensionRecord.Read(profile);
            Check(record.Count == extensions.Count, $"{phase}: the profile's record holds {record.Count} extensions");
            if (rax is not null)
            {
                // WebView2 installed the shipped extension under its fixed id (its manifest, key and pages parse).
                Check(record.TryGetValue(RaxExtensionId, out var installed) && installed == rax,
                    $"{phase}: the Runic DevTools extension is not recorded as {RaxExtensionId}: {string.Join(", ", record.Select(static entry => $"{entry.Key}={entry.Value}"))}");
                Log(phase, $"Runic DevTools extension installed as {RaxExtensionId} from {rax}");
            }
            else Log(phase, "Runic DevTools extension skipped: the tool is not built on this runner");
        }

        var hasItem = false;
        await StepAsync(phase, "read the system menu", TimeSpan.FromSeconds(10), () => window.InvokeNativeAsync(handle =>
        {
            var systemMenu = GetSystemMenu(handle, false);
            hasItem = systemMenu != 0 && GetMenuState(systemMenu, WebView2Host.OpenDevToolsSystemCommand, MfByCommand) != uint.MaxValue;
        }).AsTask());
        Check(hasItem == development, $"{phase}: the system menu {(hasItem ? "has" : "lacks")} Open DevTools");
        if (development)
        {
            // Posted, as when the user chooses the item; the window thread runs it.
            await StepAsync(phase, "choose Open DevTools in the system menu", TimeSpan.FromSeconds(10), () =>
                window.InvokeNativeAsync(handle => _ = PostMessage(handle, WmSysCommand, WebView2Host.OpenDevToolsSystemCommand, 0)).AsTask());
        }
        var opened = await StepAsync(phase, "OpenDevToolsAsync", TimeSpan.FromSeconds(15), () => window.OpenDevToolsAsync().AsTask());
        Check(opened == development, $"{phase}: OpenDevToolsAsync returned {opened}");
        var alive = await StepAsync(phase, "run a script after OpenDevToolsAsync", TimeSpan.FromSeconds(20),
            () => surface.ExecuteJavaScriptAsync("return 'alive';", TimeSpan.FromSeconds(15)));
        Check(alive == "alive", $"{phase}: the page did not answer after OpenDevToolsAsync: {alive}");

        if (development)
        {
            // A later window of the same user data folder: the environment's options match, and the extension, already
            // installed in this process, is not installed again.
            await using var second = await StepAsync(phase, "create a second surface", TimeSpan.FromSeconds(30), () => host.CreateSurfaceAsync(new DesktopSurfaceOptions
            {
                Content = new DesktopContent.Html("<!doctype html><html><head><meta charset=\"utf-8\"><script src=\"webui.js\"></script><title>DevTools smoke 2</title></head><body><p>Second</p></body></html>"),
            }).AsTask());
            var secondWindow = await StepAsync(phase, "open a second window of the profile", TimeSpan.FromSeconds(50),
                () => second.OpenWindowAsync(Window(profile)).AsTask());
            var secondMark = await StepAsync(phase, "read the second window's mark", TimeSpan.FromSeconds(20), () =>
                second.ExecuteJavaScriptAsync($"return document.documentElement.getAttribute('{Marker}') ?? 'none';", TimeSpan.FromSeconds(15)));
            Check(secondMark == "loaded", $"{phase}: the second window's page has {secondMark}");
            await StepAsync(phase, "close the second window", TimeSpan.FromSeconds(20), () => secondWindow.CloseAsync().AsTask());
        }
        Log(phase, $"extension {mark}, system menu item {hasItem}, OpenDevToolsAsync {opened}");
        await StepAsync(phase, "close the window", TimeSpan.FromSeconds(20), () => window.CloseAsync().AsTask());
    }

    private static DesktopWindowOptions Window(string profile) => new()
    {
        Browser = BrowserKind.Embedded,
        Width = 640,
        Height = 480,
        ProfilePath = profile,
    };

    private static async Task StepAsync(string phase, string step, TimeSpan deadline, Func<Task> run) =>
        await StepAsync(phase, step, deadline, async () => { await run(); return true; });

    private static async Task<T> StepAsync<T>(string phase, string step, TimeSpan deadline, Func<Task<T>> run)
    {
        var started = Clock.Elapsed;
        Log(phase, step + "…");
        try
        {
            var result = await run().WaitAsync(deadline);
            Log(phase, $"{step}: done in {(Clock.Elapsed - started).TotalMilliseconds:0} ms");
            return result;
        }
        catch (TimeoutException)
        {
            throw new TimeoutException($"DevTools smoke ({phase}): '{step}' did not finish within {deadline.TotalSeconds:0} s.");
        }
    }

    private static void Log(string phase, string message) =>
        Console.WriteLine($"DevTools ({phase}) [{Clock.Elapsed.TotalSeconds:0.0} s]: {message}");

    // A Manifest V3 extension whose content script marks every page at document start.
    private static string WriteExtension(string folder, string marker)
    {
        File.WriteAllText(Path.Combine(folder, "manifest.json"), """
            {
              "manifest_version": 3,
              "name": "Runic DevTools smoke",
              "version": "1.0",
              "content_scripts": [{ "matches": ["<all_urls>"], "js": ["content.js"], "run_at": "document_start" }]
            }
            """);
        File.WriteAllText(Path.Combine(folder, "content.js"), $"document.documentElement.setAttribute('{marker}', 'loaded');\n");
        return folder;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("DevTools smoke: " + message);
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetSystemMenu(nint window, [MarshalAs(UnmanagedType.Bool)] bool revert);

    [LibraryImport("user32.dll")]
    private static partial uint GetMenuState(nint menu, uint item, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(nint window, uint message, nuint wParam, nint lParam);
}
