using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Menus;
using RunicArtifex.Desktop;
using RunicArtifex.Navigation;
using RunicArtifex.Platform;

namespace RunicArtifex.Application.Views.Desktop;

/// <summary>
/// Opens Runic Artifex Windows in native Runic Artifex Desktop windows with the embedded WebView, falling back to an installed
/// browser. Start it with <see cref="Run(IServiceProvider, DesktopHostOptions, RaxDesktopHostOptions, Func{RaxDesktopHost, Task{int}})"/>
/// and open Windows with <see cref="RaxWindowHostExtensions.OpenWindowAsync{TWindow}"/>:
/// <code>
/// return RaxDesktopHost.Run(provider, async host =&gt;
/// {
///     await using var window = await host.OpenWindowAsync&lt;MainWindow&gt;();
///     await window.WaitForCloseAsync();
///     return 0;
/// });
/// </code>
/// Replacing <c>RaxDesktopHost</c> with <c>RaxCsWebUiHost</c> (package <c>RunicArtifex.Application.Views.CsWebUi</c>) runs the
/// same application on CS-WebUI.
/// </summary>
/// <remarks>
/// The application runs as long as the body passed to <c>Run</c>: closing the last Window does not end it, and a body
/// may run without any Window, for example behind a status icon. To keep one copy running, claim
/// <c>ApplicationInstance.ClaimAsync</c> before <c>Run</c> and bring an open Window forward with
/// <see cref="DesktopPlatformServices.PresentAsync(IRaxWindow, RunicArtifex.Platform.DesktopActivationContext?, CancellationToken)"/> when another launch arrives, or open one for it with
/// <see cref="OpenWindowAsync{TWindow}(RaxWindowOptions?, DesktopActivationContext?, CancellationToken)"/>.
/// When <see cref="RaxDesktopHostOptions.ServeOnly"/> is set or the <c>RAX_APPLICATION_SERVE_ONLY</c> environment
/// variable is <c>1</c>, as on CS-WebUI, no window or browser is opened, and <c>Run</c> starts no window toolkit loop: each window creates its surface, writes <c>RAX_APPLICATION_URL=&lt;url&gt;</c> to standard output, and
/// keeps serving until a line is read from standard input, shutdown is requested or the process ends; then
/// <see cref="RaxWindow{TViewModel}.WaitForCloseAsync"/> returns. A line ends every Window serving when it is read; a
/// Window opened after it serves until the next line. The surface admits one browser, a guarded Window
/// opens unguarded (event 1053) and platform services, including
/// <see cref="DesktopPlatformServices.PresentAsync(IRaxWindow, RunicArtifex.Platform.DesktopActivationContext?, CancellationToken)"/>,
/// report <c>OwnerUnavailable</c>. This switch takes precedence
/// over <c>RAX_APPLICATION_CLOSE_AFTER_OPEN</c>. <see cref="RaxWindowHostExtensions.ValidateWindow{TWindow}"/>
/// makes the same decision: it skips the findings of <see cref="DesktopHost.Validate"/> about what this machine lacks
/// to present a window, such as <c>graphical-session-missing</c>, because no presentation opens, and still reports
/// configuration errors such as <c>window-option-invalid</c>.
/// When the <c>RAX_APPLICATION_CLOSE_AFTER_OPEN</c> environment variable is <c>1</c>, every window opened through
/// this host is closed as soon as it has opened (and, with <see cref="DesktopHostOptions.WaitForConnection"/>, its
/// bridge has connected). Before closing, a warning is written to standard error (and logged as event 2002 when an
/// <c>ILoggerFactory</c> is registered) and <c>RAX_APPLICATION_OPENED=&lt;presentation&gt;</c>, such as
/// <c>Embedded</c> or <c>Chrome</c>, is written to standard output. It is an automation switch for applications
/// shaped like the <c>rax-app</c> template, which exit when their one window's
/// <see cref="RaxWindow{TViewModel}.WaitForCloseAsync"/> returns; other applications may keep running or reopen windows.
/// When <c>dotnet rax dev</c> runs without a development server, it sets <c>RAX_APPLICATION_DEVELOPMENT_ASSETS</c> to
/// the frontend output directory. In a <c>Development</c> environment, and when <see cref="SurfaceOptions"/> is not
/// set, every window serves that directory before its content root and reloads when the directory changes.
/// </remarks>
public sealed class RaxDesktopHost : IRaxWindowHost
{
    /// <summary>
    /// The window options <see cref="WindowOptions"/> starts from: the embedded WebView, falling back to an installed
    /// browser (<see cref="DesktopPresentationPolicy.EmbeddedThenBrowser"/>).
    /// </summary>
    public static DesktopWindowOptions DefaultWindowOptions { get; } = new()
    {
        Browser = BrowserKind.Embedded,
        PresentationPolicy = DesktopPresentationPolicy.EmbeddedThenBrowser,
    };

    /// <summary>Creates a host that opens Windows from <paramref name="services"/> on <paramref name="desktop"/>.</summary>
    /// <remarks>
    /// <see cref="Run(IServiceProvider, DesktopHostOptions, RaxDesktopHostOptions, Func{RaxDesktopHost, Task{int}})"/>
    /// creates the host for you. Use this constructor inside
    /// <see cref="DesktopEventLoop.Run(DesktopHostOptions, Func{DesktopHost, Task{int}})"/> or with a
    /// <see cref="DesktopHost"/> you started yourself, for example for a second host on the same Desktop host.
    /// </remarks>
    public RaxDesktopHost(IServiceProvider services, DesktopHost desktop)
        : this(services, desktop, DefaultOptions)
    {
    }

    /// <summary>
    /// Creates a host that opens Windows from <paramref name="services"/> on <paramref name="desktop"/> with
    /// <paramref name="options"/>.
    /// </summary>
    /// <param name="services">The application's service provider.</param>
    /// <param name="desktop">The Desktop host that presents the windows.</param>
    /// <param name="options">The window, surface, resource and placement options of this host's Windows.</param>
    /// <inheritdoc cref="RaxDesktopHost(IServiceProvider, DesktopHost)" path="/remarks"/>
    /// <exception cref="ArgumentException">
    /// <see cref="RaxDesktopHostOptions.Guest"/> is set: only
    /// <see cref="Run(IServiceProvider, DesktopHostOptions, RaxDesktopHostOptions, Func{RaxDesktopHost, Task{int}})"/>
    /// starts hosted mode.
    /// </exception>
    public RaxDesktopHost(IServiceProvider services, DesktopHost desktop, RaxDesktopHostOptions options)
        : this(services, desktop, options, startsGuest: false)
    {
    }

