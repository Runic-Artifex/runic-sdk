using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Desktop;
using RunicArtifex.Platform;

namespace RunicArtifex.Application.Views.Desktop.Tests;

// The application role's test application (specs/desktop/host-conformance/README.md, "Application scenarios"): this test
// executable with --conformance-application <presentation> <start page>, which ApplicationConformanceAdapter starts as a process of
// its own, so the development host profile's environment, standard input and standard output are the process's
// (development-host-profile.md). It runs RaxDesktopHost with one Main Window, whose start page is index.html or
// app/index.html of a web root it writes, and no surface options of its own, as an application that dotnet rax dev starts. The process's
// environment decides serve-only and Development; the presentation argument decides the rest:
// - window: Runic Desktop windows without a screen (HeadlessWindowHostFactory), which load no page, so the runner is the
//   page; the control channel reports the address each window loads;
// - webview: the platform's own windows and web engine, for the inspector variables.
// The control channel is a loopback connection to the adapter (RAX_TEST_CONTROL_PORT), one JSON object per line: the
// adapter sends {seq, op, ...} (setAppearance, closeWindow, environment), the program answers {seq, ok} and sends
// {event: "page", url} and {event: "log", level, category, id, name, text} on its own.
internal static partial class ApplicationConformanceProgram
{
    internal const string Argument = "--conformance-application";
    internal const string ControlPortVariable = "RAX_TEST_CONTROL_PORT";

