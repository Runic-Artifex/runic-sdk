using TUnit.Core;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using RunicArtifex.Desktop;

namespace RunicArtifex.Desktop.Tests;

public sealed class BrowserBridgeTests
{
    private readonly TestOutput output = new();

    [Test]
    [DisplayName("UpstreamStyleCallbackAndJavaScriptRoundTripRunsInChromium(delayedPageLoad: $delayedPageLoad)")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UpstreamStyleCallbackAndJavaScriptRoundTripRunsInChromium(bool delayedPageLoad)
    {
        var chrome = FindChrome();
        if (chrome is null)
        {
            return;
        }

        using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(20));
        await using var window = new WebUiWindow();
        var pageObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // The page's requests as the server saw them, for a timeout's message: whether the browser or the server stalled.
        var started = Stopwatch.StartNew();
        var served = new System.Collections.Concurrent.ConcurrentQueue<string>();
        window.SetFileHandler(async (path, cancellationToken) =>
        {
            served.Enqueue($"+{started.Elapsed.TotalSeconds:0.000}s {path}");
            if (path != "/startup.js") return null;
            if (delayedPageLoad)
            {
                // Hold the parser before <body> until CDP has observed the loading page.
                // The former 100 x 25 ms result poll expired during this valid navigation.
                await pageObserved.Task.WaitAsync(cancellationToken);
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
            }
            return new WebUiContent(ReadOnlyMemory<byte>.Empty, "text/javascript; charset=utf-8");
        });
        window.Bind("exercise", e =>
        {
            var result = e.Window.ExecuteJavaScript("return 6 * 7;", TimeSpan.FromSeconds(5));
            e.SendRaw("acceptBytes", [1, 0, 2]);
            return result;
        });
        window.Bind("clicker", e =>
        {
            if (e.EventType == WebUiEventType.MouseClick)
            {
                e.RunJavaScript("globalThis.clickResult = 'clicked';");
            }
        });
        window.Bind("large", static e => (long)e.GetBytes().Length);

        var url = await window.StartServerAsync("""
            <!doctype html>
            <html><head><script src="startup.js"></script><script src="webui.js"></script><title>WAIT</title></head>
            <body data-result="waiting"><button id="exercise">Exercise</button><button id="clicker">Click</button>
            <script>
              globalThis.acceptBytes = data => globalThis.rawResult = Array.from(data).join(',');
              (async () => {
                await webui.connected;
                const value = await exercise();
                const largeSize = await large('A'.repeat(150000));
                document.querySelector('#clicker').click();
                while (globalThis.rawResult === undefined || globalThis.clickResult === undefined) {
                  await new Promise(resolve => setTimeout(resolve, 10));
                }
                document.body.dataset.result = `${value}:${globalThis.rawResult}:${globalThis.clickResult}:${largeSize}`;
                document.title = 'PASS';
              })().catch(error => {
                globalThis.testError = String(error?.stack ?? error);
                document.title = 'FAIL';
              });
            </script></body></html>
            """, timeout.Token);

        var profile = Directory.CreateTempSubdirectory("rax-desktop-chrome-");
        using var process = StartChrome(chrome, profile.FullName, url);
        using var browserOutputLifetime = new CancellationTokenSource();
        Task<string> browserErrors = ReadBrowserErrorsAsync(process.StandardError, browserOutputLifetime.Token);
        try
        {
            output.WriteLine($"Chromium process {process.Id}: waiting for DevTools.");
            var debuggerPort = await ReadDebuggerPortAsync(profile.FullName, timeout.Token);
            var debuggerUrl = await FindPageDebuggerUrlAsync(debuggerPort, url, timeout.Token);
            output.WriteLine("Chromium page discovered; connecting and exercising the bridge.");
            using var devTools = new ClientWebSocket();
            await devTools.ConnectAsync(debuggerUrl, timeout.Token);

            try
            {
                await WaitForBridgeResultAsync(devTools, "42:1,0,2:clicked:150000", timeout.Token, pageObserved);
            }
            catch (TimeoutException exception)
            {
                throw new TimeoutException($"{exception.Message}; content requests the server saw: [{string.Join(", ", served)}]", exception);
            }

            if (delayedPageLoad)
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    EvaluateAsync(devTools, int.MaxValue, "throw new Error('diagnostic probe')", timeout.Token));
                Assert.Contains("diagnostic probe", error.Message, StringComparison.Ordinal);
            }
        }
        finally
        {
            output.WriteLine("Stopping Chromium.");
            try { await StopChromeAsync(process, profile.FullName); }
            finally
            {
                await browserOutputLifetime.CancelAsync();
                output.WriteLine(await browserErrors.WaitScaledAsync(TimeSpan.FromSeconds(5)));
            }
            output.WriteLine("Chromium stopped; removing its profile.");
            await BrowserTestProfile.DeleteAsync(profile.FullName, TimeSpan.FromSeconds(10));
            output.WriteLine("Browser cleanup complete; disposing the application host.");
        }
    }

    // D040: under script-src 'self' without 'unsafe-eval', the bridge calls the host and receives a state push, which
    // it parses as data, while the page's inline script, its string evaluation and ExecuteJavaScriptAsync are refused.
    [Test]
    public async Task StatePushArrivesUnderAPolicyWithoutUnsafeEvalInChromium()
    {
        var chrome = FindChrome();
        if (chrome is null)
        {
            return;
        }

        const string Policy = "default-src 'self'; script-src 'self'; object-src 'none'; base-uri 'self'";
        using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(20));
        await using var window = new WebUiWindow();
        window.SetFileHandler((path, _) => ValueTask.FromResult<WebUiContent?>(path switch
        {
            "/strict.html" => new WebUiContent("""
                <!doctype html>
                <html><head><title>WAIT</title><script src="webui.js"></script><script src="strict.js"></script>
                <script>document.title = 'inline script ran';</script></head><body data-result="waiting"></body></html>
                """u8.ToArray(), "text/html; charset=utf-8", headers: new Dictionary<string, string> { ["Content-Security-Policy"] = Policy }),
            "/strict.js" => WebUiContent.FromText("""
                globalThis.__raxDesktopViews.onMessage(message => {
                  const state = JSON.parse(message);
                  let evaluation = 'allowed';
                  try { new Function('return 1')(); } catch (error) { evaluation = error.name; }
                  document.body.dataset.result = `${state.value}:${state.text}:${evaluation}:${document.title}`;
                  document.title = 'PASS';
                });
                webui.connected.then(() => webui.call('ready')).catch(error => {
                  globalThis.testError = String(error?.stack ?? error);
                  document.title = 'FAIL';
                });
                """, "text/javascript; charset=utf-8"),
            _ => null,
        }));
        window.Bind("ready", e => { _ = window.PushViewsMessageAsync("{\"value\":42,\"text\":\"Grüße\"}"u8.ToArray()); });

        var url = new Uri(await window.StartServerAsync("unused", timeout.Token), "strict.html");
        var profile = Directory.CreateTempSubdirectory("rax-desktop-chrome-");
        using var process = StartChrome(chrome, profile.FullName, url);
        using var browserOutputLifetime = new CancellationTokenSource();
        Task<string> browserErrors = ReadBrowserErrorsAsync(process.StandardError, browserOutputLifetime.Token);
        try
        {
            var debuggerPort = await ReadDebuggerPortAsync(profile.FullName, timeout.Token);
            var debuggerUrl = await FindPageDebuggerUrlAsync(debuggerPort, url, timeout.Token);
            using var devTools = new ClientWebSocket();
            await devTools.ConnectAsync(debuggerUrl, timeout.Token);

            await WaitForBridgeResultAsync(devTools, "42:Grüße:EvalError:WAIT", timeout.Token);
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                window.ExecuteJavaScriptAsync("return 1;", TimeSpan.FromSeconds(5), cancellationToken: timeout.Token));
            Assert.StartsWith("JavaScript execution failed", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            try { await StopChromeAsync(process, profile.FullName); }
            finally
            {
                await browserOutputLifetime.CancelAsync();
                output.WriteLine(await browserErrors.WaitScaledAsync(TimeSpan.FromSeconds(5)));
            }
            await BrowserTestProfile.DeleteAsync(profile.FullName, TimeSpan.FromSeconds(10));
        }
    }

    // 0.14 T2: the Views connection opens once the token check is sent, before its reply, and requests made at once
    // follow the token check on the socket, in order, and are answered.
    [Test]
    public async Task ViewsRequestsFollowTheTokenCheckWithoutWaitingInChromium()
    {
        var chrome = FindChrome();
        if (chrome is null)
        {
            return;
        }

        const string Policy = "default-src 'self'; script-src 'self'; object-src 'none'; base-uri 'self'";
        using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(20));
        await using var window = new WebUiWindow();
        window.SetFileHandler((path, _) => ValueTask.FromResult<WebUiContent?>(path switch
        {
            "/strict.html" => new WebUiContent("""
                <!doctype html>
                <html><head><title>WAIT</title><script src="webui.js"></script><script src="strict.js"></script></head>
                <body data-result="waiting"></body></html>
                """u8.ToArray(), "text/html; charset=utf-8", headers: new Dictionary<string, string> { ["Content-Security-Policy"] = Policy }),
            "/strict.js" => WebUiContent.FromText("""
                const views = globalThis.__raxDesktopViews;
                let tokenAcceptedAtOpen;
                views.onConnectionChange(connected => {
                  if (connected && tokenAcceptedAtOpen === undefined) tokenAcceptedAtOpen = webui.isConnected();
                });
                Promise.all([views.request('echo', 'first'), views.request('echo', 'second')]).then(replies => {
                  document.body.dataset.result = `${replies.join('|')}:${tokenAcceptedAtOpen}:${webui.isConnected()}`;
                  document.title = 'PASS';
                }).catch(error => {
                  globalThis.testError = String(error?.stack ?? error);
                  document.title = 'FAIL';
                });
                """, "text/javascript; charset=utf-8"),
            _ => null,
        }));
        window.Bind("echo", static e => $"{e.GetString()}");

        var url = new Uri(await window.StartServerAsync("unused", timeout.Token), "strict.html");
        var profile = Directory.CreateTempSubdirectory("rax-desktop-chrome-");
        using var process = StartChrome(chrome, profile.FullName, url);
        using var browserOutputLifetime = new CancellationTokenSource();
        Task<string> browserErrors = ReadBrowserErrorsAsync(process.StandardError, browserOutputLifetime.Token);
        try
        {
            var debuggerPort = await ReadDebuggerPortAsync(profile.FullName, timeout.Token);
            var debuggerUrl = await FindPageDebuggerUrlAsync(debuggerPort, url, timeout.Token);
            using var devTools = new ClientWebSocket();
            await devTools.ConnectAsync(debuggerUrl, timeout.Token);

            await WaitForBridgeResultAsync(devTools, "first|second:false:true", timeout.Token);
        }
        finally
        {
            try { await StopChromeAsync(process, profile.FullName); }
            finally
            {
                await browserOutputLifetime.CancelAsync();
                output.WriteLine(await browserErrors.WaitScaledAsync(TimeSpan.FromSeconds(5)));
            }
            await BrowserTestProfile.DeleteAsync(profile.FullName, TimeSpan.FromSeconds(10));
        }
    }

    // I-184: an announcement the host sends while the page has the focus reaches a live region of the Bridge's own, under
    // the template's policy (no string evaluation, no inline style). The host's empty message adds both regions before
    // the first message, a repeated message is added again, and the regions are visually hidden through the CSSOM
    // without a policy violation.
    [Test]
    public async Task AnnouncementReachesTheBridgeLiveRegionUnderTheTemplatePolicyInChromium()
    {
        var chrome = FindChrome();
        if (chrome is null)
        {
            return;
        }

        const string Policy = "default-src 'self'; script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
        using var timeout = TestTimeouts.Cancellation(TimeSpan.FromSeconds(20));
        await using var window = new WebUiWindow();
        window.SetFileHandler((path, _) => ValueTask.FromResult<WebUiContent?>(path switch
        {
            "/strict.html" => new WebUiContent("""
                <!doctype html>
                <html><head><title>WAIT</title><script src="webui.js"></script><script src="strict.js"></script></head>
                <body data-result="waiting"><main>Page</main></body></html>
                """u8.ToArray(), "text/html; charset=utf-8", headers: new Dictionary<string, string> { ["Content-Security-Policy"] = Policy }),
            "/strict.js" => WebUiContent.FromText("""
                const violations = [];
                const heard = [];
                document.addEventListener('securitypolicyviolation', event => violations.push(event.violatedDirective));
                const observer = new MutationObserver(records => {
                  for (const record of records) {
                    const region = record.target;
                    if (!(region instanceof HTMLElement) || !region.dataset.raxAnnouncer) continue;
                    for (const line of record.addedNodes) {
                      globalThis.regionsAtFirstLine ??= document.querySelectorAll('[data-rax-announcer]').length;
                      heard.push(`${region.getAttribute('aria-live')}:${line.textContent}`);
                    }
                  }
                  if (heard.length < 3) return;
                  observer.disconnect();
                  const style = getComputedStyle(document.querySelector('[data-rax-announcer=polite]'));
                  const regions = document.querySelectorAll('[data-rax-announcer]').length;
                  document.body.dataset.result =
                    `${heard.join('|')}:${globalThis.regionsAtFirstLine}:${regions}:${style.position}:${style.width}:${violations.join(',')}`;
                  document.title = 'PASS';
                });
                observer.observe(document.documentElement, { childList: true, subtree: true });
                webui.connected.then(() => webui.call('ready')).catch(error => {
                  globalThis.testError = String(error?.stack ?? error);
                  document.title = 'FAIL';
                });
                """, "text/javascript; charset=utf-8"),
            _ => null,
        }));
        window.Bind("ready", e => _ = Task.Run(async () =>
        {
            // What the session sends on WebView2 once the page connects: an empty message adds both live regions.
            await window.SendRawAsync(Internal.WebUiBridge.AnnounceFunction, "polite\0"u8.ToArray(), timeout.Token);
            await window.AnnounceInPageAsync("Saved", DesktopAnnouncementPriority.Polite, timeout.Token);
            await window.AnnounceInPageAsync("Saved", DesktopAnnouncementPriority.Polite, timeout.Token);
            await window.AnnounceInPageAsync("Disk full", DesktopAnnouncementPriority.Assertive, timeout.Token);
        }));

        var url = new Uri(await window.StartServerAsync("unused", timeout.Token), "strict.html");
        Assert.False(await window.AnnounceInPageAsync("Nobody", DesktopAnnouncementPriority.Polite, timeout.Token));
        var profile = Directory.CreateTempSubdirectory("rax-desktop-chrome-");
        using var process = StartChrome(chrome, profile.FullName, url);
        using var browserOutputLifetime = new CancellationTokenSource();
        Task<string> browserErrors = ReadBrowserErrorsAsync(process.StandardError, browserOutputLifetime.Token);
        try
        {
            var debuggerPort = await ReadDebuggerPortAsync(profile.FullName, timeout.Token);
            var debuggerUrl = await FindPageDebuggerUrlAsync(debuggerPort, url, timeout.Token);
            using var devTools = new ClientWebSocket();
            await devTools.ConnectAsync(debuggerUrl, timeout.Token);

            await WaitForBridgeResultAsync(devTools, "polite:Saved|polite:Saved|assertive:Disk full:2:2:absolute:1px:", timeout.Token);
        }
        finally
        {
            try { await StopChromeAsync(process, profile.FullName); }
            finally
            {
                await browserOutputLifetime.CancelAsync();
                output.WriteLine(await browserErrors.WaitScaledAsync(TimeSpan.FromSeconds(5)));
            }
            await BrowserTestProfile.DeleteAsync(profile.FullName, TimeSpan.FromSeconds(10));
        }
    }

    private static async Task WaitForBridgeResultAsync(
        ClientWebSocket socket,
        string expected,
        CancellationToken cancellationToken,
        TaskCompletionSource? pageObserved = null)
    {
        const string expression = """
            JSON.stringify({
              url: location.href, readyState: document.readyState, title: document.title,
              result: document.body?.dataset.result,
              error: globalThis.testError,
              webui: typeof globalThis.webui, exercise: typeof globalThis.exercise,
              connected: globalThis.webui?.isConnected?.(),
              rawResult: globalThis.rawResult, clickResult: globalThis.clickResult
            })
            """;
        string? state = null;
        try
        {
            // Discovering a page target does not mean its document or bridge is ready.
            // Use the test's deadline, preserving the last observed state on timeout.
            for (var id = 1; ; id++)
            {
                state = await EvaluateAsync(socket, id, expression, cancellationToken);
                pageObserved?.TrySetResult();
                using var document = JsonDocument.Parse(state ?? throw new InvalidOperationException("Chromium returned no page state."));
                var root = document.RootElement;
                var title = root.GetProperty("title").GetString();
                var result = root.TryGetProperty("result", out var value) ? value.GetString() : null;
                Assert.True(title != "FAIL" && !root.TryGetProperty("error", out _), $"Bridge fixture failed; browser state: {state}");
                if (title == "PASS")
                {
                    Assert.True(result == expected, $"Expected result: {expected}; browser state: {state}");
                    return;
                }
                await Task.Delay(25, cancellationToken);
            }
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Bridge did not complete before the test deadline. Expected result: {expected}; last browser state: {state}", exception);
        }
    }

    private static Process StartChrome(string chrome, string profile, Uri url)
    {
        var startInfo = new ProcessStartInfo(chrome)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        startInfo.ArgumentList.Add("--headless=new");
        startInfo.ArgumentList.Add("--no-sandbox");
        startInfo.ArgumentList.Add("--disable-gpu");
        startInfo.ArgumentList.Add("--disable-dev-shm-usage");
        // I-160: the switches WebUiBrowserHost passes a browser without the application's arguments. Without
        // --no-proxy-server, Chromium waits for the system's proxy configuration before its first request, also one to
        // a loopback address that it then sends directly; automatic detection (WPAD, on by default on Windows) can take
        // seconds. The Windows and macOS sightings stayed about:blank, or loading a script, for the whole deadline. A
        // fresh profile's first-run and background network tasks, such as component updates, compete with the page.
        startInfo.ArgumentList.Add("--no-proxy-server");
        startInfo.ArgumentList.Add("--no-first-run");
        startInfo.ArgumentList.Add("--disable-background-networking");
        startInfo.ArgumentList.Add("--disable-component-update");
        startInfo.ArgumentList.Add("--remote-debugging-port=0");
        startInfo.ArgumentList.Add($"--user-data-dir={profile}");
        startInfo.ArgumentList.Add(url.AbsoluteUri);
        return Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start Chromium.");
    }

    private async Task StopChromeAsync(Process process, string profile)
    {
        if (process.HasExited) return;
        try
        {
            // Ask the browser to close its own renderer/utility processes first.
            // Killing the process tree while Chromium is spawning children is
            // platform-dependent and can prevent test cleanup from returning.
            using var shutdown = TestTimeouts.Cancellation(TimeSpan.FromSeconds(5));
            var lines = await File.ReadAllLinesAsync(Path.Combine(profile, "DevToolsActivePort"), shutdown.Token);
            if (lines.Length < 2) throw new IOException("Chromium has not published its browser endpoint.");
            using var socket = new ClientWebSocket();
            await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{lines[0]}{lines[1]}"), shutdown.Token);
            await socket.SendAsync("{\"id\":1,\"method\":\"Browser.close\"}"u8.ToArray(),
                WebSocketMessageType.Text, true, shutdown.Token);
            await process.WaitForExitAsync(shutdown.Token);
            return;
        }
        catch (Exception error) when (error is IOException or WebSocketException or OperationCanceledException)
        {
            output.WriteLine($"Chromium graceful shutdown failed: {error.Message}");
        }

        if (!process.HasExited)
        {
            // Avoid synchronous process-tree enumeration on macOS. Chromium's
            // children also monitor the browser process for parent termination.
            process.Kill(entireProcessTree: !OperatingSystem.IsMacOS());
            await process.WaitForExitAsync().WaitScaledAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task<string> ReadBrowserErrorsAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        // Always drain the pipe so Chromium cannot block on diagnostic output.
        var retained = new StringBuilder();
        var buffer = new char[4096];
        int count;
        try
        {
            while ((count = await reader.ReadAsync(buffer, cancellationToken)) != 0)
            {
                int take = Math.Min(count, 64 * 1024 - retained.Length);
                if (take > 0) retained.Append(buffer, 0, take);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        return retained.ToString();
    }

    internal static string? FindChrome()
    {
        if (Environment.GetEnvironmentVariable("PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH") is { Length: > 0 } configured)
        {
            if (!File.Exists(configured)) throw new FileNotFoundException("Configured Chromium executable is missing.", configured);
            return configured;
        }
        var names = OperatingSystem.IsWindows()
            ? new[] { "chrome.exe", "msedge.exe" }
            : new[] { "google-chrome", "chromium", "chromium-browser" };
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    // The library's reader (WebUiRemoteDebugging): polls every 25 ms on time (the test's clock in BrowserDebuggerPortTests).
    internal static Task<int> ReadDebuggerPortAsync(string profile, CancellationToken cancellationToken, TimeProvider? time = null) =>
        RunicArtifex.Desktop.Internal.WebUiRemoteDebugging.ReadActivePortAsync(profile, cancellationToken, time);

    internal static readonly TimeSpan PortPollInterval = RunicArtifex.Desktop.Internal.WebUiRemoteDebugging.PortPollInterval;

    private static async Task<Uri> FindPageDebuggerUrlAsync(
        int debuggerPort,
        Uri pageUrl,
        CancellationToken cancellationToken)
    {
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{debuggerPort}") };
        while (true)
        {
            using var document = JsonDocument.Parse(await client.GetStringAsync("/json/list", cancellationToken));
            foreach (var target in document.RootElement.EnumerateArray())
            {
                if (target.GetProperty("url").GetString() == pageUrl.AbsoluteUri)
                {
                    return new Uri(target.GetProperty("webSocketDebuggerUrl").GetString()!, UriKind.Absolute);
                }
            }

            await Task.Delay(25, cancellationToken);
        }
    }

    private static async Task<string?> EvaluateAsync(
        ClientWebSocket socket,
        int id,
        string expression,
        CancellationToken cancellationToken)
    {
        var request = Encoding.UTF8.GetBytes(
            $"{{\"id\":{id},\"method\":\"Runtime.evaluate\",\"params\":{{\"expression\":{JsonSerializer.Serialize(expression)},\"returnByValue\":true}}}}");
        await socket.SendAsync(request, WebSocketMessageType.Text, true, cancellationToken);

        var buffer = new byte[16 * 1024];
        while (true)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult response;
            do
            {
                response = await socket.ReceiveAsync(buffer, cancellationToken);
                if (response.MessageType == WebSocketMessageType.Close)
                    throw new InvalidOperationException($"Chromium closed DevTools while evaluating {expression}: {socket.CloseStatusDescription}");
                message.Write(buffer, 0, response.Count);
            }
            while (!response.EndOfMessage);

            using var document = JsonDocument.Parse(message.ToArray());
            if (document.RootElement.TryGetProperty("id", out var responseId) && responseId.GetInt32() == id)
            {
                if (document.RootElement.TryGetProperty("error", out var protocolError))
                    throw new InvalidOperationException($"Chromium DevTools failed evaluating {expression}: {protocolError}");
                var evaluation = document.RootElement.GetProperty("result");
                if (evaluation.TryGetProperty("exceptionDetails", out var exception))
                    throw new InvalidOperationException($"JavaScript failed evaluating {expression}: {exception}");
                var result = evaluation.GetProperty("result");
                return result.TryGetProperty("value", out var value) ? value.GetString() : null;
            }
        }
    }
}
