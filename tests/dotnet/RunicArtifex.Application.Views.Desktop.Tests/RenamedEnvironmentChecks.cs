extern alias cswebui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Desktop;
using TUnit.Core;
using RaxCsWebUiHost = cswebui::RunicArtifex.Application.Views.CsWebUi.RaxCsWebUiHost;

// The cases capture standard error and set environment variables, restoring both in finally blocks; the cases do not
// run in parallel (AssemblyInfo.cs), so no other case writes or reads them meanwhile.
#pragma warning disable TUnit0055 // Overwriting the Console writer can break TUnit logging

// D079.25: a host that starts while a variable of a former name is set (and its new name is not) logs an error once per
// process, event 1240 with RAXBRIDGE086, and writes it to standard error, and starts anyway: 0.25 reads only the new
// name, so the variable has no effect. The names are the generated list that the build and the tool use.
internal sealed class RenamedEnvironmentChecks
{
    private static readonly (string Old, string New) FormerServeOnly =
        RenamedEnvironmentVariables.Names.Single(name => name.New == "RAX_APPLICATION_SERVE_ONLY");

    [Test]
    public async Task DesktopHostLogsAFormerVariableOnceAndStarts()
    {
        using var environment = new FormerEnvironment();
        var recorder = new Recorder();
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(recorder);
        services.AddScoped<OrderedCollectionModel>();
        services.AddScoped<Func<IBridgeTransport, OrderedCollectionModel, IDisposable>>(
            _ => (transport, model) => new OrderedCollectionBridge(transport, model));
        await using var provider = services.BuildServiceProvider();
        await using var desktop = await DesktopHost.StartAsync(new DesktopHostOptions
        {
            WindowHostFactory = new HeadlessWindowHostFactory(),
            WaitForConnection = false,
        });

        environment.Set(FormerServeOnly.Old, "1");
        var host = TestWindows.EmbeddedHtml(provider, desktop);
        // The former serve-only switch has no effect: the Window opens with its window, not serve-only.
        await using (var window = await host.OpenWindowAsync<ProbeWindow>())
        {
            Check(((DesktopBridgeWindow<OrderedCollectionModel>)window.Host).Window.IsOpen,
                "The host did not open its Window while a former variable was set.");
        }
        Check(recorder.Entries.Count == 1, $"Expected one entry, got {recorder.Entries.Count}: {string.Join(" | ", recorder.Entries)}.");
        var (level, eventId, message) = recorder.Entries[0];
        Check(level == LogLevel.Error && eventId == 1240, $"Expected an error with event 1240, got {level} {eventId}.");
        Check(message.Contains($"The environment variable {FormerServeOnly.Old} is set, but 0.25 renamed it to {FormerServeOnly.New}", StringComparison.Ordinal)
            && message.Contains("RAXBRIDGE086", StringComparison.Ordinal), message);
        Check(environment.Error.Contains($"error RAXBRIDGE086: The environment variable {FormerServeOnly.Old} is set", StringComparison.Ordinal),
            $"Standard error does not report the variable: '{environment.Error}'.");

        // Once per process: a second host on the same process stays quiet.
        _ = TestWindows.EmbeddedHtml(provider, desktop);
        Check(recorder.Entries.Count == 1, "A second host reported the variable again.");
    }

    [Test]
    public async Task AFormerVariableBesideItsNewNameIsQuiet()
    {
        using var environment = new FormerEnvironment();
        var recorder = new Recorder();
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(recorder);
        await using var provider = services.BuildServiceProvider();
        await using var desktop = await DesktopHost.StartAsync(new DesktopHostOptions
        {
            WindowHostFactory = new HeadlessWindowHostFactory(),
            WaitForConnection = false,
        });
        // A launcher that serves hosts of both releases sets both names (the host conformance runner does).
        environment.Set(FormerServeOnly.Old, "0");
        environment.Set(FormerServeOnly.New, "0");
        _ = TestWindows.EmbeddedHtml(provider, desktop);
        Check(recorder.Entries.Count == 0 && environment.Error.Length == 0,
            $"A former variable beside its new name was reported: {string.Join(" | ", recorder.Entries)} {environment.Error}");
    }

    [Test]
    public async Task CsWebUiHostLogsAFormerVariable()
    {
        using var environment = new FormerEnvironment();
        var recorder = new Recorder();
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(recorder);
        await using var provider = services.BuildServiceProvider();
        environment.Set(FormerServeOnly.Old, "1");
        _ = new RaxCsWebUiHost(provider);
        Check(recorder.Entries.Count == 1 && recorder.Entries[0].EventId == 1240 && recorder.Entries[0].Level == LogLevel.Error,
            $"CS-WebUI did not log the former variable: {string.Join(" | ", recorder.Entries)}.");
        Check(environment.Error.Contains("error RAXBRIDGE086:", StringComparison.Ordinal), environment.Error);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    // Clears every listed variable, former and new, captures standard error and lets the next host report; restores all.
    private sealed class FormerEnvironment : IDisposable
    {
        private readonly Dictionary<string, string?> _previous = [];
        private readonly TextWriter _error = Console.Error;
        private readonly StringWriter _captured = new();

        public FormerEnvironment()
        {
            foreach (var (old, renamed) in RenamedEnvironmentVariables.Names)
            {
                foreach (string name in new[] { old, renamed })
                {
                    _previous[name] = Environment.GetEnvironmentVariable(name);
                    Environment.SetEnvironmentVariable(name, null);
                }
            }
            RenamedEnvironmentReport.ResetForTests();
            Console.SetError(_captured);
        }

        public string Error => _captured.ToString();

        // Only a listed name, which Dispose restores.
        public void Set(string name, string value) => Environment.SetEnvironmentVariable(
            _previous.ContainsKey(name) ? name : throw new ArgumentException($"{name} is not a listed variable.", nameof(name)), value);

        public void Dispose()
        {
            Console.SetError(_error);
            foreach (var (name, value) in _previous) Environment.SetEnvironmentVariable(name, value);
            RenamedEnvironmentReport.ResetForTests();
        }
    }

    // Records level, event ID and message of every entry at Warning or above.
    private sealed class Recorder : ILoggerFactory, ILogger
    {
        public List<(LogLevel Level, int EventId, string Message)> Entries { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public void AddProvider(ILoggerProvider provider) { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) lock (Entries) Entries.Add((logLevel, eventId.Id, formatter(state, exception)));
        }
        public void Dispose() { }
    }

    private sealed class HeadlessWindowHostFactory : IDesktopWindowHostFactory
    {
        public bool IsSupported => true;
        public IDesktopWindowHost Create() => new HeadlessWindowHost();
    }

    private sealed class HeadlessWindowHost : IDesktopWindowHost
    {
        private volatile bool _open;
        public event EventHandler? Closed;
        public bool IsOpen => _open;
        public nint NativeHandle => _open ? 0x5252 : 0;
        public ValueTask OpenAsync(Uri url, DesktopWindowHostOptions options, CancellationToken cancellationToken = default)
        { _open = true; return ValueTask.CompletedTask; }
        public ValueTask NavigateAsync(Uri url, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask CloseAsync(CancellationToken cancellationToken = default)
        {
            if (_open) { _open = false; Closed?.Invoke(this, EventArgs.Empty); }
            return ValueTask.CompletedTask;
        }
        public ValueTask FocusAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask MinimizeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask ToggleMaximizedAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask ResizeAsync(int width, int height, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask MoveAsync(int x, int y, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask BeginMoveAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
        public ValueTask DisposeAsync() { _open = false; return ValueTask.CompletedTask; }
    }
}
