using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace RunicArtifex.Application.Views.Desktop.Tests;

// The application role of the conformance adapter (eng/conformance/PROTOCOL.md, "Host protocol"; HostConformanceAdapter
// dispatches the host.app ops here). The driver plays the development tool, the window's page and the development
// server; this adapter only starts the test application as a process of its own (ApplicationConformanceProgram) with
// the environment the driver names, relays its standard input and output, and passes the user's and the application's
// actions, the log and the environment over the program's control channel. It checks nothing itself.
internal sealed class ConformanceApplication : IAsyncDisposable
{
    private readonly Process _process;
    private readonly TcpListener _listener;
    private readonly Task<TcpClient> _accepted;
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>();
    private readonly List<string> _output = [];
    private readonly List<string> _errors = [];
    private readonly List<JsonObject> _log = [];
    private readonly TaskCompletionSource<string> _page = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<long, TaskCompletionSource<JsonObject>> _replies = [];
    private readonly SemaphoreSlim _send = new(1, 1);
    private StreamWriter? _control;
    private long _nextSeq;
    private bool _inputClosed;

    private ConformanceApplication(Process process, TcpListener listener)
    {
        _process = process;
        _listener = listener;
        _accepted = AcceptAsync();
    }

    // Whether this machine can show a window of the platform's own web engine: Windows and macOS always, Linux with a
    // display (the corpus's `webview` capability).
    internal static bool CanShowWebView =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ||
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));

    // The web engine of the platform's windows, whose inspector variables the profile names.
    internal static string Engine => OperatingSystem.IsWindows() ? "webview2" : OperatingSystem.IsMacOS() ? "wkwebview" : "webkitgtk";

    public static ConformanceApplication Start(JsonObject args)
    {
        var presentation = args["presentation"]?.GetValue<string>() ?? "headless";
        if (presentation is not ("headless" or "webview")) throw new NotSupportedException($"The .NET application adapter has no presentation {presentation}.");
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var startPage = args["startPage"]?.GetValue<string>() ?? "index.html";
        if (startPage is not ("index.html" or "app/index.html")) throw new NotSupportedException($"The test application has no start page {startPage}.");
        var guest = HostedGuestProgram.StartInfo(ApplicationConformanceProgram.Argument, presentation == "headless" ? "window" : "webview", startPage);
        var start = new ProcessStartInfo(guest.FileName)
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in guest.Arguments) start.ArgumentList.Add(argument);
        foreach (var (name, value) in args["environment"]?.AsObject() ?? [])
        {
            if (value is null) start.Environment.Remove(name);
            else start.Environment[name] = value.GetValue<string>();
        }
        start.Environment[ApplicationConformanceProgram.ControlPortVariable] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch
        {
            listener.Stop();
            process.Dispose();
            throw;
        }
        var application = new ConformanceApplication(process, listener);
        _ = application.ReadOutputAsync();
        _ = application.ReadErrorsAsync();
        return application;
    }

    public async Task<JsonNode?> HandleAsync(string op, JsonObject args)
    {
        switch (op)
        {
            case "host.app.line":
                return new JsonObject { ["line"] = await NextLineAsync(Wait(args)) };
            case "host.app.input":
                if (args["line"]?.GetValue<string>() is { } line && !_inputClosed)
                {
                    await _process.StandardInput.WriteAsync(line + "\n");
                    await _process.StandardInput.FlushAsync();
                }
                return new JsonObject();
            case "host.app.closeInput":
                if (!_inputClosed)
                {
                    _inputClosed = true;
                    _process.StandardInput.Close();
                }
                return new JsonObject();
            case "host.app.page":
                var page = await _page.Task.CompletesWithinAsync(Wait(args)) ? await _page.Task : null;
                return new JsonObject { ["url"] = page, ["credential"] = null };
            case "host.app.act":
                var action = args["action"]!.AsObject();
                var request = action["action"]!.GetValue<string>() switch
                {
                    "setAppearance" => new JsonObject { ["op"] = "setAppearance", ["appearance"] = action["appearance"]!.DeepClone() },
                    "close" => new JsonObject { ["op"] = "closeWindow" },
                    var other => throw new NotSupportedException($"The .NET application adapter has no action {other}."),
                };
                await RequestAsync(request, TimeSpan.FromSeconds(30));
                return new JsonObject();
            case "host.app.log":
                lock (_log) return new JsonObject { ["records"] = new JsonArray([.. _log.Select(static record => (JsonNode)record.DeepClone())]) };
            case "host.app.environment":
                var reply = await RequestAsync(new JsonObject { ["op"] = "environment", ["names"] = args["names"]!.DeepClone() }, Wait(args) + TimeSpan.FromSeconds(5));
                return new JsonObject { ["values"] = reply["values"]?.DeepClone() };
            case "host.app.exit":
                if (await _process.WaitForExitAsync(CancellationToken.None).CompletesWithinAsync(Wait(args)))
                    return new JsonObject { ["state"] = "exited", ["code"] = _process.ExitCode };
                return new JsonObject { ["state"] = "running" };
            case "host.app.output":
                lock (_output)
                lock (_errors)
                    return new JsonObject
                    {
                        ["lines"] = new JsonArray([.. _output.Select(static l => (JsonNode)l)]),
                        ["errors"] = new JsonArray([.. _errors.Select(static l => (JsonNode)l)]),
                    };
            default:
                throw new NotSupportedException($"The .NET application adapter has no op {op}.");
        }
    }

    private static TimeSpan Wait(JsonObject args) => TimeSpan.FromMilliseconds(args["waitMs"]?.GetValue<double>() ?? 0);

    private async Task<string?> NextLineAsync(TimeSpan wait)
    {
        using var timeout = new CancellationTokenSource(wait);
        try
        {
            return await _lines.Reader.WaitToReadAsync(timeout.Token) && _lines.Reader.TryRead(out var line) ? line : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private async Task ReadOutputAsync()
    {
        while (await _process.StandardOutput.ReadLineAsync() is { } line)
        {
            lock (_output) _output.Add(line);
            _lines.Writer.TryWrite(line);
        }
        _lines.Writer.TryComplete();
    }

    private async Task ReadErrorsAsync()
    {
        while (await _process.StandardError.ReadLineAsync() is { } line)
        {
            Console.Error.WriteLine($"application: {line}");
            lock (_errors) _errors.Add(line);
        }
    }

    // The control channel: the program's events and its replies to RequestAsync.
    private async Task<TcpClient> AcceptAsync()
    {
        var client = await _listener.AcceptTcpClientAsync();
        var stream = client.GetStream();
        _control = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        _ = Task.Run(async () =>
        {
            using var reader = new StreamReader(stream, new UTF8Encoding(false));
            try
            {
                while (await reader.ReadLineAsync() is { } line)
                {
                    var message = JsonNode.Parse(line)!.AsObject();
                    if (message["event"]?.GetValue<string>() is { } kind)
                    {
                        if (kind == "page") _page.TrySetResult(message["url"]!.GetValue<string>());
                        else if (kind == "log")
                        {
                            message.Remove("event");
                            lock (_log) _log.Add(message);
                        }
                        continue;
                    }
                    TaskCompletionSource<JsonObject>? reply;
                    lock (_replies)
                        if (_replies.Remove(message["seq"]!.GetValue<long>(), out reply)) { }
                    reply?.TrySetResult(message);
                }
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            lock (_replies)
            {
                foreach (var waiting in _replies.Values) waiting.TrySetException(new InvalidOperationException("The test application's control channel closed."));
                _replies.Clear();
            }
        });
        return client;
    }

    private async Task<JsonObject> RequestAsync(JsonObject request, TimeSpan wait)
    {
        if (!await _accepted.CompletesWithinAsync(TimeSpan.FromSeconds(30)))
            throw new InvalidOperationException("The test application did not connect its control channel.");
        await _accepted;
        var seq = Interlocked.Increment(ref _nextSeq);
        request["seq"] = seq;
        var reply = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_replies) _replies[seq] = reply;
        await _send.WaitAsync();
        try { await _control!.WriteLineAsync(request.ToJsonString()); }
        finally { _send.Release(); }
        if (!await reply.Task.CompletesWithinAsync(wait)) throw new TimeoutException($"The test application did not answer {request["op"]} within {wait.TotalMilliseconds} ms.");
        var message = await reply.Task;
        if (message["error"] is { } error) throw new InvalidOperationException(error.GetValue<string>());
        return message["ok"]?.AsObject() ?? [];
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            try { _process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            await _process.WaitForExitAsync().CompletesWithinAsync(TimeSpan.FromSeconds(10));
        }
        _listener.Stop();
        if (_accepted.IsCompletedSuccessfully) _accepted.Result.Dispose();
        _process.Dispose();
        _send.Dispose();
    }
}