    private RaxDesktopHost(IServiceProvider services, DesktopHost desktop, RaxDesktopHostOptions options, bool startsGuest)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(desktop);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.WindowOptions);
        // D079.25: a variable of a former name that is set is reported once, as an error, and the host starts anyway.
        RenamedEnvironmentReport.ReportOnce(services.GetService<ILoggerFactory>());
        Services = services;
        Desktop = desktop;
        WindowOptions = options.WindowOptions;
        SurfaceOptions = options.SurfaceOptions;
        Resources = options.Resources;
        Placement = options.Placement;
        _includeFailureDetail = options.IncludeFailureDetail;
        _flowCultureFromLocale = options.FlowCultureFromLocale;
        _contentSecurityPolicy = options.ContentSecurityPolicy;
        _assets = options.Assets;
        // The range of WindowContentSessionOptions.MaximumInputBytes, checked before a Window opens.
        if (options.MaximumInputBytes is < 1_024 or > 67_108_864)
            throw new ArgumentOutOfRangeException(nameof(options), options.MaximumInputBytes,
                "MaximumInputBytes must be between 1 024 and 67 108 864 bytes.");
        _maximumInputBytes = options.MaximumInputBytes;
        if (options.MaximumUploadBytes is < 1_024)
            throw new ArgumentOutOfRangeException(nameof(options), options.MaximumUploadBytes, "MaximumUploadBytes must be at least 1 024 bytes.");
        _maximumUploadBytes = options.MaximumUploadBytes;
        if (options.MaximumPendingUploadBytes is < 1_024)
            throw new ArgumentOutOfRangeException(nameof(options), options.MaximumPendingUploadBytes,
                "MaximumPendingUploadBytes must be at least 1 024 bytes.");
        _maximumPendingUploadBytes = options.MaximumPendingUploadBytes;
        if (options.MaximumPendingUploads is < 1)
            throw new ArgumentOutOfRangeException(nameof(options), options.MaximumPendingUploads, "MaximumPendingUploads must be at least 1.");
        _maximumPendingUploads = options.MaximumPendingUploads;
        _closeDrain = options.CloseDrain;
        if (options.Guest is not null && !startsGuest)
            throw new ArgumentException("Hosted mode starts with RaxDesktopHost.Run; RaxDesktopHostOptions.Guest is not supported here.", nameof(options));
        _guestOptions = options.Guest;
        _serveOnly = options.ServeOnly;
        // Serve-only services decide on first use (DesktopServeOnlyState). A hosted application runs on the host's
        // desktop, so its application services, such as power events, stay its own; its recent documents are
        // unavailable, as in serve-only mode (D055.8).
        DesktopServeOnlyState.RecordFor(services, options.ServeOnly && options.Guest is null, hosted: options.Guest is not null);
        // AddRaxHostedApplications resolves the host that runs with these services.
        var container = ContainerOf(services);
        lock (HostsGate)
        {
            Hosts.AddOrUpdate(services, this);
            if (container is not null && !ReferenceEquals(container, services)) Hosts.AddOrUpdate(container, this);
        }
    }

    private static readonly object HostsGate = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, RaxDesktopHost> Hosts = [];

    // The host created with these services, or with another provider of the same container, such as its root scope,
    // which resolves singletons. Only that host: an unknown provider finds none, also when other hosts run.
    internal static RaxDesktopHost? ForServices(IServiceProvider services)
    {
        lock (HostsGate)
        {
            if (Hosts.TryGetValue(services, out var host)) return host;
        }
        var container = ContainerOf(services);
        lock (HostsGate) return container is not null && Hosts.TryGetValue(container, out var host) ? host : null;
    }

    // The container's own identity: Microsoft.Extensions.DependencyInjection resolves IServiceScopeFactory to the root
    // scope from the provider and from each of its scopes.
    private static object? ContainerOf(IServiceProvider services)
    {
        try { return services.GetService(typeof(Microsoft.Extensions.DependencyInjection.IServiceScopeFactory)); }
        catch (ObjectDisposedException) { return null; }
    }

    private Hosting.RaxHostedApplications? _hostedApplications;

    // region/1: the regions this host's pages declare, which the guests' region windows show (RaxHostedRegion).
    internal Hosting.HostedRegionDirectory RegionDirectory { get; } = new();

    internal const string RegionHostSwitch = "RunicArtifex.Application.Views.Desktop.RegionHost";

    // Whether this host's pages can show guests' windows in their regions (region/1). An application whose pages declare
    // no regions can turn it off with the RaxDesktopRegionHost MSBuild property, and a trimmed or NativeAOT build then
    // drops the region host (sdk#1109). Every caller tests it first.
    [System.Diagnostics.CodeAnalysis.FeatureSwitchDefinition(RegionHostSwitch)]
    internal static bool IsRegionHostSupported => !AppContext.TryGetSwitch(RegionHostSwitch, out var enabled) || enabled;

    /// <summary>
    /// Starts other Runic Artifex applications as guests and shows their Windows in native windows of this host (the Runic Artifex host
    /// protocol, <c>rax-host/1</c>, in window mode).
    /// </summary>
    /// <remarks>
    /// The guests still running are stopped when <see cref="Desktop"/> shuts down and when
    /// <see cref="Run(IServiceProvider, DesktopHostOptions, RaxDesktopHostOptions, Func{RaxDesktopHost, Task{int}})"/>
    /// returns. A hosted or serve-only host cannot start guests. Experimental; see <c>docs/experimental.md</c>.
    /// </remarks>
    [System.Diagnostics.CodeAnalysis.Experimental("RAXDESK103", UrlFormat = RaxReleaseLinks.ExperimentalUrlFormat)]
    public IRaxHostedApplications HostedApplications
    {
        get
        {
            if (Volatile.Read(ref _hostedApplications) is { } applications) return applications;
            lock (HostsGate) return _hostedApplications ??= new Hosting.RaxHostedApplications(this);
        }
    }

    // Run returned: the guests this host started stop before the Desktop host is disposed.
    internal async Task StopHostedApplicationsAsync()
    {
        if (Volatile.Read(ref _hostedApplications) is { } applications) await applications.DisposeAsync().ConfigureAwait(false);
    }

    private readonly RaxGuestOptions? _guestOptions;
    private Hosting.HostedGuest? _guest;

    /// <summary>
    /// Whether this host runs in hosted mode (<see cref="RaxDesktopHostOptions.Guest"/>): another Runic Artifex application
    /// started it and shows its Windows in its own windows.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.Experimental("RAXDESK103", UrlFormat = RaxReleaseLinks.ExperimentalUrlFormat)]
    public bool IsHosted => _guestOptions is not null;

    /// <summary>
    /// The host channel in hosted mode, with the host's name and version; <see langword="null"/> when the application
    /// shows its own windows.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.Experimental("RAXDESK103", UrlFormat = RaxReleaseLinks.ExperimentalUrlFormat)]
    public RaxGuestSession? Guest => _guest?.Session;

    // region/1: the region of a Window that the host shows in one (the conformance runner's setTitle).
    internal Hosting.HostedRegion? HostedRegionOf(IRaxWindow window) => _guest?.RegionOf(window);

    // Hosted mode's launch contract and handshake, before the application's body runs.
    private async Task StartGuestAsync()
    {
        _guest = await _guestOptions!.StartGuestAsync(Desktop, GuestLogger, Services.GetService<IRaxApplicationLocale>())
            .ConfigureAwait(false);
    }

    private ILogger GuestLogger => (Services.GetService<ILoggerFactory>()?.CreateLogger("RunicArtifex.Application.Views.Desktop"))
        ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    // The host going away is the normal end of a hosted application (host-protocol.md, Host gone): a Window whose open it
    // ended, or a body cancelled through ShutdownRequested, does not make Run throw.
    private static bool EndedByHostGone(Exception error) => error switch
    {
        RaxWindowConfigurationException configuration => configuration.Diagnostics.Any(static diagnostic => diagnostic.Code == "hosted-host-gone"),
        OperationCanceledException => true,
        _ => false,
    };

    private readonly bool _serveOnly;

    /// <summary>
    /// Whether this host serves its Windows to a browser instead of showing them:
    /// <see cref="RaxDesktopHostOptions.ServeOnly"/>, or <c>RAX_APPLICATION_SERVE_ONLY=1</c>, read when a Window opens.
    /// </summary>
    /// <remarks>Hosted mode (<see cref="RaxDesktopHostOptions.Guest"/>) is not serve-only.</remarks>
    public bool ServeOnly => _guestOptions is null && (_serveOnly || ServeOnlyRequested);

    private readonly bool? _includeFailureDetail;
    private readonly bool? _flowCultureFromLocale;
    private readonly int? _maximumInputBytes;
    private readonly long? _maximumUploadBytes;
    private readonly long? _maximumPendingUploadBytes;
    private readonly int? _maximumPendingUploads;
    // RaxDesktopHostOptions.CloseDrain: the drain of the Windows whose options set none (sdk#900).
    private readonly RaxCloseDrain? _closeDrain;
    private readonly string? _contentSecurityPolicy;
    private readonly RunicArtifex.Assets.IAssetSource? _assets;

    // A Window's own choice of Bridge failure detail, or else the application's default.
    internal bool? IncludeFailureDetailFor(RaxWindowOptions options) => options.IncludeFailureDetail ?? _includeFailureDetail;

    private static readonly RaxDesktopHostOptions DefaultOptions = new();

    /// <inheritdoc />
    public IServiceProvider Services { get; }

    /// <summary>The Desktop host that presents the windows.</summary>
    public DesktopHost Desktop { get; }

    /// <summary>The Desktop options of every window: <see cref="RaxDesktopHostOptions.WindowOptions"/>.</summary>
    /// <remarks>
    /// <see cref="RaxWindowOptions.Width"/> and <see cref="RaxWindowOptions.Height"/> replace their width and
    /// height when set.
    /// </remarks>
    public DesktopWindowOptions WindowOptions { get; }

    /// <summary>The surface options of every window: <see cref="RaxDesktopHostOptions.SurfaceOptions"/>.</summary>
    public DesktopSurfaceOptions? SurfaceOptions { get; }

    /// <summary>Chooses the resources of each Window: <see cref="RaxDesktopHostOptions.Resources"/>.</summary>
    public Func<IRaxWindow, ContentHandler?>? Resources { get; }

    /// <summary>Chooses the saved placement each Window restores: <see cref="RaxDesktopHostOptions.Placement"/>.</summary>
    public Func<IRaxWindow, DesktopWindowPlacement?>? Placement { get; }

    private static readonly object ApplicationMenuGate = new();

    /// <summary>
    /// Runs the application's menu bar commands by command id, such as New or Settings…, when no key window's root
    /// ViewModel (<see cref="IRaxMenuCommandSource"/>) runs the id, until the returned object is disposed.
    /// </summary>
    /// <param name="commands">The commands by command id of <see cref="DesktopHost.MenuBar"/>.</param>
    /// <returns>Disposing it stops running the commands and releases their <c>CanExecuteChanged</c> subscriptions.</returns>
    /// <remarks>
    /// <para>
    /// The commands are application-wide: they become <see cref="DesktopHost.MenuCommands"/> of <see cref="Desktop"/>,
    /// which every host on that Desktop host shares. Each command's availability follows its
    /// <see cref="System.Windows.Input.ICommand.CanExecute"/> with a <see langword="null"/> parameter, and it runs on the
    /// thread pool: an application command has no ViewModel turn. A failure is logged (event 2004).
    /// </para>
    /// <code>
    /// return RaxDesktopHost.Run(provider, new DesktopHostOptions { MenuBar = menus }, async host =&gt;
    /// {
    ///     using var menu = host.UseApplicationMenu(new Dictionary&lt;string, ICommand&gt; { ["file.new"] = newWindowCommand });
    ///     await using var window = await host.OpenWindowAsync&lt;MainWindow&gt;();
    ///     await window.WaitForCloseAsync();
    ///     return 0;
    /// });
    /// </code>
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// <see cref="Desktop"/> already has application menu commands, from another call that is not disposed yet or set
    /// directly on <see cref="DesktopHost.MenuCommands"/>.
    /// </exception>
    public IDisposable UseApplicationMenu(IReadOnlyDictionary<string, System.Windows.Input.ICommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        var copy = new Dictionary<string, System.Windows.Input.ICommand>(commands, StringComparer.Ordinal);
        var logger = (Services.GetService<ILoggerFactory>()?.CreateLogger("RunicArtifex.Application.Views.Desktop"))
            ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        lock (ApplicationMenuGate)
        {
            if (Desktop.MenuCommands is not null)
            {
                throw new InvalidOperationException(
                    "The Desktop host already has application menu commands. Dispose the previous UseApplicationMenu result first.");
            }
            // Without a model context the commands resolve before this returns; nothing waits on the binding.
            var binding = MenuCommandBinding.Bind(new DesktopMenuBarSource(Desktop), id => copy.GetValueOrDefault(id), logger);
            Desktop.MenuCommands = binding;
            return new ApplicationMenu(Desktop, binding);
        }
    }

    private sealed class ApplicationMenu(DesktopHost desktop, MenuCommandBinding binding) : IDisposable
    {
        public void Dispose()
        {
            lock (ApplicationMenuGate)
            {
                if (ReferenceEquals(desktop.MenuCommands, binding)) desktop.MenuCommands = null;
            }
            binding.Dispose();
        }
    }

    /// <summary>Gets the Desktop surface that serves an open Window of this host, or <see langword="null"/> for another host.</summary>
    /// <param name="window">The open Window.</param>
    /// <remarks>
    /// The surface is the same in a native window, in a browser after a fallback and under
    /// <c>RAX_APPLICATION_SERVE_ONLY</c>. Its <see cref="DesktopSurface.ConnectionCount"/> and
    /// <see cref="DesktopSurface.SubscribeConnectionEvents"/> tell when the last
    /// browser tab of a served Window closed, and <see cref="DesktopSurface.Url"/> is its address. It is the
    /// <see cref="DesktopBridgeWindow{TViewModel}.Surface"/> of <see cref="IRaxWindow.Host"/>, without naming the
    /// ViewModel type.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The Window has not opened.</exception>
    public static DesktopSurface? GetSurface(IRaxWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return window.Host is IDesktopNativeOwnerSource source ? source.Surface : null;
    }

    /// <summary>Runs <paramref name="application"/> with the default <see cref="DesktopHostOptions"/>.</summary>
    /// <inheritdoc cref="Run(IServiceProvider, DesktopHostOptions, RaxDesktopHostOptions, Func{RaxDesktopHost, Task{int}})"/>
    public static int Run(IServiceProvider services, Func<RaxDesktopHost, Task<int>> application) =>
        Run(services, new DesktopHostOptions(), DefaultOptions, application);

    /// <summary>Runs <paramref name="application"/> with the default <see cref="RaxDesktopHostOptions"/>.</summary>
    /// <inheritdoc cref="Run(IServiceProvider, DesktopHostOptions, RaxDesktopHostOptions, Func{RaxDesktopHost, Task{int}})"/>
    public static int Run(IServiceProvider services, DesktopHostOptions options, Func<RaxDesktopHost, Task<int>> application) =>
        Run(services, options, DefaultOptions, application);

    /// <summary>
    /// Starts a Desktop host with <paramref name="options"/> and runs <paramref name="application"/> on the event
    /// loop this platform and backend need.
    /// </summary>
    /// <remarks>
    /// Call it from the process entry point before any <see langword="await"/> and return its result as the exit code;
    /// see <see cref="DesktopEventLoop.Run(DesktopHostOptions, Func{DesktopHost, Task{int}})"/>. Ctrl+C and SIGTERM close
    /// the open windows, so <see cref="RaxWindow{TViewModel}.WaitForCloseAsync"/> returns, and cancel
    /// <see cref="DesktopHost.ShutdownRequested"/>. A body that runs without a window, for example behind a status icon,
    /// sets <see cref="DesktopHostOptions.HandlesShutdownWithoutWindow"/> and ends when
    /// <c>host.Desktop.ShutdownRequested</c> is cancelled; without that option, a signal that arrives while no Window is
    /// open or served ends the process with its default action. Dispose <paramref name="services"/> after this method returns.
    /// When <see cref="DesktopHostOptions.LoggerFactory"/> is not set, the host logs through the
    /// <c>ILoggerFactory</c> registered in <paramref name="services"/>, if any, until this method returns; a host
    /// message after that, such as a browser profile that still cannot be deleted, goes to <c>Trace</c>.
    /// </remarks>
    /// <param name="services">The application's service provider.</param>
    /// <param name="options">The Desktop host options, for example <c>new DesktopHostOptions().WithGtk4()</c>.</param>
    /// <param name="hostOptions">The window, surface, resource and placement options of the host's Windows.</param>
    /// <param name="application">The application. Its result becomes the return value.</param>
    /// <returns>The value returned by <paramref name="application"/>.</returns>
    public static int Run(IServiceProvider services, DesktopHostOptions options, RaxDesktopHostOptions hostOptions,
        Func<RaxDesktopHost, Task<int>> application)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(hostOptions);
        ArgumentNullException.ThrowIfNull(hostOptions.WindowOptions);
        ArgumentNullException.ThrowIfNull(application);
        // The Desktop host logs shutdown, close confirmation, configuration and browser-launch messages through
        // the application's logging, as the Views in its windows do; it writes them to Trace only without one.
        // The factory is lent for the run: later messages go to Trace, since the caller then disposes services.
        var lent = options.LoggerFactory is null ? LentLoggerFactory.From(services.GetService<ILoggerFactory>()) : null;
        if (lent is not null) options = options with { LoggerFactory = lent };
        // A serve-only or hosted application shows no window, so the window toolkit's loop, and its display check, do
        // not run.
        var hosted = hostOptions.Guest is not null;
        var presentsWindows = !(hosted || hostOptions.ServeOnly || ServeOnlyRequested);
        try { return DesktopEventLoop.Run(options, desktop => RunAsync(services, desktop, hostOptions, application), presentsWindows); }
        finally { lent?.Return(); }
    }

    private static async Task<int> RunAsync(IServiceProvider services, DesktopHost desktop, RaxDesktopHostOptions hostOptions,
        Func<RaxDesktopHost, Task<int>> application)
    {
        var host = new RaxDesktopHost(services, desktop, hostOptions, startsGuest: true);
        if (host._guestOptions is null)
        {
            try { return await application(host).ConfigureAwait(false); }
            finally { await host.StopHostedApplicationsAsync().ConfigureAwait(false); }
        }
        // Hosted mode: the host's handshake first; a failure throws RaxHostedApplicationException without the body.
        await host.StartGuestAsync().ConfigureAwait(false);
        var guest = host._guest!;
        try { return await application(host).ConfigureAwait(false); }
        catch (Exception error) when (guest.IsHostGone && EndedByHostGone(error))
        {
            var errorType = error.GetType().Name;
            DesktopLog.HostedBodyEnded(host.GuestLogger, error, errorType);
            return 0;
        }
        finally { await guest.DisposeAsync().ConfigureAwait(false); }
    }

    /// <summary>
    /// Opens <typeparamref name="TWindow"/> as <see cref="RaxWindowHostExtensions.OpenWindowAsync{TWindow}"/> does,
    /// and asks the desktop to give the new window focus with <paramref name="activation"/>.
    /// </summary>
    /// <remarks>
    /// Open a Window for a launch with the launch's activation context, such as
    /// <see cref="ApplicationLaunch.PlatformContext"/> of a launch the running instance received. Wayland
    /// compositors such as KWin give a new window focus only with the activation token of the launch it answers;
    /// without it, the window opens behind the active one and only asks for attention. The window is presented with
    /// the context as soon as it is shown, as
    /// <see cref="DesktopPlatformServices.PresentAsync(DesktopNativeOwner, DesktopActivationContext?, CancellationToken)"/>
    /// does; the desktop decides whether to grant focus. Nothing is presented for a <see langword="null"/> context, a
    /// hidden window (<see cref="DesktopWindowOptions.Hidden"/>), a window served under
    /// <c>RAX_APPLICATION_SERVE_ONLY</c> or an installed browser after an embedded-window fallback. The activation
    /// follows the options, so a call with one argument still opens through
    /// <see cref="RaxWindowHostExtensions.OpenWindowAsync{TWindow}"/>.
    /// </remarks>
    /// <param name="options">The content and size; <see langword="null"/> opens <c>www/index.html</c> next to the application.</param>
    /// <param name="activation">The desktop's short-lived activation data. Use it once, promptly.</param>
    /// <param name="cancellationToken">Cancels opening. A cancelled open releases everything it created.</param>
    /// <returns>The open Window.</returns>
    /// <exception cref="RaxWindowConfigurationException">A check failed before anything opened.</exception>
    public async ValueTask<TWindow> OpenWindowAsync<TWindow>(RaxWindowOptions? options,
        DesktopActivationContext? activation, CancellationToken cancellationToken = default)
        where TWindow : class, IRaxWindow, new()
    {
        var window = await RaxWindowHostExtensions.OpenWindowAsync<TWindow>(this, options, cancellationToken)
            .ConfigureAwait(false);
        if (activation is not null && !WindowOptions.Hidden &&
            window.Host is IDesktopNativeOwnerSource { NativeOwnerOrNull: { IsAvailable: true } owner })
        {
            // A presentation request the desktop may refuse; the open Window stands either way, so the result,
            // such as a window the user already closed, is not an open failure.
            try { _ = await Present(owner, activation, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception error) when (error is not OutOfMemoryException) { }
        }
        return window;
    }

    // DesktopPlatformServices.PresentAsync; tests observe the request instead.
    internal Func<DesktopNativeOwner, DesktopActivationContext?, CancellationToken, ValueTask<PlatformResult<PlatformUnit>>> Present
    { get; init; } = DesktopPlatformServices.PresentAsync;

    IReadOnlyList<RaxWindowDiagnostic> IRaxWindowHost.Validate(RaxWindowOptions options)
    {
        var windowOptions = WindowOptionsFor(options);
        if (!ServeOnly && _guestOptions is null) return [.. Desktop.Validate(windowOptions).Diagnostics.Select(ToWindowDiagnostic)];
        // Validation makes the serve-only decision of OpenAsync (#238): a serve-only window has no presentation, so
        // what this machine lacks to present one does not apply. The configuration is still checked, since it fails
        // on every launch that presents a window. The preflight runs DesktopHost.Validate's checks without logging the
        // skipped findings as errors.
        try
        {
            var preflight = Desktop.GetPresentationPreflight(windowOptions);
            // A browser fallback that is missing only from this machine stands in for an installed one: with it, the
            // preferred presentation's findings, such as linux-embedded-backend-not-selected, would not be reported
            // either, and serve-only needs no browser.
            var presentation = preflight.Fallbacks.Any(static fallback =>
                fallback.Diagnostics.All(static diagnostic => PresentationEnvironmentCodes.Contains(diagnostic.Code)))
                ? []
                : preflight.Diagnostics;
            return [.. presentation.Concat(preflight.OptionDiagnostics)
                .Where(static diagnostic => !PresentationEnvironmentCodes.Contains(diagnostic.Code))
                .Select(ToWindowDiagnostic)];
        }
        catch (ArgumentException error)
        {
            // DesktopHost.Validate reports an invalid option with this code.
            return [new RaxWindowDiagnostic(InvalidOptionCode, error.Message, "Correct the DesktopWindowOptions value.")];
        }
    }

    private const string InvalidOptionCode = "window-option-invalid";

    // The Desktop codes for a presentation prerequisite this machine or process lacks: a runtime, a display, an
    // installed browser, the main thread. Everything else, such as an invalid option, an unsupported browser or a
    // missing provider reference, is the application's configuration.
    // A HashSet rather than a FrozenSet: no other code in a Desktop application needs System.Collections.Frozen's set
    // types, which add about 25 KB to a NativeAOT executable, for a lookup that runs once per validation.
    private static readonly HashSet<string> PresentationEnvironmentCodes = new(StringComparer.Ordinal)
    {
        "browser-not-found",
        "custom-window-host-unavailable",
        "embedded-platform-unsupported",
        "event-loop-unavailable",
        "graphical-session-missing",
        "gtk4-display-unavailable",
        "gtk4-runtime-missing",
        "linux-embedded-backend-conflict",
        "macos-main-thread-required",
        "presentation-unavailable",
        "webkit-runtime-missing",
        "webkitgtk-runtime-missing",
        "webkitgtk6-runtime-missing",
        "webview2-loader-unavailable",
        "webview2-runtime-missing",
    };

    async ValueTask<IBridgeWindow> IRaxWindowHost.OpenAsync<TViewModel>(RaxWindowOpening<TViewModel> opening,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(opening);
        var scope = opening.Scope;
        DesktopSurface? surface = null;
        DesktopBridgeTransport? transport = null;
        WindowContentSession? content = null;
        IDisposable? connectionBinding = null;
        DesktopBridgeWindow<TViewModel>? owner = null;
        DevelopmentAssets.Window? development = null;
        // A hosted application never opens a window after its host went away (host-protocol.md, Host gone), also when
        // Run has returned meanwhile.
        if (_guest is { IsHostGone: true }) throw Hosting.HostedGuest.HostGone();
        try
        {
            var viewModel = opening.ViewModel;
            var loggerFactory = scope.ServiceProvider.GetService<ILoggerFactory>();
            var contentRoot = opening.Options.ResolveContentRoot();
            // dotnet rax dev without a development server: the frontend output directory, live (DevelopmentAssets).
            if (DevelopmentAssets.IsSupported && DevelopmentAssets.ResolveDirectory(ReadEnvironment, SurfaceOptions is not null) is { } live)
                development = _developmentAssets.Open(live, opening.Options.StartPage, contentRoot,
                    (loggerFactory?.CreateLogger("RunicArtifex.Application.Views.Desktop"))
                    ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            // Then RaxDesktopHostOptions.Assets or the build's embedded frontend, unless the Window names a content root.
            var archive = SurfaceOptions is null && development is null && opening.Options.ContentRoot is null
                ? _assets ?? FrontendArchive.FromBuild
                : null;
            var surfaceOptions = SurfaceOptions ?? new DesktopSurfaceOptions
            {
                Content = development?.Content
                    ?? (archive is not null ? FrontendArchive.CreateContent(archive, opening.Options.StartPage) : null)
                    ?? new DesktopContent.Directory(contentRoot, opening.Options.StartPage),
            };
            if (Resources is { } chooseResources && chooseResources(opening.Window) is { } resources)
                surfaceOptions = surfaceOptions with { Resources = resources };
            // dotnet rax dev with a development server: what www/ and the resources do not serve, such as a URL the
            // page builds relative to its document, comes from the server (DevelopmentServerForwarding, #1085, #1086). Not
            // for the embedded frontend archive, which dev's development server never writes.
            if (DevelopmentServerForwarding.IsSupported && SurfaceOptions is null && development is null && archive is null &&
                DevelopmentServer is { } forwarding)
            {
                surfaceOptions = surfaceOptions with
                {
                    Resources = DevelopmentServerContent.ForWindow(forwarding, surfaceOptions.Resources),
                };
                if (Desktop.ListenerResources is null)
                    Desktop.ListenerResources = DevelopmentServerContent.ForListener(forwarding);
            }
            if (surfaceOptions.ContentSecurityPolicy is null && _contentSecurityPolicy is not null)
                surfaceOptions = surfaceOptions with { ContentSecurityPolicy = _contentSecurityPolicy };
            // dotnet rax dev --browser serves the Window's pages through its own loopback address (#1187, D077.14).
            if (ServeOnly && _guestOptions is null && ServedThrough(Environment.GetEnvironmentVariable(ServeOriginEnvironmentVariable)) is { } servedThrough)
                surfaceOptions = surfaceOptions with { ServedThrough = servedThrough };
            surface = await Desktop.CreateSurfaceAsync(surfaceOptions, cancellationToken).ConfigureAwait(false);
            development?.Attach(surface);
            transport = new DesktopBridgeTransport(surface, loggerFactory?.CreateLogger(DesktopBridgeTransport.LogCategory));
            content = new WindowContentSession(transport, new WindowContentSessionOptions
            {
                ViewLocator = scope.ServiceProvider.GetService<IRaxViewLocator>(),
                RootModel = viewModel,
                ModelContext = scope.ServiceProvider.GetService<IRaxModelContext>(),
                LoggerFactory = loggerFactory,
                IncludeFailureDetail = IncludeFailureDetailFor(opening.Options),
                Validation = scope.ServiceProvider.GetService<RaxValidationOptions>(),
                FlowCultureFromLocale = opening.Options.FlowCultureFromLocale ?? _flowCultureFromLocale ?? false,
                MaximumInputBytes = opening.Options.MaximumInputBytes ?? _maximumInputBytes,
                MaximumUploadBytes = opening.Options.MaximumUploadBytes ?? _maximumUploadBytes,
                MaximumPendingUploadBytes = opening.Options.MaximumPendingUploadBytes ?? _maximumPendingUploadBytes,
                MaximumPendingUploads = opening.Options.MaximumPendingUploads ?? _maximumPendingUploads,
            });
            // The reserved route of an in-page menu bar, served before the page loads. The transport reports closed
            // connections to the window's dispatcher, which releases their mounts and menu bar watches.
            var menuSource = new DesktopMenuBarSource(Desktop);
            var menuRoutes = new MenuBarPageRoutes(menuSource, transport,
                (loggerFactory?.CreateLogger("RunicArtifex.Application.Views.Desktop"))
                ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            IDisposable connections = menuRoutes;
            // appearance/1: the window's appearance follows the desktop's settings while it is open, when only this
            // computer can reach its pages (DesktopWindowLocality): a serve-only window or a host on every interface may
            // be shown on another machine, which must not learn this desktop's accessibility settings.
            // In hosted mode the window shows on the host's desktop, so its pages show the host's appearance instead
            // (host-protocol.md, Appearance and locale).
            if (_guest is { } hostedGuest)
                connections = new Bindings(connections, hostedGuest.FollowAppearance(content));
            else if (DesktopWindowLocality.IsLocal(Desktop, surface, ServeOnly))
                connections = new Bindings(connections, AppearanceFeed.Add(content, loggerFactory?.CreateLogger("RunicArtifex.Application.Views.Desktop")));
            // The window releases its live development content when it closes, with its connection events.
            connectionBinding = development is null ? connections : new Bindings(connections, development);
            development = null;
            owner = new DesktopBridgeWindow<TViewModel>(scope, surface, transport, content, connectionBinding, viewModel);
            var attachment = opening.AttachBridge(transport, content);
            try { owner.Attach(attachment); }
            catch { attachment.Dispose(); throw; }
            // The pages the surface serves itself, such as Resource Not Available, are in the window's language.
            var pageSurface = surface;
            var pageContent = content;
            pageSurface.PageLanguage = pageContent.Locale;
            pageContent.LocaleChanged += (_, _) => pageSurface.PageLanguage = pageContent.Locale;
            if (_guestOptions is not null)
            {
                await OpenHostedAsync(opening, owner, surface, content, cancellationToken).ConfigureAwait(false);
                return owner;
            }
            if (ServeOnly)
            {
                // Without a presentation, nothing can keep a window open (D018.10), as on CS-WebUI.
                if (opening.CloseGuard is not null) opening.ReportCloseGuardUnavailable("serve-only mode");
                opening.ReportOwnerIgnored("serve-only mode shows no window");
                // sdk#1190: serving ends (a line on standard input) as the Window's close; with a drain the surface keeps
                // serving, its pages connected, until the Window's work has drained.
                var serveOnlyDrain = CloseDrainFor(opening.Options);
                owner.ServeUntil(serveOnlyDrain.KeepWindow ? DrainWhenServingEndsAsync(opening.Window, owner, serveOnlyDrain) : ServeOnlyStopped());
                // region/1: a browser host's pages show guests' windows in their regions too (host-protocol.md, Browser
                // hosts), until the Window closes.
                var servedTransport = transport;
                if (IsRegionHostSupported)
                    _ = Hosting.DesktopHostedRegionPage.FollowServed(RegionDirectory, BridgeDispatcher.For(transport).HostedRegions, opening.Window,
                        surface.Url, servedTransport.ConnectionOrigin, owner.CloseStarted);
                // A concatenation, not a format: TextWriter's formatting reads the current culture, which loads ICU
                // (S1; native-server.yml checks that serve-only startup does without it).
                // One write, so another window's lines cannot come between the URL line older parsers read and the
                // window line that names the Window type (README, "Automation").
                Console.Out.Write(ServeOnlyAnnouncement.Lines(surface.Url.ToString(), opening.Window.GetType()));
                Console.Out.Flush();
                return owner;
            }
            var windowOptions = GuardedWindowOptions(opening, WindowOptionsFor(opening.Options, content.Locale));
            var drain = CloseDrainFor(opening.Options);
            if (drain.KeepWindow) windowOptions = DrainingWindowOptions(opening.Window, owner, drain, windowOptions);
            if (Placement is { } choosePlacement && choosePlacement(opening.Window) is { } placement)
                windowOptions = windowOptions with { Placement = placement };
            windowOptions = OwnedWindowOptions(opening, windowOptions);
            var presentation = await surface.OpenWindowAsync(windowOptions, cancellationToken).ConfigureAwait(false);
            // A browser fallback opens without close confirmation; Desktop reports
            // close-confirmation-unavailable for the options, and this names the Window.
            var confirmsClose = windowOptions.ConfirmCloseAsync is not null &&
                presentation.Capabilities.HasFlag(DesktopWindowCapabilities.CloseConfirmation);
            if (opening.CloseGuard is not null && windowOptions.ConfirmCloseAsync is not null && !confirmsClose)
                opening.ReportCloseGuardUnavailable("the browser fallback");
            // A presentation that cannot refuse a close cannot stay open while the Window drains (sdk#900).
            if (drain.KeepWindow && !presentation.DrainsVisibly)
                opening.ReportCloseDrainUnavailable(presentation.Browser == BrowserKind.Embedded
                    ? "the configured embedded-window host"
                    : presentation.IsFallback ? "the browser fallback" : $"the {presentation.Browser} browser");
            // RaxWindow.RequestCloseAsync joins the decision of the native close button, which also starts the drain.
            if (confirmsClose || presentation.DrainsVisibly) opening.UseCloseRequest(presentation.RequestCloseAsync);
            owner.SetPresentation(presentation);
            // region/1: the regions the Window's page declares (hosted-regions/1) can show guests' windows.
            var regionTransport = transport;
            if (IsRegionHostSupported)
                _ = Hosting.DesktopHostedRegionPage.Follow(RegionDirectory, BridgeDispatcher.For(transport).HostedRegions, opening.Window,
                    presentation, surface.Url, regionTransport.ConnectionOrigin);
            FollowLocaleDirection(content, presentation, (loggerFactory?.CreateLogger("RunicArtifex.Application.Views.Desktop"))
                ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            // A native close (the user, the window manager) starts the Window's close: it leaves IRaxWindowService.Windows.
            var closingWindow = opening.Window;
            presentation.Closed += (_, _) => closingWindow.MarkClosing();
            // IRaxWindowPresentation of the Window's scope follows this window from now on.
            var nativeOwner = (IDesktopNativeOwnerSource)owner;
            opening.UsePresentation(new DesktopWindowPresentation(presentation, () => nativeOwner.NativeOwnerOrNull) { Present = Present });
            MenuCommandBinding? menu = null;
            if (MenuCommandBinding.Binds(viewModel))
            {
                var menuLogger = (loggerFactory?.CreateLogger("RunicArtifex.Application.Views.Desktop"))
                    ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
                menu = await MenuCommandBinding.BindViewModelAsync(menuSource, content.ModelContext, viewModel, menuLogger, content)
                    .ConfigureAwait(false);
                if (!owner.SetMenuCommands(menu)) menu = null;
            }
            menuRoutes.Attach(new DesktopMenuBarPageWindow(presentation, WindowOptions.MenuBarPresentation, menu), menu);
            await CloseAfterOpenIfRequestedAsync(presentation, loggerFactory).ConfigureAwait(false);
            return owner;
        }
        catch (Exception error)
        {
            if (owner is not null) await owner.DisposeAsync().ConfigureAwait(false);
            else
            {
                connectionBinding?.Dispose();
                development?.Dispose();
                content?.Dispose();
                transport?.Dispose();
                if (surface is not null) await surface.DisposeAsync().ConfigureAwait(false);
                await scope.DisposeAsync().ConfigureAwait(false);
            }
            // One configuration exception on every host; the Desktop one stays as the inner exception.
            if (error is DesktopConfigurationException configuration)
                throw new RaxWindowConfigurationException([.. configuration.Diagnostics.Select(ToWindowDiagnostic)], configuration);
            throw;
        }
    }

    // Hosted mode (host-protocol.md, Windows): the host opens a window of its own that loads the surface through a
    // one-time launch address; the Window's presentation and close go through the host channel.
    private async Task OpenHostedAsync<TViewModel>(RaxWindowOpening<TViewModel> opening, DesktopBridgeWindow<TViewModel> owner,
        DesktopSurface surface, WindowContentSession content, CancellationToken cancellationToken) where TViewModel : class
    {
        var guest = _guest ?? throw new InvalidOperationException("Hosted mode has not started; it starts with RaxDesktopHost.Run.");
        var windowOptions = WindowOptionsFor(opening.Options, content.Locale);
        string? ownerId = null;
        if (opening.Options.Owner is { } ownerWindow)
        {
            ownerId = guest.WindowId(ownerWindow);
            if (ownerId is null) opening.ReportOwnerIgnored("the owner is not an open hosted window of this application");
        }
        var window = opening.Window;
        var launch = surface.BeginHostedLaunch(out var connection);
        var request = new Hosting.HostedWindowRequest(
            ServeOnlyAnnouncement.WindowTypeName(window.GetType()), launch,
            windowOptions.Width, windowOptions.Height, windowOptions.MinimumWidth, windowOptions.MinimumHeight, ownerId,
            Modal: ownerId is not null && opening.Options.Modality == RaxWindowModality.Window,
            GuardClose: opening.CloseGuard is not null,
            MediaCapture: windowOptions.AllowedPermissions.HasFlag(DesktopPermissionGrant.MediaCapture))
        {
            Locale = content.Locale,
            Drop = content.AcceptsFileDrops ? owner.DeliverHostedDrop : null,
            Surface = surface,
            Content = content,
        };
        // The host can close the window as soon as it answered window-open, before the Window finished opening here: the
        // close then waits until it has (IRaxWindow.CloseWhenOpen), as a result completed during the open does.
        // With a close drain (sdk#900) the Window drains first and reports window-closed after it; the host keeps its
        // window until then (host-protocol.md, close-request), and a shutdown waits for it up to ShutdownDrainTimeout.
        var drain = CloseDrainFor(opening.Options);
        var hosted = await guest.OpenWindowAsync(request, opening.CloseGuard, () =>
        {
            if (drain.KeepWindow)
            {
                window.MarkClosing();
                Desktop.TrackDrain(owner.DrainForCloseAsync(drain.Timeout, Desktop.DrainsEnded));
            }
            else ((IRaxWindow)window).CloseWhenOpen(TimeSpan.Zero);
            return Task.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);
        guest.Track(window, hosted);
        // RaxWindow.RequestCloseAsync with a close drain: the guard decides, as the host's close-request does, and the
        // Window drains; the request returns once the close was decided, and a request during the drain is ignored.
        if (drain.KeepWindow)
            opening.UseCloseRequest(async cancellationToken =>
            {
                if (!await hosted.DecideCloseAsync(force: false).WaitAsync(cancellationToken).ConfigureAwait(false))
                    return hosted.IsClosing || hosted.IsClosed;
                await hosted.CloseAsync().ConfigureAwait(false);
                return true;
            });
        // menus/1 and dialogs/1: the Window's menu bar, context menus, file dialogs and message boxes go to the host's
        // window; without the features they report OwnerUnavailable, as in serve-only mode.
        var menus = guest.InUse(Hosting.HostFeatures.Menus);
        var services = guest.InUse(Hosting.HostServices.Feature);
        owner.SetHosted(new Hosting.HostedWindowPlatformServices(hosted, menus, guest.InUse(Hosting.HostFeatures.Dialogs), services));
        var direction = FollowHostedDirection(content, hosted.Presentation!, request.Locale);
        if (menus)
        {
            var viewModel = opening.ViewModel;
            var commands = MenuCommandBinding.Binds(viewModel)
                ? await MenuCommandBinding.BindViewModelAsync(new DesktopMenuBarSource(Desktop), content.ModelContext, viewModel, GuestLogger, content)
                    .ConfigureAwait(false)
                : null;
            hosted.UseMenus(new Hosting.HostedWindowMenus(guest, hosted.Id, Desktop, commands, GuestLogger));
        }
        // window-closed follows the Window's close, however it starts; the presentation ends with it.
        _ = owner.WhenClosedAsync().ContinueWith(_ =>
        {
            direction?.Dispose();
            return hosted.OnClosedAsync();
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        opening.UsePresentation(hosted.Presentation!);
        // As a shown window does, the open waits for the page when the Desktop options say so; a region window's page
        // loads only when a region attaches, so its open does not wait (host-protocol.md, Presentation of a window). The
        // wait ends after the page's Connected event, so the open returns with the page counted and the event raised (#1383).
        if (Desktop.Options.WaitForConnection && hosted.Region is null)
            await WaitForPageAsync(connection, Desktop.Options.ConnectionTimeout, cancellationToken).ConfigureAwait(false);
    }

    // A hosted window's native direction (set-layout-direction): WindowOptions' direction when it fixes one, else the
    // direction of the Window's locale, which the host's window follows when it changes. The window-open request named
    // the locale the window opened with. Returns what stops following it, or null.
    private Unsubscribe? FollowHostedDirection(WindowContentSession content, Hosting.HostedWindowPresentation presentation, string? openedLocale)
    {
        if (WindowOptions.LayoutDirection != DesktopLayoutDirection.Default)
        {
            _ = SendAsync(WindowOptions.LayoutDirection);
            return null;
        }
        var gate = new SemaphoreSlim(1, 1);
        var sent = openedLocale is { } opened ? RunicArtifex.Desktop.Internal.WindowLocaleDirection.Of(opened) : DesktopLayoutDirection.Default;
        void OnLocaleChanged(object? sender, EventArgs args) => _ = ApplyAsync();
        async Task ApplyAsync()
        {
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                // Each change sends the direction of the locale it finds, so the window ends with the last locale's.
                var direction = content.Locale is { } locale ? RunicArtifex.Desktop.Internal.WindowLocaleDirection.Of(locale) : DesktopLayoutDirection.Default;
                if (direction == sent) return;
                sent = direction;
                await SendAsync(direction).ConfigureAwait(false);
            }
            finally { gate.Release(); }
        }
        async Task SendAsync(DesktopLayoutDirection direction)
        {
            var result = await presentation.SetLayoutDirectionAsync(direction).ConfigureAwait(false);
            if (result is PlatformResult<PlatformUnit>.Failed failed) DesktopLog.LayoutDirectionFailed(GuestLogger, null, failed.Code.ToString());
        }
        content.LocaleChanged += OnLocaleChanged;
        // A change between window-open and now.
        _ = ApplyAsync();
        return new Unsubscribe(() => content.LocaleChanged -= OnLocaleChanged);
    }

    private sealed class Unsubscribe(Action unsubscribe) : IDisposable
    {
        public void Dispose() => unsubscribe();
    }

    private static async Task WaitForPageAsync(Task connection, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try { await connection.WaitAsync(timeout, cancellationToken).ConfigureAwait(false); }
        catch (TimeoutException error)
        {
            throw new RaxWindowConfigurationException([new RaxWindowDiagnostic("hosted-window-not-connected",
                "The host opened the window, but its page did not connect to the surface before the connection timeout.",
                "Check the host's window and its web view; DesktopHostOptions.ConnectionTimeout sets the wait.")], error);
        }
    }

    private readonly DevelopmentAssets _developmentAssets = new();

    // appearance/1: the application's IDesktopSettings when it registered one (AddRaxPlatformServices), or the
    // platform's own, which the feed creates while a window is open and disposes after the last closed.
    private DesktopAppearanceFeed? _appearanceFeed;
    internal DesktopAppearanceFeed AppearanceFeed
    {
        get
        {
            if (Volatile.Read(ref _appearanceFeed) is { } feed) return feed;
            var created = new DesktopAppearanceFeed(Services.GetService<RunicArtifex.Platform.IDesktopSettings>());
            return Interlocked.CompareExchange(ref _appearanceFeed, created, null) ?? created;
        }
    }

    // The process environment; tests replace it.
    internal Func<string, string?> ReadEnvironment { get; init; } = Environment.GetEnvironmentVariable;

    // dotnet rax dev's development server, read once from ReadEnvironment (DevelopmentServerForwarding).
    private Lazy<DevelopmentServerForwarding?>? _developmentServer;
    internal DevelopmentServerForwarding? DevelopmentServer => LazyInitializer.EnsureInitialized(ref _developmentServer,
        () => new Lazy<DevelopmentServerForwarding?>(() => DevelopmentServerForwarding.Resolve(ReadEnvironment))).Value;

    private sealed class Bindings(IDisposable first, IDisposable second) : IDisposable
    {
        public void Dispose()
        {
            try { first.Dispose(); }
            finally { second.Dispose(); }
        }
    }

    private DesktopWindowOptions WindowOptionsFor(RaxWindowOptions options, string? locale = null)
    {
        var windowOptions = WindowOptions with
        {
            Width = options.Width ?? WindowOptions.Width,
            Height = options.Height ?? WindowOptions.Height,
        };
        // The window's locale (IRaxWindowLocale) gives an embedded window its native direction and the web view's
        // language, unless WindowOptions sets them. macOS takes both from the application bundle. WebView2 requires one
        // language for the windows of a shared profile, so a configured ProfilePath keeps the platform's language.
        if (locale is null || windowOptions.Browser != BrowserKind.Embedded || OperatingSystem.IsMacOS()) return windowOptions;
        if (windowOptions.LayoutDirection == DesktopLayoutDirection.Default)
            windowOptions = windowOptions with { LayoutDirection = RunicArtifex.Desktop.Internal.WindowLocaleDirection.Of(locale) };
        if (windowOptions.Language is null && windowOptions.ProfilePath is null)
            windowOptions = windowOptions with { Language = locale };
        return windowOptions;
    }

    // A later change of the window's locale changes the native direction of the open window too, unless WindowOptions
    // fixed it; a null locale returns it to the platform's. The web view's language stays: WebView2 and WebKitGTK take it
    // when the web view is created.
    private void FollowLocaleDirection(WindowContentSession content, DesktopWindow presentation, ILogger logger)
    {
        if (WindowOptions.LayoutDirection != DesktopLayoutDirection.Default) return;
        _ = DesktopWindowLocaleFollow.FollowDirection(content, presentation, logger);
    }

    // RaxWindowOptions.CloseDrain, else RaxDesktopHostOptions.CloseDrain (sdk#900).
    private RaxCloseDrain CloseDrainFor(RaxWindowOptions options) => options.CloseDrain ?? _closeDrain ?? RaxCloseDrain.None;

    // A Window with a close drain keeps its native window open after an approved close until its accepted work has
    // drained (DesktopWindowOptions.CloseDrainAsync): it leaves IRaxWindowService.Windows at once, and its page stays
    // attached while the window is visible. A drain the host's WindowOptions configure runs first, with admission open.
    private static DesktopWindowOptions DrainingWindowOptions<TViewModel>(RaxWindow<TViewModel> window, DesktopBridgeWindow<TViewModel> owner,
        RaxCloseDrain drain, DesktopWindowOptions options) where TViewModel : class
    {
        var configured = options.CloseDrainAsync;
        return options with
        {
            CloseDrainAsync = async (context, cancellationToken) =>
            {
                window.MarkClosing();
                if (configured is not null) await configured(context, cancellationToken).ConfigureAwait(false);
                await owner.DrainForCloseAsync(drain.Timeout, cancellationToken).ConfigureAwait(false);
            },
        };
    }

    // A guarded Window confirms user closes through ConfirmCloseAsync: first its own guard, then the one of
    // WindowOptions, if any. A presentation that cannot keep its window open, an explicitly selected browser or an
    // embedded-window host without close confirmation, opens unguarded with a warning instead of failing, so the
    // same Window opens on every host.
    private DesktopWindowOptions GuardedWindowOptions<TViewModel>(RaxWindowOpening<TViewModel> opening,
        DesktopWindowOptions options) where TViewModel : class
    {
        if (opening.CloseGuard is not { } guard) return options;
        if (options.ConfirmCloseAsync is { } configured)
            return options with
            {
                ConfirmCloseAsync = async cancellationToken =>
                    await guard(cancellationToken).ConfigureAwait(false) &&
                    await configured(cancellationToken).ConfigureAwait(false),
            };
        var guarded = options with { ConfirmCloseAsync = guard };
        try
        {
            var unsupported = Desktop.GetPresentationPreflight(guarded).OptionDiagnostics.Any(static diagnostic =>
                diagnostic is { Severity: DesktopDiagnosticSeverity.Error, Option: ConfirmCloseOption });
            if (!unsupported) return guarded;
        }
        // Invalid options fail when the window opens, with the same error.
        catch (ArgumentException) { return guarded; }
        opening.ReportCloseGuardUnavailable(options.Browser == BrowserKind.Embedded
            ? "the configured embedded-window host"
            : $"the {options.Browser} browser");
        return options;
    }

    // RaxWindowOptions.Owner and Modality: the owner's Desktop window, when it is an open embedded window of this host's
    // Desktop that can own windows. Otherwise the Window opens on its own (event 1180).
    private static DesktopWindowOptions OwnedWindowOptions<TViewModel>(RaxWindowOpening<TViewModel> opening, DesktopWindowOptions options)
        where TViewModel : class
    {
        if (opening.Options.Owner is not { } owner) return options;
        DesktopWindow? window = null;
        try { window = (owner.Host as IDesktopNativeOwnerSource)?.WindowOrNull; }
        catch (InvalidOperationException) { /* The owner has not opened. */ }
        var reason = window switch
        {
            null => "the owner is not an open Runic Artifex Desktop window",
            { IsOpen: false } => "the owner has closed",
            _ when !window.Capabilities.HasFlag(DesktopWindowCapabilities.Ownership) =>
                "the owner's presentation cannot own windows, such as an installed browser",
            _ => null,
        };
        if (reason is not null)
        {
            opening.ReportOwnerIgnored(reason);
            return options;
        }
        return options with
        {
            Owner = DesktopWindowOwner.FromWindow(window!),
            Modality = opening.Options.Modality == RaxWindowModality.Window ? DesktopWindowModality.Window : DesktopWindowModality.None,
        };
    }

    private const string ConfirmCloseOption = $"{nameof(DesktopWindowOptions)}.{nameof(DesktopWindowOptions.ConfirmCloseAsync)}";

    private static RaxWindowDiagnostic ToWindowDiagnostic(DesktopDiagnostic diagnostic) =>
        new(diagnostic.Code, diagnostic.Message, diagnostic.Remediation)
        {
            Severity = diagnostic.Severity switch
            {
                DesktopDiagnosticSeverity.Warning => RaxWindowDiagnosticSeverity.Warning,
                DesktopDiagnosticSeverity.Information => RaxWindowDiagnosticSeverity.Information,
                _ => RaxWindowDiagnosticSeverity.Error,
            },
            Option = diagnostic.Option,
        };

    internal const string ServeOnlyEnvironmentVariable = "RAX_APPLICATION_SERVE_ONLY";

    /// <summary>
    /// The loopback origin that serves a serve-only Window's pages to a browser, <c>http://127.0.0.1:&lt;port&gt;</c>, which
    /// <c>dotnet rax dev --browser</c> sets (#1187, D077.14): the surface admits it as one of its origins, and the
    /// page's Bridge connects to its port (DesktopSurfaceOptions.ServedThrough).
    /// </summary>
    internal const string ServeOriginEnvironmentVariable = "RAX_APPLICATION_SERVE_ORIGIN";

    // Only an http origin on localhost or one DNS label under .localhost (dotnet rax dev's per-session origin, D077.15),
    // with an explicit port and nothing after it; anything else is ignored, and the Window serves as without the variable.
    internal static Uri? ServedThrough(string? value)
    {
        if (string.IsNullOrEmpty(value) || !Uri.TryCreate(value, UriKind.Absolute, out var origin)) return null;
        var authority = origin.GetLeftPart(UriPartial.Authority);
        return origin.Scheme == Uri.UriSchemeHttp && IsLocalhostName(origin.Host) && !origin.IsDefaultPort && origin.UserInfo.Length == 0 &&
            (origin.AbsolutePath == "/" && origin.Query.Length == 0 && origin.Fragment.Length == 0) &&
            value.TrimEnd('/').Equals(authority, StringComparison.OrdinalIgnoreCase)
                ? new Uri(authority + "/")
                : null;
    }

    // localhost, or one DNS label (letters, digits, inner hyphens, at most 63) under .localhost, which browsers resolve to
    // the loopback interface themselves (RFC 6761).
    internal static bool IsLocalhostName(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)) return false;
        var label = host[..^".localhost".Length];
        if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-') return false;
        foreach (var c in label)
            if (!(c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-')) return false;
        return true;
    }

    internal static bool ServeOnlyRequested => Environment.GetEnvironmentVariable(ServeOnlyEnvironmentVariable) == "1";

    private static readonly object s_serveOnlyGate = new();
    // Completes when the next line is read; replaced by each line, so a Window that opens later waits for a new one.
    private static TaskCompletionSource? s_serveOnlyLine;
    // The standard input a reader thread reads until its end; null when none does.
    private static TextReader? s_serveOnlyInput;

    // CS-WebUI's serve-only contract: serving ends when a line is read from standard input or the process ends.
    // A termination signal only requests shutdown, so it ends serving too.
    private Task<Task> ServeOnlyStopped() =>
        Task.WhenAny(NextServeOnlyLine(), Task.Delay(Timeout.Infinite, Desktop.ShutdownRequested));

    // sdk#1190: a serve-only Window's close drain. Serving ends as without one; then the Window leaves
    // IRaxWindowService.Windows and drains with its pages still connected, and WaitForCloseAsync returns when it ended.
    // A termination signal ends serving through ShutdownRequested, which then also ends the drain: the host's shutdown
    // drains only its embedded windows.
    private async Task DrainWhenServingEndsAsync<TViewModel>(RaxWindow<TViewModel> window, DesktopBridgeWindow<TViewModel> owner,
        RaxCloseDrain drain) where TViewModel : class
    {
        // The task that ended serving: a line, or the shutdown token's cancelled delay, which is not awaited.
        _ = await ServeOnlyStopped().ConfigureAwait(false);
        if (owner.CloseStarted.IsCompleted) return;
        window.MarkClosing();
        await owner.DrainForCloseAsync(drain.Timeout, Desktop.ShutdownRequested).ConfigureAwait(false);
    }

    // One reader for the process: a line ends serving for every Window serving when it is read, and a Window opened
    // after it waits for the next line (#310). End of input (for example </dev/null) is not a stop request.
    internal static Task NextServeOnlyLine()
    {
        lock (s_serveOnlyGate)
        {
            var line = s_serveOnlyLine ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var input = Console.In;
            if (!ReferenceEquals(s_serveOnlyInput, input))
            {
                s_serveOnlyInput = input;
                new Thread(() => ReadServeOnlyInput(input)) { IsBackground = true, Name = "Runic Artifex serve-only input" }.Start();
            }
            return line.Task;
        }
    }

    private static void ReadServeOnlyInput(TextReader input)
    {
        while (input.ReadLine() is not null)
        {
            TaskCompletionSource? line;
            lock (s_serveOnlyGate) (line, s_serveOnlyLine) = (s_serveOnlyLine, null);
            line?.TrySetResult();
        }
        lock (s_serveOnlyGate)
            if (ReferenceEquals(s_serveOnlyInput, input)) s_serveOnlyInput = null;
    }

    internal const string CloseAfterOpenEnvironmentVariable = "RAX_APPLICATION_CLOSE_AFTER_OPEN";

    // An automation contract like RAX_APPLICATION_SERVE_ONLY: report the presentation that opened,
    // then close it so the application's own WaitForCloseAsync returns.
    // The variable is inherited by child processes, so an active switch is always announced on standard error
    // and, when the application registered an ILoggerFactory, logged as event 2002.
    private static async ValueTask CloseAfterOpenIfRequestedAsync(DesktopWindow presentation, ILoggerFactory? loggerFactory)
    {
        if (Environment.GetEnvironmentVariable(CloseAfterOpenEnvironmentVariable) != "1") return;
        Console.Error.WriteLine(
            $"warning: {CloseAfterOpenEnvironmentVariable}=1 is set; Runic Artifex is closing the Desktop window it just opened.");
        Console.Error.Flush();
        if (loggerFactory is not null)
            DesktopLog.CloseAfterOpen(loggerFactory.CreateLogger(DesktopBridgeTransport.LogCategory), CloseAfterOpenEnvironmentVariable);
        Console.Out.WriteLine($"RAX_APPLICATION_OPENED={presentation.Browser}");
        Console.Out.Flush();
        await presentation.CloseAsync().ConfigureAwait(false);
    }
}