    // The test application's page: a document that loads nothing, so no page connects on its own.
    internal const string Page = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>Conformance</title></head><body><p>Conformance</p></body></html>
        """;

    public static int Run(string presentation, string startPage)
    {
        var root = Directory.CreateTempSubdirectory("rax-app-conformance-");
        try
        {
            // The web root: a page and a file at its root and in app/, so a scenario's start page decides the Window's
            // path (development-host-profile.md, "Development server").
            Directory.CreateDirectory(Path.Combine(root.FullName, "app"));
            foreach (var folder in (string[])["", "app"])
            {
                File.WriteAllText(Path.Combine(root.FullName, folder, "index.html"), Page);
                File.WriteAllText(Path.Combine(root.FullName, folder, "served.txt"), "served by the web root\n");
            }
            using var control = Control.Connect();
            var settings = new HostAppearanceSettings();
            var services = new ServiceCollection();
            services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(new ControlLoggerProvider(control)));
            services.AddSingleton<IDesktopSettings>(settings);
            services.AddScoped<OrderedCollectionModel>();
            services.AddScoped<Func<IBridgeTransport, OrderedCollectionModel, IDisposable>>(
                _ => (transport, model) => new OrderedCollectionBridge(transport, model));
            services.AddRaxWindowService();
            using var provider = services.BuildServiceProvider();
            var desktopOptions = presentation switch
            {
                "window" => new DesktopHostOptions { WaitForConnection = false, WindowHostFactory = new HeadlessWindowHostFactory(control) },
                // The platform's own web engine, and only it: on Linux WebKitGTK 4.1, which an application selects.
                "webview" => new DesktopHostOptions
                {
                    WaitForConnection = false,
                    Linux = new LinuxDesktopOptions { EmbeddedBackend = LinuxEmbeddedBackend.Gtk3WebKit41 },
                },
                _ => throw new ArgumentException($"Unknown presentation {presentation}.", nameof(presentation)),
            };
            // The presentation server's own log too (a failed request), for the runner's failure output.
            desktopOptions = desktopOptions with
            {
                ConfigureServices = server => server.AddLogging(logging => logging.AddProvider(new ControlLoggerProvider(control))),
                // Runic Desktop's diagnostics, such as why a presentation was unavailable, as warnings of the log.
                DiagnosticSink = diagnostic => control.Send(new JsonObject
                {
                    ["event"] = "log",
                    ["level"] = "warning",
                    ["category"] = "RunicArtifex.Desktop.Diagnostics",
                    ["id"] = 0,
                    ["name"] = diagnostic.Code,
                    ["text"] = $"{diagnostic.Code}: {diagnostic.Message} {diagnostic.Remediation}",
                    ["exception"] = null,
                }),
            };
            var hostOptions = presentation == "webview"
                ? new RaxDesktopHostOptions
                {
                    WindowOptions = new DesktopWindowOptions { Browser = BrowserKind.Embedded, PresentationPolicy = DesktopPresentationPolicy.RequestedOnly },
                }
                : new RaxDesktopHostOptions();
            return RaxDesktopHost.Run(provider, desktopOptions, hostOptions, async host =>
            {
                await using (var window = await host.OpenWindowAsync<ConformanceMainWindow>(new RaxWindowOptions
                {
                    ContentRoot = root.FullName,
                    StartPage = startPage,
                }))
                {
                    control.Handle = request => Handle(request, settings, window);
                    await window.WaitForCloseAsync();
                }
                // It keeps running after its Main Window closed, until the runner stops it, so a check after the close
                // sees what the host serves then rather than an ended process.
                try { await Task.Delay(Timeout.Infinite, host.Desktop.ShutdownRequested); }
                catch (OperationCanceledException) { }
                return 0;
            });
        }
        finally
        {
            try { root.Delete(recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<JsonNode?> Handle(JsonObject request, HostAppearanceSettings settings, ConformanceMainWindow window)
    {
        switch (request["op"]!.GetValue<string>())
        {
            case "setAppearance":
                var appearance = request["appearance"]!.AsObject();
                settings.Set(new DesktopAppearance(appearance["colorScheme"]!.GetValue<string>() == "dark" ? DesktopColorScheme.Dark : DesktopColorScheme.Light,
                    ReducedMotion: false)
                {
                    Contrast = appearance["contrast"]!.GetValue<string>() switch
                    {
                        "more" => DesktopContrast.More,
                        "forced-colors" => DesktopContrast.ForcedColors,
                        _ => DesktopContrast.NoPreference,
                    },
                    TextScale = 1,
                });
                return new JsonObject();
            case "closeWindow":
                await window.CloseAsync(TimeSpan.Zero);
                return new JsonObject();
            case "environment":
                var values = new JsonObject();
                foreach (var name in request["names"]!.AsArray()) values[name!.GetValue<string>()] = Read(name.GetValue<string>());
                return new JsonObject { ["values"] = values };
            default:
                throw new NotSupportedException($"The test application has no op {request["op"]}.");
        }
    }

    // The variable as the platform's web engine reads it: the C library's environment on Unix (WebKitGTK reads it with
    // g_getenv), which Environment.SetEnvironmentVariable does not change there; the process environment on Windows.
    private static string? Read(string name)
    {
        if (OperatingSystem.IsWindows()) return Environment.GetEnvironmentVariable(name);
        var value = NativeEnvironment.GetEnv(name);
        return value == 0 ? null : Marshal.PtrToStringUTF8(value);
    }

    private static partial class NativeEnvironment
    {
        [LibraryImport("libc", EntryPoint = "getenv", StringMarshalling = StringMarshalling.Utf8)]
        internal static partial nint GetEnv(string name);
    }

    // The control channel to the adapter: requests are handled one at a time, in order; events and replies are written
    // under one lock, one line each.
    internal sealed class Control : IDisposable
    {
        private readonly TcpClient? _client;
        private readonly StreamWriter? _writer;
        private readonly object _gate = new();
        private readonly TaskCompletionSource<Func<JsonObject, Task<JsonNode?>>> _handle = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private Control(TcpClient? client)
        {
            _client = client;
            if (client is null) return;
            var stream = client.GetStream();
            _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            var reader = new StreamReader(stream, new UTF8Encoding(false));
            _ = Task.Run(async () =>
            {
                while (await reader.ReadLineAsync() is { } line)
                {
                    var request = JsonNode.Parse(line)!.AsObject();
                    JsonObject reply;
                    try
                    {
                        var handle = await _handle.Task;
                        reply = new JsonObject { ["seq"] = request["seq"]!.GetValue<long>(), ["ok"] = await handle(request) };
                    }
                    catch (Exception error)
                    {
                        reply = new JsonObject { ["seq"] = request["seq"]!.GetValue<long>(), ["error"] = $"{error.GetType().Name}: {error.Message}" };
                    }
                    Send(reply);
                }
            });
        }

        public Func<JsonObject, Task<JsonNode?>> Handle
        {
            set => _handle.TrySetResult(value);
        }

        public static Control Connect()
        {
            if (!int.TryParse(Environment.GetEnvironmentVariable(ControlPortVariable), out var port)) return new Control(null);
            var client = new TcpClient();
            client.Connect(System.Net.IPAddress.Loopback, port);
            return new Control(client);
        }

        public void Send(JsonObject message)
        {
            // Without the adapter, as when the program runs by hand, events go to standard error.
            if (_writer is null)
            {
                Console.Error.WriteLine(message.ToJsonString());
                return;
            }
            lock (_gate)
            {
                try { _writer.WriteLine(message.ToJsonString()); }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }
        }

        public void Dispose()
        {
            lock (_gate) _writer?.Dispose();
            _client?.Dispose();
        }
    }

    // Every log record of the application, as its text, for the runner's log expectations.
    private sealed class ControlLoggerProvider(Control control) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new ControlLogger(control, categoryName);

        public void Dispose() { }
    }

    private sealed class ControlLogger(Control control, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            control.Send(new JsonObject
            {
                ["event"] = "log",
                ["level"] = logLevel switch
                {
                    LogLevel.Critical => "critical",
                    LogLevel.Error => "error",
                    LogLevel.Warning => "warning",
                    LogLevel.Information => "information",
                    LogLevel.Debug => "debug",
                    _ => "trace",
                },
                ["category"] = category,
                ["id"] = eventId.Id,
                ["name"] = eventId.Name,
                ["text"] = formatter(state, exception),
                ["exception"] = exception?.ToString(),
            });
    }

    // Runic Desktop windows without a screen: each reports the address it would load on the control channel, and loads
    // nothing, so the runner connects as its page.
    private sealed class HeadlessWindowHostFactory(Control control) : IDesktopWindowHostFactory
    {
        public bool IsSupported => true;

        public IDesktopWindowHost Create() => new HeadlessWindowHost(control);
    }

    private sealed class HeadlessWindowHost(Control control) : IDesktopWindowHost
    {
        private volatile bool _open;

        public event EventHandler? Closed;

        public bool IsOpen => _open;

        public nint NativeHandle => _open ? 0x5252 : 0;

        public ValueTask OpenAsync(Uri url, DesktopWindowHostOptions options, CancellationToken cancellationToken = default)
        {
            _open = true;
            control.Send(new JsonObject { ["event"] = "page", ["url"] = url.ToString() });
            return ValueTask.CompletedTask;
        }

        public ValueTask NavigateAsync(Uri url, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask CloseAsync(CancellationToken cancellationToken = default)
        {
            if (_open)
            {
                _open = false;
                Closed?.Invoke(this, EventArgs.Empty);
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask FocusAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask MinimizeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask ToggleMaximizedAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask ResizeAsync(int width, int height, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask MoveAsync(int x, int y, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask BeginMoveAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask DisposeAsync()
        {
            _open = false;
            return ValueTask.CompletedTask;
        }
    }
}
