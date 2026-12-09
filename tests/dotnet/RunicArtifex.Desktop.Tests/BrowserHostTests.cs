using TUnit.Core;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using RunicArtifex.Desktop;
using RunicArtifex.Desktop.Internal;

namespace RunicArtifex.Desktop.Tests;

public sealed class BrowserHostTests
{
    private readonly TestOutput output = new();

    [Test]
    public void DiscoversBrowsersFromTheConfiguredFolder()
    {
        var folder = Directory.CreateTempSubdirectory("rax-desktop-browser-");
        try
        {
            var executable = Path.Combine(folder.FullName, ChromeExecutableName());
            Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
            File.WriteAllText(executable, string.Empty);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            var installation = WebUiBrowserDiscovery.Find(WebUiBrowser.Chrome, folder.FullName);
            Assert.NotNull(installation);
            Assert.Equal(WebUiBrowser.Chrome, installation.Browser);
            Assert.Equal(Path.GetFullPath(executable), installation.ExecutablePath);
            Assert.True(installation.IsChromiumBased);

            WebUiApplication.SetBrowserFolder(folder.FullName);
            Assert.True(WebUiApplication.BrowserExists(WebUiBrowser.Chrome));
            Assert.True(WebUiApplication.BrowserExists(WebUiBrowser.AnyBrowser));
            using var window = new WebUiWindow();
            Assert.Equal(WebUiBrowser.Chrome, window.BestBrowser);
        }
        finally
        {
            WebUiApplication.SetBrowserFolder(string.Empty);
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public void BuildsWebUiCompatibleChromiumAndFirefoxArguments()
    {
        var url = new Uri("http://127.0.0.1:12345/index.html");
        var chromium = new WebUiBrowserInstallation(WebUiBrowser.Chrome, "/browser", IsChromiumBased: true);
        var chromiumArguments = WebUiBrowserHost.BuildArguments(
            chromium,
            url,
            new WebUiBrowserLaunchOptions(
                null,
                "/profile with spaces",
                "http://proxy.test:8080",
                [],
                Kiosk: true,
                Hidden: true,
                Width: 800,
                Height: 600,
                X: 12,
                Y: 34));

        Assert.Contains("--user-data-dir=/profile with spaces", chromiumArguments);
        Assert.Contains("--no-first-run", chromiumArguments);
        Assert.Contains("--kiosk", chromiumArguments);
        Assert.Contains("--headless=new", chromiumArguments);
        Assert.Contains("--window-size=800,600", chromiumArguments);
        Assert.Contains("--window-position=12,34", chromiumArguments);
        Assert.Contains("--proxy-server=http://proxy.test:8080", chromiumArguments);
        Assert.DoesNotContain("--no-proxy-server", chromiumArguments);
        Assert.Contains("--deny-permission-prompts", chromiumArguments);
        Assert.DoesNotContain("--auto-accept-camera-and-microphone-capture", chromiumArguments);
        Assert.Equal($"--app={url.AbsoluteUri}", chromiumArguments[^1]);

        var mediaArguments = WebUiBrowserHost.BuildArguments(
            chromium,
            url,
            new WebUiBrowserLaunchOptions(
                null, null, null, [], false, false, null, null, null, null,
                DesktopPermissionGrant.MediaCapture));
        // SEC-11: Chromium asks the user, naming the requesting origin, instead of accepting capture for every origin.
        Assert.DoesNotContain("--auto-accept-camera-and-microphone-capture", mediaArguments);
        Assert.DoesNotContain("--deny-permission-prompts", mediaArguments);

        var customArguments = WebUiBrowserHost.BuildArguments(
            chromium,
            url,
            new WebUiBrowserLaunchOptions(null, "/profile", null, ["--custom=value"], false, false, null, null, null, null));
        Assert.Contains("--custom=value", customArguments);
        Assert.Contains("--deny-permission-prompts", customArguments);
        Assert.DoesNotContain("--no-first-run", customArguments);
        Assert.DoesNotContain("--no-proxy-server", customArguments);

        var firefox = new WebUiBrowserInstallation(WebUiBrowser.Firefox, "/firefox", IsChromiumBased: false);
        var firefoxArguments = WebUiBrowserHost.BuildArguments(
            firefox,
            url,
            new WebUiBrowserLaunchOptions("WebUI", "/firefox profile", null, [], false, true, 640, 480, null, null));
        Assert.Equal("--profile", firefoxArguments[0]);
        Assert.Equal("/firefox profile", firefoxArguments[1]);
        Assert.Contains("--new-instance", firefoxArguments);
        Assert.Contains("--headless", firefoxArguments);
        Assert.Equal(url.AbsoluteUri, firefoxArguments[^1]);
    }

    [Test]
    public void ParsesQuotedCustomParametersWithoutUsingAShell()
    {
        Assert.Equal(
            ["--flag", "value with spaces", @"C:\browser\profile", string.Empty, "quoted\"value"],
            WebUiCommandLine.Split("--flag 'value with spaces' C:\\browser\\profile \"\" \"quoted\\\"value\""));
        Assert.Throws<ArgumentException>(() => WebUiCommandLine.Split("--flag \"unterminated"));
    }

    [Test]
    public void CreatesButDoesNotOwnAnExplicitProfileFolder()
    {
        var parent = Directory.CreateTempSubdirectory("rax-desktop-profile-");
        try
        {
            var profile = Path.Combine(parent.FullName, "custom");
            using (var window = new WebUiWindow())
            {
                window.SetProfile("Custom", profile);
                Assert.True(Directory.Exists(profile));
            }

            Assert.True(Directory.Exists(profile));
        }
        finally
        {
            parent.Delete(recursive: true);
        }
    }

    [Test, RecordedRetry(RetryReason.BrowserConnect)]
    public async Task OwnsChromiumProcessProfileRestartAndNaturalExit()
    {
        var browser = FindChromiumBrowser();
        if (browser is null)
        {
            return;
        }

        // Each launch starts Chromium with a fresh profile. On Windows runners a
        // fresh Chromium occasionally keeps running without requesting anything
        // (#35); a 45-second wait did not help. Such a launch is relaunched once
        // with a fresh profile after 30 seconds (the default two attempts). The
        // whole test stays inside CI's two-minute hang timeout, so a timeout
        // still reports its stage and attempt. Relaunches are written to the
        // test output. Only a launch that requested nothing is relaunched. A launch
        // whose page was requested gets 30 seconds from that first request, so a
        // Chromium that starts slowly and reaches the server late (27 s into the 30,
        // I-180) can still finish the handshake. Within them, a Bridge
        // WebSocket that sends no token check is closed after 10 seconds and the page
        // reconnects; that is written to the test output too.
        //
        // Neither limit is scaled by RAX_TEST_TIMEOUT_SCALE (#1347). The connection
        // timeout is product timing: it is when a stalled launch is relaunched, and
        // scaled to 150 s (win-x64) or 180 s (win-arm64) the relaunch came after the
        // case's unscaled two-minute limit. The 110 seconds are the case's own budget
        // inside that limit, so that its cancellation, not the limit, ends a stalled
        // run and names the phase. The phases are logged as they happen.
        using var phases = new PhaseLog(output, "Chromium ownership");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(110));
        WebUiApplication.SetConnectionTimeout(30);
        WebUiApplication.SetBrowserLaunchAttempts(2);
        using var relaunches = new StalledLaunchListener(phases.Note);
        Trace.Listeners.Add(relaunches);
        await using var window = new WebUiWindow();
        phases.Describe(() => $"browser process {ProcessIdOf(window)}");
        window.SetHidden(true);
        window.SetBrowserArguments("--no-first-run --no-sandbox --disable-gpu --disable-dev-shm-usage");
        try
        {
            phases.Enter($"starting the server; {browser.Value} is {WebUiBrowserDiscovery.Find(browser.Value, customFolder: null)?.ExecutablePath}");
            var serverOnlyUrl = await window.StartServerAsync(Page("server-only"), timeout.Token);
            phases.Enter("showing the first page: launching the browser and waiting for its connection");
            var shownUrl = await window.ShowInBrowserAsync(Page("first"), browser.Value, timeout.Token);
            Assert.Equal(serverOnlyUrl, shownUrl);
            var firstProcessId = checked((int)window.BrowserProcessId);
            var firstProfile = window.GeneratedProfilePath;
            Assert.True(firstProcessId > 0);
            Assert.NotNull(firstProfile);
            Assert.True(Directory.Exists(firstProfile));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(firstProfile));
            }
            Assert.True(window.IsShown);
            phases.Enter($"connected to browser process {firstProcessId} with profile {firstProfile}; navigating to the updated page");

            await window.ShowInBrowserAsync(Page("updated"), browser.Value, timeout.Token);
            phases.Enter("waiting for the updated page's title");
            string? title = null;
            // A navigation tears down the authenticated session before Chromium
            // reconnects. Bound readiness by time, not 100 fast disconnected polls
            // (only 2.5 seconds on a busy Windows runner).
            var navigationDeadline = DateTime.UtcNow.AddSeconds(20);
            while (title != "updated" && DateTime.UtcNow < navigationDeadline)
            {
                try
                {
                    title = await window.ExecuteJavaScriptAsync(
                        "return document.title;",
                        TimeSpan.FromSeconds(2),
                        cancellationToken: timeout.Token);
                }
                catch (Exception exception) when (exception is IOException or InvalidOperationException)
                {
                }
                if (title != "updated")
                {
                    await Task.Delay(25, timeout.Token);
                }
            }
            Assert.Equal("updated", title);

            phases.Enter("closing the window");
            await window.CloseAsync(timeout.Token);
            phases.Enter($"waiting for browser process {firstProcessId} to exit");
            await WaitForProcessExitAsync(firstProcessId, timeout.Token);
            AssertProfileDeleted(window, firstProfile);
            Assert.Equal((nuint)0, window.BrowserProcessId);

            phases.Enter("showing the second page: launching the browser again and waiting for its connection");
            await window.ShowInBrowserAsync(Page("second"), browser.Value, timeout.Token);
            var secondProcessId = checked((int)window.BrowserProcessId);
            var secondProfile = window.GeneratedProfilePath;
            Assert.NotEqual(firstProfile, secondProfile);
            phases.Enter($"connected to browser process {secondProcessId} with profile {secondProfile}; killing it");
            using (var secondProcess = Process.GetProcessById(secondProcessId))
            {
                // Exercise parent exit without macOS's unsafe recursive kill path.
                secondProcess.Kill(entireProcessTree: !OperatingSystem.IsMacOS());
            }

            phases.Enter("waiting for the application to end after the browser's exit");
            await WebUiApplication.WaitAsync(timeout.Token);
            Assert.Null(window.Url);
            AssertProfileDeleted(window, secondProfile);
            phases.Enter("done");
        }
        catch (Exception exception)
        {
            phases.Note($"failed: {exception.GetType().Name}: {exception.Message.Split('\n', 2)[0]}");
            throw;
        }
        finally
        {
            Trace.Listeners.Remove(relaunches);
            WebUiApplication.SetConnectionTimeout(15);
        }
    }

    // Records each browser-launch-stalled and bridge-handshake-expired warning and
    // writes it to the test output.
    private sealed class StalledLaunchListener(Action<string> output) : TraceListener
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public override void Write(string? message) { }

        public override void WriteLine(string? message)
        {
            if (message?.StartsWith(WebUiWindow.BrowserLaunchStalledCode, StringComparison.Ordinal) == true
                || message?.StartsWith(WebUiWindow.BridgeHandshakeExpiredCode, StringComparison.Ordinal) == true)
            {
                Messages.Enqueue(message);
                output(message);
            }
        }
    }

    // #1347: a case's phases, with the time since it started, in its output and at once in the job's log, as the
    // default-browser smoke logs its phases (#1301). A case that reaches the two-minute limit, or a session that is
    // cancelled, does not print its output, so the job's log shows what it was waiting for. Every 20 seconds of one
    // phase, a heartbeat logs it again with the window's state.
    private sealed class PhaseLog : IDisposable
    {
        private static readonly Lock StandardOutput = new();
        private static readonly TimeSpan HeartbeatPeriod = TimeSpan.FromSeconds(20);
        private readonly TestOutput _output;
        private readonly string _name;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Timer _heartbeat;
        private string _phase = "starting";
        private TimeSpan _entered;
        private Func<string>? _state;

        public PhaseLog(TestOutput output, string name)
        {
            _output = output;
            _name = name;
            _heartbeat = new Timer(_ => Heartbeat(), null, HeartbeatPeriod, HeartbeatPeriod);
        }

        // What the heartbeat reports besides the phase.
        public void Describe(Func<string> state) => Volatile.Write(ref _state, state);

        public void Enter(string phase)
        {
            Volatile.Write(ref _phase, phase);
            _entered = _clock.Elapsed;
            Write(phase + ".");
        }

        public void Note(string message) => Write(message);

        public void Dispose() => _heartbeat.Dispose();

        private void Heartbeat()
        {
            string state;
            try
            {
                state = Volatile.Read(ref _state)?.Invoke() ?? "";
            }
            catch (Exception exception)
            {
                state = $"state unavailable ({exception.GetType().Name})";
            }
            Write($"still {Volatile.Read(ref _phase)} after {(_clock.Elapsed - _entered).TotalSeconds:0} s{(state.Length == 0 ? "" : "; " + state)}.");
        }

        private void Write(string message)
        {
            var line = $"[{_clock.Elapsed.TotalSeconds:0.0} s] {_name}: {message}";
            _output.WriteLine(line);
            // Test frameworks capture Console per case; the process's own output reaches the log as it is written.
            var bytes = System.Text.Encoding.UTF8.GetBytes($"{Environment.NewLine}{line}{Environment.NewLine}");
            lock (StandardOutput)
            {
                try
                {
                    using var standardOutput = Console.OpenStandardOutput();
                    standardOutput.Write(bytes);
                    standardOutput.Flush();
                }
                catch (IOException)
                {
                }
            }
        }
    }

    // The owned browser's process, or why there is none, for the heartbeat; read from a timer thread.
    private static string ProcessIdOf(WebUiWindow window)
    {
        try
        {
            return window.BrowserProcessId is var id and not 0 ? id.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none running";
        }
        catch (InvalidOperationException)
        {
            return "being replaced";
        }
    }

    [Test]
    public async Task RelaunchesABrowserThatStallsBeforeItsFirstRequestWithAFreshProfile()
    {
        if (OperatingSystem.IsWindows()) return;

        using var isolation = TestClients.Isolate();
        var folder = Directory.CreateTempSubdirectory("rax-desktop-stall-");
        var launches = Path.Combine(folder.FullName, "launches");
        var time = new ManualTime();
        var window = StallWindow(folder.FullName, TimeSpan.FromSeconds(1), attempts: 3, time);
        using var relaunches = new StalledLaunchListener(output.WriteLine);
        Trace.Listeners.Add(relaunches);
        try
        {
            await WriteStallingBrowserAsync(folder.FullName, launches);
            using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(30));

            var show = window.ShowInBrowserAsync(Page("stalled"), WebUiBrowser.Chrome, timeout.Token);
            await RunOutAttemptsAsync(time, TimeSpan.FromSeconds(1), attempts: 3, show, timeout.Token);
            var exception = await Assert.ThrowsAsync<TimeoutException>(() => show.WaitAsync(timeout.Token));

            Assert.Contains(
                "within 1 seconds on launch attempt 3 of 3: no request reached the server; the browser process is still running",
                exception.Message);
            var profiles = await File.ReadAllLinesAsync(launches, timeout.Token);
            Assert.Equal(3, profiles.Length);
            Assert.Equal(3, profiles.Distinct(StringComparer.Ordinal).Count());
            Assert.All(profiles, profile => Assert.False(Directory.Exists(profile), profile));
            Assert.Equal((nuint)0, window.BrowserProcessId);
            // Without a Desktop logger, each relaunch is traced with the attempt that stalled.
            Assert.Collection(relaunches.Messages,
                message => Assert.Contains("on launch attempt 1 of 3: no request reached the server", message),
                message => Assert.Contains("on launch attempt 2 of 3: no request reached the server", message));
        }
        finally
        {
            Trace.Listeners.Remove(relaunches);
            await window.DisposeAsync();
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public async Task DoesNotRelaunchABrowserWhosePageWasRequested()
    {
        if (OperatingSystem.IsWindows()) return;

        using var isolation = TestClients.Isolate();
        var folder = Directory.CreateTempSubdirectory("rax-desktop-stall-");
        var launches = Path.Combine(folder.FullName, "launches");
        var time = new ManualTime();
        var window = StallWindow(folder.FullName, TimeSpan.FromSeconds(2), attempts: 2, time);
        try
        {
            await WriteStallingBrowserAsync(folder.FullName, launches);
            using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(30));

            var show = window.ShowInBrowserAsync(Page("requested"), WebUiBrowser.Chrome, timeout.Token);
            while (!File.Exists(launches)) await Task.Delay(10, timeout.Token);
            // The page's requests stand in for a browser that started, then stalled later.
            await RequestPageAsync(window.Url!, timeout.Token);
            await RunOutAttemptsAsync(time, TimeSpan.FromSeconds(2), attempts: 1, show, timeout.Token);
            var exception = await Assert.ThrowsAsync<TimeoutException>(() => show.WaitAsync(timeout.Token));

            Assert.Contains("on launch attempt 1 of 2: the page was requested", exception.Message);
            Assert.Single(await File.ReadAllLinesAsync(launches, timeout.Token));
        }
        finally
        {
            await window.DisposeAsync();
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public async Task RelaunchesABrowserThatOnlyAProbeOfTheListenerReached()
    {
        if (OperatingSystem.IsWindows()) return;

        using var isolation = TestClients.Isolate();
        var folder = Directory.CreateTempSubdirectory("rax-desktop-stall-");
        var launches = Path.Combine(folder.FullName, "launches");
        var time = new ManualTime();
        var window = StallWindow(folder.FullName, TimeSpan.FromSeconds(1), attempts: 2, time);
        try
        {
            await WriteStallingBrowserAsync(folder.FullName, launches);
            using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(30));

            var show = window.ShowInBrowserAsync(Page("probed"), WebUiBrowser.Chrome, timeout.Token);
            while (!File.Exists(launches)) await Task.Delay(10, timeout.Token);
            // A development tool probes the new listener, as t3code's preview discovery does: it is not the page, so
            // the stalled browser is still relaunched.
            await TestClients.ProbeAsync(window.Url!, timeout.Token);
            await RunOutAttemptsAsync(time, TimeSpan.FromSeconds(1), attempts: 2, show, timeout.Token);
            var exception = await Assert.ThrowsAsync<TimeoutException>(() => show.WaitAsync(timeout.Token));

            Assert.Contains("on launch attempt 2 of 2: no request reached the server", exception.Message);
            Assert.Equal(2, (await File.ReadAllLinesAsync(launches, timeout.Token)).Length);
        }
        finally
        {
            await window.DisposeAsync();
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public async Task KeepsWaitingWhenThePageIsRequestedWhileTheRelaunchWaitsForTheGate()
    {
        if (OperatingSystem.IsWindows()) return;

        using var isolation = TestClients.Isolate();
        var folder = Directory.CreateTempSubdirectory("rax-desktop-stall-");
        var launches = Path.Combine(folder.FullName, "launches");
        var time = new ManualTime();
        var window = StallWindow(folder.FullName, TimeSpan.FromSeconds(1), attempts: 2, time);
        var gate = (SemaphoreSlim)typeof(WebUiWindow)
            .GetField("_lifecycleGate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(window)!;
        var held = false;
        try
        {
            await WriteStallingBrowserAsync(folder.FullName, launches);
            using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(30));

            var show = window.ShowInBrowserAsync(Page("late"), WebUiBrowser.Chrome, timeout.Token);
            while (!File.Exists(launches)) await Task.Delay(10, timeout.Token);
            // Hold the gate across the timeout, so the stall is detected but the
            // relaunch has to wait; the page request then arrives first.
            await gate.WaitAsync(timeout.Token);
            held = true;
            await RunOutAttemptsAsync(time, TimeSpan.FromSeconds(1), attempts: 1, show, timeout.Token);
            Assert.True(await TestTimeouts.UntilAsync(() => HasAsyncWaiter(gate), TimeSpan.FromSeconds(10), cancellationToken: timeout.Token),
                "The stalled launch did not wait for the gate to relaunch.");
            await RequestPageAsync(window.Url!, timeout.Token);
            gate.Release();
            held = false;

            // The relaunch saw the request and kept waiting, a whole timeout from the request.
            await RunOutAttemptsAsync(time, TimeSpan.FromSeconds(1), attempts: 1, show, timeout.Token);
            var exception = await Assert.ThrowsAsync<TimeoutException>(() => show.WaitAsync(timeout.Token));
            Assert.Contains("on launch attempt 1 of 2: the page was requested", exception.Message);
            Assert.Single(await File.ReadAllLinesAsync(launches, timeout.Token));
        }
        finally
        {
            if (held) gate.Release();
            await window.DisposeAsync();
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public async Task AFailingDiagnosticSinkDoesNotStopTheRelaunch()
    {
        if (OperatingSystem.IsWindows()) return;

        using var isolation = TestClients.Isolate();
        var folder = Directory.CreateTempSubdirectory("rax-desktop-stall-");
        var launches = Path.Combine(folder.FullName, "launches");
        try
        {
            await WriteStallingBrowserAsync(folder.FullName, launches);
            var time = new ManualTime();
            await using var host = await DesktopHost.StartAsync(new DesktopHostOptions
            {
                BrowserFolder = folder.FullName,
                ConnectionTimeout = TimeSpan.FromMilliseconds(500),
                BrowserLaunchAttempts = 2,
                DiagnosticSink = static diagnostic =>
                {
                    if (diagnostic.Code == "browser-launch-stalled") throw new InvalidOperationException("sink failed");
                },
                TimeProvider = time,
            });
            await using var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions
            {
                Content = new DesktopContent.Html("never requested"),
            });

            using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(30));
            var opening = surface.OpenWindowAsync(new DesktopWindowOptions { Browser = BrowserKind.Chrome }).AsTask();
            await RunOutAttemptsAsync(time, TimeSpan.FromMilliseconds(500), attempts: 2, opening, timeout.Token);
            var exception = await Assert.ThrowsAsync<DesktopException>(() => opening.WaitAsync(timeout.Token));

            Assert.Contains("on launch attempt 2 of 2: no request reached the server",
                Assert.IsType<TimeoutException>(exception.InnerException).Message);
            var profiles = await File.ReadAllLinesAsync(launches);
            Assert.Equal(2, profiles.Distinct(StringComparer.Ordinal).Count());
            Assert.All(profiles, profile => Assert.False(Directory.Exists(profile), profile));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public async Task DesktopHostReportsAndLogsEachStalledLaunch()
    {
        if (OperatingSystem.IsWindows()) return;

        using var isolation = TestClients.Isolate();
        var folder = Directory.CreateTempSubdirectory("rax-desktop-stall-");
        var launches = Path.Combine(folder.FullName, "launches");
        try
        {
            await WriteStallingBrowserAsync(folder.FullName, launches);
            var diagnostics = new ConcurrentQueue<DesktopDiagnostic>();
            var loggers = new ConfigurationValidationTests.RecordingLoggerFactory();
            var time = new ManualTime();
            await using var host = await DesktopHost.StartAsync(new DesktopHostOptions
            {
                BrowserFolder = folder.FullName,
                ConnectionTimeout = TimeSpan.FromMilliseconds(500),
                BrowserLaunchAttempts = 2,
                DiagnosticSink = diagnostics.Enqueue,
                LoggerFactory = loggers,
                TimeProvider = time,
            });
            await using var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions
            {
                Content = new DesktopContent.Html("never requested"),
            });

            using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(30));
            var opening = surface.OpenWindowAsync(new DesktopWindowOptions { Browser = BrowserKind.Chrome }).AsTask();
            await RunOutAttemptsAsync(time, TimeSpan.FromMilliseconds(500), attempts: 2, opening, timeout.Token);
            var exception = await Assert.ThrowsAsync<DesktopException>(() => opening.WaitAsync(timeout.Token));

            Assert.Equal("presentation-connection-timeout", exception.Code);
            Assert.Contains("on launch attempt 2 of 2: no request reached the server",
                Assert.IsType<TimeoutException>(exception.InnerException).Message);
            var stalled = Assert.Single(diagnostics, static item => item.Code == "browser-launch-stalled");
            Assert.Equal(DesktopDiagnosticSeverity.Warning, stalled.Severity);
            Assert.Contains("on launch attempt 1 of 2", stalled.Message);
            Assert.Contains("Relaunched it with a fresh profile (attempt 2 of 2)", stalled.Message);
            Assert.Contains(loggers.Entries, static entry =>
                entry.Category == "RunicArtifex.Desktop" && entry.Level == LogLevel.Warning && entry.EventId.Id == 3004
                && entry.Message.Contains("attempt 1 of 2", StringComparison.Ordinal));
            var profiles = await File.ReadAllLinesAsync(launches);
            Assert.Equal(2, profiles.Distinct(StringComparer.Ordinal).Count());
            Assert.All(profiles, profile => Assert.False(Directory.Exists(profile), profile));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public async Task DesktopHostLaunchesAStalledBrowserOnceWhenRelaunchingIsDisabled()
    {
        if (OperatingSystem.IsWindows()) return;

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await DesktopHost.StartAsync(new DesktopHostOptions { BrowserLaunchAttempts = 0 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () =>
            await DesktopHost.StartAsync(new DesktopHostOptions { BrowserLaunchAttempts = 6 }));

        using var isolation = TestClients.Isolate();
        var folder = Directory.CreateTempSubdirectory("rax-desktop-stall-");
        var launches = Path.Combine(folder.FullName, "launches");
        try
        {
            await WriteStallingBrowserAsync(folder.FullName, launches);
            var diagnostics = new ConcurrentQueue<DesktopDiagnostic>();
            var time = new ManualTime();
            await using var host = await DesktopHost.StartAsync(new DesktopHostOptions
            {
                BrowserFolder = folder.FullName,
                ConnectionTimeout = TimeSpan.FromMilliseconds(500),
                BrowserLaunchAttempts = 1,
                DiagnosticSink = diagnostics.Enqueue,
                TimeProvider = time,
            });
            await using var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions
            {
                Content = new DesktopContent.Html("never requested"),
            });

            using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(30));
            var opening = surface.OpenWindowAsync(new DesktopWindowOptions { Browser = BrowserKind.Chrome }).AsTask();
            await RunOutAttemptsAsync(time, TimeSpan.FromMilliseconds(500), attempts: 1, opening, timeout.Token);
            var exception = await Assert.ThrowsAsync<DesktopException>(() => opening.WaitAsync(timeout.Token));

            var timedOut = Assert.IsType<TimeoutException>(exception.InnerException);
            Assert.Contains("no request reached the server", timedOut.Message);
            Assert.DoesNotContain("attempt", timedOut.Message);
            Assert.DoesNotContain(diagnostics, static item => item.Code == "browser-launch-stalled");
            Assert.Single(await File.ReadAllLinesAsync(launches));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // A browser's page: its first request gets the window's client cookie, which the next one carries, so that one counts
    // as the page's (a launched browser's first request would carry its launch code instead, with a security policy).
    private static async Task RequestPageAsync(Uri url, CancellationToken cancellationToken)
    {
        using var page = TestClients.Http(cookies: new System.Net.CookieContainer());
        await page.GetStringAsync(url, cancellationToken);
        using var icon = await page.GetAsync(new Uri(url, "favicon.ico"), cancellationToken);
    }

    // A Chrome stand-in that records its profile, then runs without requesting anything.
    [UnsupportedOSPlatform("windows")]
    private static async Task WriteStallingBrowserAsync(string folder, string launches)
    {
        var executable = Path.Combine(folder, ChromeExecutableName());
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        await File.WriteAllTextAsync(executable, $$"""
            #!/bin/sh
            for arg do
              case "$arg" in
                --user-data-dir=*) profile=${arg#*=} ;;
              esac
            done
            printf '%s\n' "$profile" >> '{{launches}}'
            exec sleep 60
            """);
        File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    // A window that launches the browser from folder, on the test's clock, as a DesktopHost surface's does.
    private static WebUiWindow StallWindow(string folder, TimeSpan connectionTimeout, int attempts, ManualTime time) =>
        new(host: null, pathBase: string.Empty, runtimeOptions: new PresentationSurfaceRuntimeOptions(
            null, folder, new EmbeddedHostTests.RecordingHostFactory(), WaitForConnection: true, connectionTimeout,
            DiagnosticSink: null, Logger: null, attempts) { TimeProvider = time });

    // Runs out the connection deadline of each launch attempt on the test's clock: once the wait sleeps for the whole
    // timeout, moves the clock past it. Stops early when the presentation ends.
    private static async Task RunOutAttemptsAsync(ManualTime time, TimeSpan timeout, int attempts, Task presentation,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            await Task.WhenAny(time.WaitForTimerAsync(timeout, cancellationToken), presentation).WaitAsync(cancellationToken);
            if (presentation.IsCompleted) return;
            time.Advance(timeout);
        }
    }

    // Whether an asynchronous WaitAsync is queued on the semaphore (SemaphoreSlim keeps them from m_asyncHead).
    private static bool HasAsyncWaiter(SemaphoreSlim semaphore) =>
        (typeof(SemaphoreSlim).GetField("m_asyncHead", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new MissingFieldException(nameof(SemaphoreSlim), "m_asyncHead")).GetValue(semaphore) is not null;

    [Test]
    public async Task ClosingBrowserWaitsForInheritedPipesBeforeDeletingProfile()
    {
        if (OperatingSystem.IsWindows()) return;

        var folder = Directory.CreateTempSubdirectory("rax-desktop-helper-");
        var releaseHelper = Path.Combine(folder.FullName, "release-helper");
        var exitParent = Path.Combine(folder.FullName, "exit-parent");
        var window = new WebUiWindow();
        try
        {
            var executable = Path.Combine(folder.FullName, ChromeExecutableName());
            Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
            await File.WriteAllTextAsync(executable, """
                #!/bin/sh
                for arg do
                  case "$arg" in
                    --user-data-dir=*) profile=${arg#*=} ;;
                    --gate=*) gate=${arg#*=} ;;
                  esac
                done
                (
                  while [ ! -f "$gate/release-helper" ]; do sleep 0.02; done
                  mkdir -p "$profile/Default"
                  printf late > "$profile/Default/helper-write"
                  touch "$gate/helper-finished"
                ) &
                touch "$gate/ready"
                while [ ! -f "$gate/exit-parent" ]; do sleep 0.02; done
                exit 0
                """);
            File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            WebUiApplication.SetBrowserFolder(folder.FullName);
            WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, false);
            window.SetBrowserArguments($"--gate=\"{folder.FullName}\"");
            using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(10));
            await window.ShowInBrowserAsync(Page("helper"), WebUiBrowser.Chrome, timeout.Token);
            var profile = window.GeneratedProfilePath;
            var processId = checked((int)window.BrowserProcessId);
            while (!File.Exists(Path.Combine(folder.FullName, "ready")))
                await Task.Delay(10, timeout.Token);

            await File.WriteAllTextAsync(exitParent, string.Empty, timeout.Token);
            await WaitForProcessExitAsync(processId, timeout.Token);
            var close = window.CloseAsync(timeout.Token);
            // The parent has exited, but its helper still owns the output pipes
            // and can write to the profile. Closing must join that helper first.
            await Assert.ThrowsAsync<TimeoutException>(() => close.WaitAsync(TimeSpan.FromMilliseconds(100)));
            Assert.True(Directory.Exists(profile));
            await File.WriteAllTextAsync(releaseHelper, string.Empty, timeout.Token);
            await close;
            AssertProfileDeleted(window, profile);
        }
        finally
        {
            await File.WriteAllTextAsync(exitParent, string.Empty);
            await File.WriteAllTextAsync(releaseHelper, string.Empty);
            try
            {
                if (File.Exists(Path.Combine(folder.FullName, "ready")))
                {
                    using var cleanupTimeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(5));
                    while (!File.Exists(Path.Combine(folder.FullName, "helper-finished")))
                        await Task.Delay(10, cleanupTimeout.Token);
                }
            }
            finally
            {
                await window.DisposeAsync();
                WebUiApplication.SetBrowserFolder(string.Empty);
                WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, true);
                folder.Delete(recursive: true);
            }
        }
    }

    // sdk#1480: on Windows, killing the browser's process tree can throw AggregateException (Access is denied).
    [Test]
    public async Task ClosingBrowserWhoseTreeKillFailsKillsTheRootAndDeletesTheProfile()
    {
        // The tree is killed on Windows and Linux; this shell browser runs on Linux.
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) return;

        var folder = Directory.CreateTempSubdirectory("rax-desktop-kill-");
        var window = new WebUiWindow();
        var kills = new List<bool>();
        window.BrowserProcessKill = (process, entireProcessTree) =>
        {
            lock (kills) kills.Add(entireProcessTree);
            if (entireProcessTree)
            {
                throw new AggregateException("Not all processes in process tree could be terminated.",
                    new System.ComponentModel.Win32Exception(5, "Access is denied."));
            }
            process.Kill();
        };
        try
        {
            var executable = Path.Combine(folder.FullName, ChromeExecutableName());
            Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
            await File.WriteAllTextAsync(executable, """
                #!/bin/sh
                for arg do
                  case "$arg" in
                    --gate=*) gate=${arg#*=} ;;
                  esac
                done
                touch "$gate/ready"
                while :; do sleep 0.02; done
                """);
            File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            WebUiApplication.SetBrowserFolder(folder.FullName);
            WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, false);
            window.SetBrowserArguments($"--gate=\"{folder.FullName}\"");
            using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(15));
            await window.ShowInBrowserAsync(Page("kill"), WebUiBrowser.Chrome, timeout.Token);
            var profile = window.GeneratedProfilePath;
            Assert.NotNull(profile);
            var processId = checked((int)window.BrowserProcessId);
            while (!File.Exists(Path.Combine(folder.FullName, "ready")))
                await Task.Delay(10, timeout.Token);

            await window.CloseAsync(timeout.Token);

            lock (kills) Assert.Equal("tree, root", string.Join(", ", kills.Select(tree => tree ? "tree" : "root")));
            await WaitForProcessExitAsync(processId, timeout.Token);
            AssertProfileDeleted(window, profile);
        }
        finally
        {
            await window.DisposeAsync();
            WebUiApplication.SetBrowserFolder(string.Empty);
            WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, true);
            folder.Delete(recursive: true);
        }
    }

    [Test, RecordedRetry(RetryReason.BrowserConnect)]
    public async Task CanDisposeOwnedBrowserFromItsBindingCallback()
    {
        var browser = FindChromiumBrowser();
        if (browser is null)
        {
            return;
        }

        using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(45));
        WebUiApplication.SetConnectionTimeout((nuint)TestTimeouts.Scale(TimeSpan.FromSeconds(30)).TotalSeconds);
        var destroyed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = new WebUiWindow();
        window.SetHidden(true);
        window.SetBrowserArguments("--no-first-run --no-sandbox --disable-gpu --disable-dev-shm-usage");
        window.Bind("destroy", e =>
        {
            e.Window.Dispose();
            destroyed.TrySetResult();
        });
        try
        {
            await window.ShowInBrowserAsync("""
                <!doctype html><html><head><script src="webui.js"></script></head><body>
                <script>(async()=>{await webui.connected;await destroy();})();</script>
                </body></html>
                """, browser.Value, timeout.Token);
            await destroyed.Task.WaitAsync(timeout.Token);
            await WebUiApplication.ExitAsync(timeout.Token);
            await WebUiApplication.WaitAsync(timeout.Token);
            Assert.Null(window.Url);
            Assert.Equal((nuint)0, window.BrowserProcessId);
        }
        finally
        {
            await window.DisposeAsync();
            WebUiApplication.SetConnectionTimeout(15);
        }
    }

    // Google Chrome's Linux launcher puts the browser's standard output and error behind two `cat` processes before it
    // starts the browser, so its helpers hold those cats' pipes, not Runic Artifex's (#1273). A kill of the browser's tree ends
    // the cats first; their exit closes Runic Artifex's pipes while the network service still writes the profile. Closing must
    // wait for every process that names the profile, not only for the pipes.
    [Test]
    public async Task ClosingBrowserWaitsForHelpersThatDoNotHoldItsPipes()
    {
        if (!OperatingSystem.IsLinux()) return;

        var folder = Directory.CreateTempSubdirectory("rax-desktop-launcher-");
        var window = new WebUiWindow();
        try
        {
            var executable = Path.Combine(folder.FullName, ChromeExecutableName());
            Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
            await File.WriteAllTextAsync(executable, """
                #!/usr/bin/env bash
                for arg do
                  case "$arg" in
                    --user-data-dir=*) profile=${arg#*=} ;;
                    --gate=*) gate=${arg#*=} ;;
                  esac
                done
                # As /opt/google/chrome/google-chrome does before it starts the browser.
                exec < /dev/null
                exec > >(exec cat)
                exec 2> >(exec cat >&2)
                # A helper that names the profile, as Chromium's do, and writes it once released.
                sh -c 'while [ ! -f "$1/release-helper" ]; do sleep 0.02; done; mkdir -p "$2/Default"; printf late > "$2/Default/helper-write"; touch "$1/helper-finished"' \
                  helper "$gate" "$profile" "--user-data-dir=$profile" &
                touch "$gate/ready"
                while [ ! -f "$gate/exit-parent" ]; do sleep 0.02; done
                exit 0
                """);
            File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            WebUiApplication.SetBrowserFolder(folder.FullName);
            WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, false);
            window.SetBrowserArguments($"--gate=\"{folder.FullName}\"");
            using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(10));
            await window.ShowInBrowserAsync(Page("launcher"), WebUiBrowser.Chrome, timeout.Token);
            var profile = window.GeneratedProfilePath;
            var processId = checked((int)window.BrowserProcessId);
            while (!File.Exists(Path.Combine(folder.FullName, "ready")))
                await Task.Delay(10, timeout.Token);

            // The tree kill reaches the launcher's cats first: Runic Artifex's pipes close while the helper still runs.
            foreach (var cat in ChildProcesses(processId).Where(child => child.Name == "cat"))
                Process.GetProcessById(cat.Id).Kill();
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "exit-parent"), string.Empty, timeout.Token);
            await WaitForProcessExitAsync(processId, timeout.Token);
            var close = window.CloseAsync(timeout.Token);
            await Assert.ThrowsAsync<TimeoutException>(() => close.WaitAsync(TimeSpan.FromMilliseconds(300)));
            Assert.True(Directory.Exists(profile));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "release-helper"), string.Empty, timeout.Token);
            await close;
            Assert.True(File.Exists(Path.Combine(folder.FullName, "helper-finished")));
            AssertProfileDeleted(window, profile);
        }
        finally
        {
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "exit-parent"), string.Empty);
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "release-helper"), string.Empty);
            await window.DisposeAsync();
            WebUiApplication.SetBrowserFolder(string.Empty);
            WebUiApplication.SetConfiguration(WebUiConfiguration.ShowWaitConnection, true);
            folder.Delete(recursive: true);
        }
    }

    [Test]
    public void ABrowserProcessNamesAProfileOnlyByItsExactArgument()
    {
        static byte[] CommandLine(params string[] arguments) => System.Text.Encoding.UTF8.GetBytes(string.Join('\0', arguments) + "\0");
        var argument = System.Text.Encoding.UTF8.GetBytes("--user-data-dir=/tmp/rax-desktop-chrome-a");
        Assert.True(BrowserProfileProcesses.NamesArgument(CommandLine("chrome", "--type=renderer", "--user-data-dir=/tmp/rax-desktop-chrome-a"), argument));
        Assert.False(BrowserProfileProcesses.NamesArgument(CommandLine("chrome", "--user-data-dir=/tmp/rax-desktop-chrome-ab"), argument));
        Assert.False(BrowserProfileProcesses.NamesArgument(CommandLine("chrome", "x--user-data-dir=/tmp/rax-desktop-chrome-a"), argument));
        Assert.False(BrowserProfileProcesses.NamesArgument([], argument));
    }

    // The direct children of a Linux process, from /proc.
    private static IEnumerable<(int Id, string Name)> ChildProcesses(int parent)
    {
        foreach (var entry in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(entry), out var id)) continue;
            string stat;
            try { stat = File.ReadAllText(Path.Combine(entry, "stat")); }
            catch (IOException) { continue; }
            // pid (comm) state ppid ...: comm can hold spaces and parentheses, so read after the last ')'.
            var close = stat.LastIndexOf(')');
            var fields = stat[(close + 2)..].Split(' ');
            if (int.Parse(fields[1], System.Globalization.CultureInfo.InvariantCulture) == parent)
                yield return (id, stat[(stat.IndexOf('(') + 1)..close]);
        }
    }

    private static void AssertProfileDeleted(WebUiWindow window, string? profile)
    {
        if (!Directory.Exists(profile)) return;

        // Only inspect our generated test profile, never browser contents or a user profile.
        string entries;
        try
        {
            entries = string.Join(", ", Directory.EnumerateFileSystemEntries(profile)
                .Take(30).Select(path => $"{Path.GetFileName(path)} ({File.GetAttributes(path)})"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            entries = exception.Message;
        }
        Assert.Fail($"Generated profile remains: {profile}. Entries: {entries}. " +
            $"Last deletion failure: {window.LastProfileCleanupFailure?.ToString() ?? "none; directory may have been recreated"}");
    }

    private static WebUiBrowser? FindChromiumBrowser()
    {
        foreach (var browser in new[]
        {
            WebUiBrowser.Chrome,
            WebUiBrowser.Edge,
            WebUiBrowser.Chromium,
            WebUiBrowser.Epic,
            WebUiBrowser.Vivaldi,
            WebUiBrowser.Brave,
            WebUiBrowser.Yandex,
        })
        {
            if (WebUiApplication.BrowserExists(browser))
            {
                return browser;
            }
        }

        return null;
    }

    private static async Task WaitForProcessExitAsync(int processId, CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                if (process.HasExited)
                {
                    return;
                }
            }
            catch (ArgumentException)
            {
                return;
            }

            await Task.Delay(25, cancellationToken);
        }
    }

    private static string Page(string value) => $$"""
        <!doctype html><html><head><script src="webui.js"></script><title>{{value}}</title></head><body>{{value}}</body></html>
        """;

    private static string ChromeExecutableName()
    {
        if (OperatingSystem.IsWindows())
        {
            return "chrome.exe";
        }
        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine("Google Chrome.app", "Contents", "MacOS", "Google Chrome");
        }
        return "google-chrome";
    }
}
