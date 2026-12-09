using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using RunicArtifex.Desktop.Internal;
using RunicArtifex.Platform;

namespace RunicArtifex.Desktop;

/// <summary>Owns listener resources and a set of isolated presentation surfaces.</summary>
public sealed class DesktopHost : IAsyncDisposable
{
    private readonly DesktopHostOptions _options;
    private readonly PresentationHostCore _core;
    private readonly ConcurrentDictionary<Guid, DesktopSurface> _surfaces = new();
    private readonly ILogger? _logger;
    // Not disposed: a late termination signal may still cancel it after the host is disposed.
    private readonly CancellationTokenSource _shutdown = new();
    // ShutdownStarting, and the end of the shutdown's drains (sdk#900); not disposed, as _shutdown.
    private readonly CancellationTokenSource _shutdownStarting = new();
    private readonly CancellationTokenSource _drainsEnded = new();
    // Drains that run without a DesktopWindow of this host, such as a hosted guest's Windows (TrackDrain).
    private readonly ConcurrentDictionary<Task, byte> _drains = new();
    private int _shutdownRequested;
    private int _signalQuitPending;
    private int _disposed;
    // The hosts alive in this process, in start order, which a quit from the platform asks.
    private static readonly Lock LiveGate = new();
    private static readonly List<DesktopHost> Live = [];

    private DesktopHost(DesktopHostOptions options)
    {
        ValidateOptions(options);
        _options = options;
        _core = CreateCore(options, options.Port);
        _logger = options.LoggerFactory?.CreateLogger(DesktopLog.Category);
        _menuBar = [.. options.MenuBar];
        _spellCheckingLanguages = [.. options.SpellCheckingLanguages];
        Monitors = CreateMonitors(options);
        // Only macOS reads these; the check also keeps the macOS backend out of a trimmed or AOT build for another OS.
        if (OperatingSystem.IsMacOS())
        {
            if (options.StandardMenuTitles is { } titles) Internal.MacOsWkWebViewHost.SetStandardMenuTitles(titles);
            if (_logger is not null) Internal.MacOsWkWebViewHost.SetMenuLogger(_logger);
            if (_menuBar.Count > 0) Internal.MacOsWkWebViewHost.RequestMenuBar(_menuBar);
            if (options.MacOS.OpenRecentMenu) Internal.MacOsWkWebViewHost.RequestOpenRecentMenu();
        }
        lock (LiveGate) Live.Add(this);
        if (OperatingSystem.IsMacOS()) MacOsApplication.HostsChanged();
    }

    internal static DesktopHost[] LiveHosts()
    {
        lock (LiveGate) return [.. Live];
    }

    internal DesktopHostOptions Options => _options;

    /// <summary>
    /// Occurs when the user asks to reopen the running application: on macOS by clicking its Dock icon or opening it
    /// again from Finder (<c>applicationShouldHandleReopen:hasVisibleWindows:</c>).
    /// </summary>
    /// <remarks>
    /// Raised on the thread pool while <see cref="DesktopEventLoop"/> runs. An application that keeps running without
    /// a window, for example after its last window closed, opens or shows its main window here when
    /// <see cref="DesktopReopenEventArgs.HasVisibleWindows"/> is <see langword="false"/>. AppKit then deminiaturizes a
    /// minimized window itself. Other platforms do not raise it; a second launch reaches the running instance as an open
    /// request instead. A handler that throws is logged as event 3020, <c>DesktopReopenHandlerFailed</c>; later handlers
    /// still run.
    /// </remarks>
    public event EventHandler<DesktopReopenEventArgs>? ReopenRequested;

    internal void RaiseReopenRequested(bool hasVisibleWindows)
    {
        if (Volatile.Read(ref _disposed) != 0 || ReopenRequested is not { } handlers) return;
        var args = new DesktopReopenEventArgs(hasVisibleWindows);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            foreach (EventHandler<DesktopReopenEventArgs> handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(this, args);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    if (_logger is { } logger) DesktopLog.ReopenHandlerFailed(logger, error, DesktopLog.ErrorType(error));
                    else System.Diagnostics.Trace.TraceError($"A DesktopHost.ReopenRequested handler failed with {error.GetType().FullName}.");
                }
            }
        });
    }

    /// <summary>
    /// Adds a document that the application opened or saved to the system's recent documents: on macOS the Open Recent
    /// menu (<see cref="MacOSDesktopOptions.OpenRecentMenu"/>) and the recent documents in the application's Dock menu.
    /// </summary>
    /// <param name="path">The document's fully qualified path.</param>
    /// <param name="cancellationToken">Cancels the queued native operation.</param>
    /// <returns>A task that completes when the document was noted.</returns>
    /// <remarks>
    /// <para>
    /// On macOS this calls <c>NSDocumentController.noteNewRecentDocumentURL:</c> on the main thread, which
    /// <see cref="DesktopEventLoop"/> serves: the most recent document comes first, a document noted again moves to the
    /// top, and the system keeps as many as the user chose in System Settings. Choosing one in Open Recent or the Dock
    /// delivers it as an open request (<c>IDesktopOpenRequests</c> of RunicArtifex.Platform.MacOS with
    /// <c>DesktopOpenOptions.IncludeFiles</c>), as opening it in the Finder does. Note a document after the user opened
    /// it and after Save As. AppKit keeps its own bookmark of the file, which needs access to it: in the App Sandbox,
    /// note the <c>LocalPath</c> of an open document lease (<c>IDocumentFileLease</c>). The sandbox grants no access to
    /// a document chosen in Runic Artifex's Open Recent: keep the lease's bookmark (<c>CreateBookmarkAsync</c>) with the path,
    /// and when the path arrives as an open request, reopen the document with
    /// <c>IDesktopFileBookmarks.OpenDocumentAsync</c>.
    /// </para>
    /// <para>
    /// Windows: <c>SHAddToRecentDocs</c>, which also fills the application's Jump List. Linux: the freedesktop.org
    /// <c>recently-used.xbel</c> that GTK and KDE read. A failure there is not reported; use
    /// <see cref="IDesktopRecentDocuments"/> (<c>DesktopPlatformServices.CreateRecentDocuments</c> of Runic Artifex Windows) for the result.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty, not fully qualified, or contains a NUL character.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The host is disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask AddRecentDocumentAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        ValidateDocumentPath(path, nameof(path));
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        return OperatingSystem.IsMacOS()
            ? MacOsWkWebViewHost.AddRecentDocumentAsync(path, cancellationToken)
            : IgnoreResultAsync(RecentDocuments.Shared.AddAsync(path, cancellationToken));
    }

    /// <summary>Empties the application's recent documents, as Clear Menu in Open Recent does.</summary>
    /// <param name="cancellationToken">Cancels the queued native operation.</param>
    /// <returns>A task that completes when the list is empty.</returns>
    /// <remarks>
    /// On macOS this calls <c>NSDocumentController.clearRecentDocuments:</c> on the main thread, which
    /// <see cref="DesktopEventLoop"/> serves. Windows: removes the application's Jump List destinations. Linux: removes the
    /// application from <c>recently-used.xbel</c>, and the documents only it had.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The host is disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask ClearRecentDocumentsAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        return OperatingSystem.IsMacOS()
            ? MacOsWkWebViewHost.ClearRecentDocumentsAsync(cancellationToken)
            : IgnoreResultAsync(RecentDocuments.Shared.ClearAsync(cancellationToken));
    }

    // Windows and Linux report a failure as a result (IDesktopRecentDocuments); these methods keep returning nothing.
    private static async ValueTask IgnoreResultAsync(ValueTask<PlatformResult<PlatformUnit>> request) => _ = await request.ConfigureAwait(false);

    // A document's path for the platform's document conventions: fully qualified, without NUL.
    internal static void ValidateDocumentPath(string path, string parameterName)
    {
        if (path.Length == 0) throw new ArgumentException("The document path is empty.", parameterName);
        if (path.Contains('\0')) throw new ArgumentException("The document path contains a NUL character.", parameterName);
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("The document path is not fully qualified.", parameterName);
    }

    private IReadOnlyList<DesktopMenu> _menuBar;
    private IDesktopMenuCommandTarget? _menuCommands;

    /// <summary>Gets the menus of the menu bar: <see cref="DesktopHostOptions.MenuBar"/>, or those of the last <see cref="SetMenuBar"/>.</summary>
    public IReadOnlyList<DesktopMenu> MenuBar => Volatile.Read(ref _menuBar);

    /// <summary>Occurs after <see cref="SetMenuBar"/> has replaced the menus, so command sources and pages that render the bar can follow them.</summary>
    public event EventHandler? MenuBarChanged;

    /// <summary>
    /// Replaces the application's menus in every window's menu bar, for example with titles in a new language after a
    /// locale change, or with new checked state. The standard menus stay.
    /// </summary>
    /// <param name="menus">The new menus; empty removes the application's menus.</param>
    /// <exception cref="ArgumentException">A menu or item is incomplete; see <see cref="DesktopHostOptions.MenuBar"/>.</exception>
    /// <remarks>
    /// Each window's bar changes on its UI thread as soon as it can; on macOS that is the main thread, which
    /// <see cref="DesktopEventLoop"/> runs.
    /// </remarks>
    public void SetMenuBar(IReadOnlyList<DesktopMenu> menus)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(menus);
        _ = DesktopMenuBar.Check(menus, DesktopMenuPlanner.CurrentPlatform, DesktopMenuBarPresentation.Native, nativeBar: true);
        IReadOnlyList<DesktopMenu> copy = [.. menus];
        Volatile.Write(ref _menuBar, copy);
        if (OperatingSystem.IsMacOS()) Internal.MacOsWkWebViewHost.RequestMenuBar(copy);
        MenuBarChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces the titles of the standard macOS menus and their items (<see cref="DesktopHostOptions.StandardMenuTitles"/>)
    /// while the application runs, for example in a new language after a locale change.
    /// </summary>
    /// <param name="titles">The new titles; <see langword="null"/> returns to the English ones.</param>
    /// <exception cref="ArgumentException">A title is invalid; see <see cref="DesktopStandardMenuTitles"/>.</exception>
    /// <remarks>
    /// The menus Runic Artifex added change on the main thread as soon as it can, which <see cref="DesktopEventLoop"/> runs; a
    /// window that opens later uses the new titles too. An application that builds its own main menu keeps its titles,
    /// and only the View menu's zoom items, which Runic Artifex adds to it, change. Windows and Linux show no standard menus:
    /// there the call only checks the titles.
    /// </remarks>
    public void SetStandardMenuTitles(DesktopStandardMenuTitles? titles)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        titles?.Validate();
        if (OperatingSystem.IsMacOS()) Internal.MacOsWkWebViewHost.RequestStandardMenuTitles(titles ?? Internal.MacOsMainMenu.English);
    }

    /// <summary>
    /// Gets or sets the target of the menu commands that no key window runs, such as New or Settings…, also while no
    /// window is open; <see langword="null"/>, the default, for none.
    /// </summary>
    public IDesktopMenuCommandTarget? MenuCommands
    {
        get => Volatile.Read(ref _menuCommands);
        set
        {
            Volatile.Write(ref _menuCommands, value);
            if (OperatingSystem.IsMacOS()) Internal.MacOsWkWebViewHost.SetApplicationMenuCommands(value);
        }
    }

    private IReadOnlyList<string> _spellCheckingLanguages;

    // DesktopHostOptions.DevToolsExtensions, for the windows' WebView2 environments.
    internal IReadOnlyList<string> DevToolsExtensions => _options.DevToolsExtensions;

    private int _colorScheme;

    /// <summary>
    /// Gets the application's light or dark appearance, from the last <see cref="SetColorSchemeAsync"/>;
    /// <see cref="DesktopColorScheme.NoPreference"/>, the default, follows the system.
    /// </summary>
    /// <remarks>A window with its own scheme (<see cref="DesktopWindow.ColorScheme"/>) shows that one instead.</remarks>
    public DesktopColorScheme ColorScheme => (DesktopColorScheme)Volatile.Read(ref _colorScheme);

    /// <summary>
    /// Switches the application between light and dark while it runs: every open embedded window without a scheme of its
    /// own, and the windows that open later without one, show <paramref name="colorScheme"/>.
    /// </summary>
    /// <param name="colorScheme">
    /// <see cref="DesktopColorScheme.Light"/> or <see cref="DesktopColorScheme.Dark"/>, or
    /// <see cref="DesktopColorScheme.NoPreference"/> to follow the system again.
    /// </param>
    /// <param name="cancellationToken">Cancels waiting for the windows' native threads.</param>
    /// <returns>A task that completes when every open window shows the scheme.</returns>
    /// <remarks>
    /// <para>
    /// A window shows its own <see cref="DesktopWindowOptions.ColorScheme"/>, or the one of its last
    /// <see cref="DesktopWindow.SetColorSchemeAsync"/>, when that is not <see cref="DesktopColorScheme.NoPreference"/>;
    /// otherwise it shows this one. The page's <c>prefers-color-scheme</c> and form controls follow, as does the window's
    /// frame: on Windows the WebView2 profile's preferred color scheme and the title bar's dark mode; on macOS
    /// <c>NSApp.appearance</c>, which menus, alerts and panels follow too, and each window's appearance; on Linux GTK's
    /// <c>gtk-application-prefer-dark-theme</c> setting, and the libadwaita style manager when the application has
    /// initialized libadwaita.
    /// </para>
    /// <para>
    /// What stays as it was: installed browsers follow their own theme, and on Linux a GTK theme without a dark variant,
    /// or a WebKitGTK that reads only the GTK theme's name, keeps its appearance. With
    /// <see cref="DesktopHostOptions.WindowHostFactory"/>, each window applies the scheme when its host implements
    /// <see cref="IDesktopColorSchemeWindowHost"/>, as the GTK 4 host does.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="colorScheme"/> is not a defined value.</exception>
    /// <exception cref="ObjectDisposedException">The host is disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async ValueTask SetColorSchemeAsync(DesktopColorScheme colorScheme, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (!Enum.IsDefined(colorScheme)) throw new ArgumentOutOfRangeException(nameof(colorScheme));
        cancellationToken.ThrowIfCancellationRequested();
        Volatile.Write(ref _colorScheme, (int)colorScheme);
        if (OperatingSystem.IsMacOS()) await Internal.MacOsWkWebViewHost.SetApplicationColorSchemeAsync(colorScheme, cancellationToken).ConfigureAwait(false);
        var surfaces = _surfaces.Values.ToArray();
        // The windows whose scheme is their own first; then the shared schemes, so the application's is applied last
        // and wins over any window's own, whatever order the windows come in.
        foreach (var surface in surfaces)
        {
            await surface.ApplyApplicationColorSchemeAsync(shared: false, cancellationToken).ConfigureAwait(false);
        }
        foreach (var surface in surfaces)
        {
            if (await surface.ApplyApplicationColorSchemeAsync(shared: true, cancellationToken).ConfigureAwait(false) is { } scope)
                SharedColorSchemeApplied(scope, colorScheme);
        }
    }

    // The last scheme applied to each shared scope (DesktopWindow.ColorSchemeScope): GTK's process, a WebView2 profile.
    private readonly Dictionary<string, DesktopColorScheme> _sharedColorSchemes = new(StringComparer.Ordinal);

    internal DesktopColorScheme SharedColorScheme(string scope)
    {
        lock (_sharedColorSchemes) return _sharedColorSchemes.GetValueOrDefault(scope);
    }

    // A scheme was applied to a shared scope: every open window that shares it shows it now.
    internal void SharedColorSchemeApplied(string scope, DesktopColorScheme colorScheme)
    {
        lock (_sharedColorSchemes) _sharedColorSchemes[scope] = colorScheme;
        foreach (var surface in _surfaces.Values.ToArray())
            if (surface.CurrentWindow is { ColorSchemeScope: var windowScope } window && windowScope == scope) window.ShowsColorScheme(colorScheme);
    }

    /// <summary>
    /// Gets the languages the embedded windows' spell checker checks: <see cref="DesktopHostOptions.SpellCheckingLanguages"/>,
    /// or those of the last <see cref="SetSpellCheckingLanguagesAsync"/>; empty for the user's languages.
    /// </summary>
    public IReadOnlyList<string> SpellCheckingLanguages => Volatile.Read(ref _spellCheckingLanguages);

    /// <summary>
    /// Changes the languages the spell checker checks, in every open window and in the windows that open later, for
    /// example when the language of the open document changes.
    /// </summary>
    /// <param name="languages">BCP 47 language tags, such as <c>de-CH</c> and <c>en</c>; empty for the user's languages.</param>
    /// <param name="cancellationToken">Cancels waiting for the windows' native threads.</param>
    /// <returns>A task that completes when every open window has applied the languages.</returns>
    /// <remarks>
    /// The platforms apply the languages as <see cref="DesktopHostOptions.SpellCheckingLanguages"/> describes: WebKitGTK
    /// and macOS check with them in every window of the process, and WebView2 ignores them. New and edited text is
    /// checked with them; text checked before may keep its marks until it is edited. With
    /// <see cref="DesktopHostOptions.WindowHostFactory"/>, each window applies them when its host implements
    /// <see cref="IDesktopSpellCheckingWindowHost"/>, as the GTK 4 host does.
    /// </remarks>
    /// <exception cref="ArgumentException">A language is not a BCP 47 language tag.</exception>
    /// <exception cref="ObjectDisposedException">The host is disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async ValueTask SetSpellCheckingLanguagesAsync(IReadOnlyList<string> languages, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var copy = CheckSpellCheckingLanguages(languages, nameof(languages));
        cancellationToken.ThrowIfCancellationRequested();
        Volatile.Write(ref _spellCheckingLanguages, copy);
        // A window that opens meanwhile reads the new languages, or applies them after it opened (WebUiWindow).
        foreach (var surface in _surfaces.Values.ToArray())
        {
            await surface.ApplySpellCheckingLanguagesAsync(copy, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static string[] CheckSpellCheckingLanguages(IReadOnlyList<string> languages, string parameter)
    {
        ArgumentNullException.ThrowIfNull(languages, parameter);
        string[] copy = [.. languages];
        foreach (var language in copy)
        {
            if (language is null || !DesktopSurface.IsLanguageTag(language))
            {
                throw new ArgumentException(
                    "SpellCheckingLanguages must hold BCP 47 language tags such as de-CH or en: letters and digits in subtags of 1 to 8, joined by hyphens.",
                    parameter);
            }
        }
        return copy;
    }

    /// <summary>Gets the desktop's monitors, in the units of this host's windows.</summary>
    /// <remarks>
    /// <para>
    /// The built-in hosts list them on Windows, macOS and with GTK 3; on macOS the main thread must run
    /// <see cref="DesktopEventLoop"/> (or the call must come from it), as for windows. With
    /// <see cref="DesktopHostOptions.WindowHostFactory"/> they come from <see cref="IDesktopWindowHostFactory.Monitors"/>,
    /// which reports <see cref="PlatformUnavailableReason.BackendUnavailable"/> unless the factory provides them, as the GTK 4
    /// factory does. A monitor's <see cref="DesktopMonitor.WorkArea"/> can be passed to <see cref="DesktopWindow.MoveAsync"/>
    /// as it is, and its <see cref="DesktopMonitor.Id"/> to <see cref="DesktopWindow.MoveToMonitorAsync"/> and
    /// <see cref="DesktopWindowOptions.MonitorId"/>.
    /// </para>
    /// </remarks>
    /// <example><code>
    /// await foreach (var monitors in host.Monitors.WatchAsync(cancellationToken))
    ///     if (monitors is PlatformResult&lt;ImmutableArray&lt;DesktopMonitor&gt;&gt;.Success { Value: var list }) Show(list);
    /// </code></example>
    public IDesktopMonitors Monitors { get; }

    private static IDesktopMonitors CreateMonitors(DesktopHostOptions options)
    {
        if (options.WindowHostFactory is { } factory) return factory.Monitors;
        if (OperatingSystem.IsWindows()) return WindowsMonitors.Shared;
        if (OperatingSystem.IsMacOS()) return MacOsWkWebViewHost.Monitors;
        if (OperatingSystem.IsLinux() && options.Linux.EmbeddedBackend == LinuxEmbeddedBackend.Gtk3WebKit41) return LinuxWebKitGtkHost.Monitors;
        return DesktopMonitors.Unavailable(PlatformUnavailableReason.BackendUnavailable);
    }

    /// <summary>Creates a host. Its listener binds when the first surface starts.</summary>
    public static ValueTask<DesktopHost> StartAsync(
        DesktopHostOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(new DesktopHost(options ?? new DesktopHostOptions()));
    }

    /// <summary>Gets a token that is cancelled when the application is asked to quit or a termination signal asks it to stop.</summary>
    /// <remarks>
    /// On macOS, Quit (Command and Q), Quit in the Dock and logging out cancel it once
    /// <see cref="DesktopHostOptions.ConfirmQuitAsync"/> and the windows' close guards agreed, also with no window open.
    /// <see cref="DesktopEventLoop.Run(DesktopHostOptions, Func{DesktopHost, Task{int}})"/> cancels it on Ctrl+C,
    /// SIGTERM or a closed Windows console, then closes every open window without close confirmation, so
    /// <see cref="DesktopWindow.WaitForCloseAsync"/> returns and the application shuts down as if the user had closed its
    /// last window. Use the token to end application work that does not wait for a window, such as an application
    /// that runs behind a status icon, and set <see cref="DesktopHostOptions.HandlesShutdownWithoutWindow"/> so a
    /// signal that arrives while the host has no surface requests shutdown too.
    /// See <see cref="DesktopHostOptions.HandleShutdownSignals"/>.
    /// <para>
    /// With windows that drain (<see cref="DesktopWindowOptions.CloseDrainAsync"/>) it is cancelled after their drains,
    /// when every drain returned or <see cref="DesktopHostOptions.ShutdownDrainTimeout"/> passed, so work the drains wait
    /// for can still use it; <see cref="ShutdownStarting"/> is cancelled when the shutdown starts. Without such a window
    /// both are cancelled together.
    /// </para>
    /// </remarks>
    public CancellationToken ShutdownRequested => _shutdown.Token;

    /// <summary>
    /// Gets a token that is cancelled when a shutdown starts, before the windows drain: the first Ctrl+C, SIGTERM,
    /// SIGHUP or closed Windows console, a quit once every guard agreed, or the host protocol's shutdown.
    /// </summary>
    /// <remarks>
    /// <see cref="ShutdownRequested"/> follows once the windows that drain (<see cref="DesktopWindowOptions.CloseDrainAsync"/>)
    /// have drained or <see cref="DesktopHostOptions.ShutdownDrainTimeout"/> passed, and together with this token when no
    /// window drains. Observe this one to stop work that should end early, such as polling or a background refresh;
    /// work that the drains wait for observes <see cref="ShutdownRequested"/> or nothing.
    /// </remarks>
    public CancellationToken ShutdownStarting => _shutdownStarting.Token;

    // Cancelled when the shutdown's drains end: every one returned, ShutdownDrainTimeout passed, or the host was disposed.
    // A drain that does not belong to a DesktopWindow of this host, such as a hosted guest Window's, ends with it.
    internal CancellationToken DrainsEnded => _drainsEnded.Token;

    // A drain the shutdown waits for besides this host's windows' (a hosted guest's Window, which the host's own window
    // shows): registered while it runs.
    internal void TrackDrain(Task drain)
    {
        if (drain.IsCompleted) return;
        _drains[drain] = 0;
        _ = drain.ContinueWith(static (done, state) => ((ConcurrentDictionary<Task, byte>)state!).TryRemove(done, out _), _drains,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    // Whether a shutdown request reaches the application: it presents a surface, in a native or browser window or
    // served at its URL (serve-only mode), which the shutdown closes or stops serving; or it declared that it ends on
    // ShutdownRequested without one. Otherwise a termination signal the host absorbed would leave the process running.
    // A surface is registered before its server starts and removed when it is disposed.
    internal bool CanShutDownInOrder => _options.HandlesShutdownWithoutWindow || !_surfaces.IsEmpty;

    internal bool IsShutdownRequested => Volatile.Read(ref _shutdownRequested) != 0;

    /// <summary>Gets the bound port, or the configured port before the first surface starts.</summary>
    public int Port => _core.Port;

    /// <summary>Evaluates one requested presentation and its explicit fallbacks without starting a browser or WebView.</summary>
    /// <remarks>
    /// The presentations come from <see cref="DesktopPlatform.GetAvailability"/> for this host's options, through
    /// <see cref="DesktopAvailabilityResult.GetPresentation"/>.
    /// <see cref="DesktopPresentationPreflight.OptionDiagnostics"/> reports each window option and permission grant
    /// the preferred presentation or its fallback rejects or ignores.
    /// </remarks>
    public DesktopPresentationPreflight GetPresentationPreflight(DesktopWindowOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var configured = (options ?? new DesktopWindowOptions()).WithPlacementApplied();
        DesktopSurface.ValidateWindowOptions(configured);
        var availability = DesktopPlatform.GetAvailability(_options);
        var chain = DesktopSurface.PresentationChain(configured);
        var preferredBrowser = chain[0];
        var preferred = availability.GetPresentation(preferredBrowser);
        var optionDiagnostics = new List<DesktopDiagnostic>();
        DesktopWindowOptionValidation.AddPairChecks(configured, optionDiagnostics);
        var embeddedChecked = false;
        if (preferredBrowser == BrowserKind.Embedded)
        {
            AddEmbeddedChecks();
        }
        else if (DesktopWindowOptionValidation.IsLaunchable(preferredBrowser))
        {
            DesktopWindowOptionValidation.AddBrowserChecks(
                configured, ConcreteBrowser(preferredBrowser, preferred), isFallback: false, optionDiagnostics);
        }

        List<DesktopPresentationAvailability> fallbacks = [];
        for (var index = 1; index < chain.Count; index++)
        {
            var fallbackBrowser = chain[index];
            var fallback = availability.GetPresentation(fallbackBrowser);
            fallbacks.Add(fallback);
            var fallbackStart = optionDiagnostics.Count;
            if (fallbackBrowser == BrowserKind.Embedded)
            {
                AddEmbeddedChecks();
            }
            else if (DesktopWindowOptionValidation.IsLaunchable(fallbackBrowser))
            {
                DesktopWindowOptionValidation.AddBrowserChecks(
                    configured, ConcreteBrowser(fallbackBrowser, fallback), isFallback: true, optionDiagnostics);
            }
            // sdk#1455: an option the preferred presentation applies is not a warning because a fallback ignores it;
            // the window names those options when the fallback opens.
            DesktopWindowOptionValidation.MarkFallbackOnly(optionDiagnostics, fallbackStart);
        }

        return new DesktopPresentationPreflight(
            configured.Browser,
            configured.PresentationPolicy,
            preferred,
            fallbacks.FirstOrDefault())
        {
            Fallbacks = fallbacks,
            OptionDiagnostics = optionDiagnostics,
        };

        void AddEmbeddedChecks()
        {
            if (embeddedChecked) return;
            embeddedChecked = true;
            DesktopWindowOptionValidation.AddEmbeddedChecks(
                configured, _options.WindowHostFactory, _options.Linux.EmbeddedBackend, optionDiagnostics);
            // WebView2 has no setting for its spelling languages.
            if (OperatingSystem.IsWindows() && _options.WindowHostFactory is null && _options.SpellCheckingLanguages.Count > 0)
                optionDiagnostics.Add(DesktopWindowOptionValidation.SpellCheckingLanguagesIgnored());
        }
    }

    /// <summary>
    /// Checks a window request before it opens: the presentation and its prerequisites, the window options, and the
    /// permission grants. Each diagnostic is also logged through <see cref="DesktopHostOptions.LoggerFactory"/>.
    /// </summary>
    /// <remarks>
    /// Call it at startup and use <see cref="DesktopValidationResult.ThrowIfInvalid"/> to stop before any window
    /// opens. Opening the window repeats the checks it depends on; validation does not start a browser or WebView.
    /// </remarks>
    public DesktopValidationResult Validate(DesktopWindowOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        List<DesktopDiagnostic> diagnostics = [];
        DesktopPresentationPreflight? preflight = null;
        try
        {
            preflight = GetPresentationPreflight(options);
            diagnostics.AddRange(preflight.Diagnostics);
            diagnostics.AddRange(preflight.OptionDiagnostics);
        }
        catch (ArgumentException error)
        {
            diagnostics.Add(DesktopWindowOptionValidation.Invalid(error.Message));
        }
        // The menu bar's shortcuts that the platform keeps, its radio groups, and whether the window can show it.
        var platform = DesktopMenuPlanner.CurrentPlatform;
        var presentation = options?.MenuBarPresentation ?? DesktopMenuBarPresentation.Native;
        var nativeBar = platform == MenuPlatform.MacOS
            || preflight?.Preferred.Capabilities.HasFlag(DesktopWindowCapabilities.MenuBar) == true;
        diagnostics.AddRange(DesktopMenuBar.Check(MenuBar, platform, presentation, nativeBar));
        if (_options.StandardMenuTitles is { } titles) diagnostics.AddRange(titles.Check());

        if (_logger is { } logger)
        {
            foreach (var diagnostic in diagnostics)
            {
                DesktopLog.Diagnostic(logger, diagnostic);
            }
        }
        return new DesktopValidationResult(diagnostics);
    }

    // The window options that the fallback which opened ignores (sdk#1455), by property name, as the preflight reports
    // them; permission grants and close confirmation have their own reports.
    internal IReadOnlyList<string> FallbackIgnoredOptions(
        DesktopWindowOptions configured, BrowserKind opened, IDesktopWindowHostFactory? windowHostFactory)
    {
        List<DesktopDiagnostic> diagnostics = [];
        if (opened == BrowserKind.Embedded)
        {
            DesktopWindowOptionValidation.AddEmbeddedChecks(
                configured, windowHostFactory ?? _options.WindowHostFactory, _options.Linux.EmbeddedBackend, diagnostics);
        }
        else if (DesktopWindowOptionValidation.IsLaunchable(opened))
        {
            DesktopWindowOptionValidation.AddBrowserChecks(
                configured, opened is BrowserKind.Any or BrowserKind.ChromiumBased ? null : opened, isFallback: true, diagnostics);
        }
        return DesktopWindowOptionValidation.IgnoredOptionNames(diagnostics);
    }

    // Logs that a declared fallback opened in place of the preferred presentation, and which options do not apply there.
    internal void ReportFallbackOpened(BrowserKind preferred, BrowserKind opened, IReadOnlyList<string> ignoredOptions)
    {
        var fallback = DesktopWindowOptionValidation.PresentationName(opened);
        var instead = DesktopWindowOptionValidation.PresentationName(preferred);
        var notApplied = DesktopWindowOptionValidation.NotAppliedText(ignoredOptions);
        if (_logger is { } logger) DesktopLog.FallbackOpened(logger, fallback, instead, notApplied);
        else System.Diagnostics.Trace.TraceWarning($"The window opened in {fallback} instead of {instead}; {notApplied}.");
    }

    private static BrowserKind? ConcreteBrowser(BrowserKind requested, DesktopPresentationAvailability availability) =>
        requested is BrowserKind.Any or BrowserKind.ChromiumBased
            ? availability.IsAvailable ? availability.Browser : null
            : requested;

    /// <summary>Creates and starts one isolated surface namespace.</summary>
    public ValueTask<DesktopSurface> CreateSurfaceAsync(
        DesktopSurfaceOptions? options = null,
        CancellationToken cancellationToken = default) =>
        CreateSurfaceCoreAsync(options, windowHostFactory: null, cancellationToken);

    // A surface whose embedded window comes from its own factory instead of DesktopHostOptions.WindowHostFactory, such
    // as each RaxViewHost's RaxWebView on a DesktopHost the application shares between them. The surface's
    // availability checks consult that factory too.
    internal ValueTask<DesktopSurface> CreateSurfaceAsync(
        DesktopSurfaceOptions? options,
        IDesktopWindowHostFactory windowHostFactory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(windowHostFactory);
        if (windowHostFactory is ILinuxDesktopWindowHostFactory linux && _options.Linux.EmbeddedBackend != linux.Backend)
            throw new ArgumentException("Linux.EmbeddedBackend must match the surface's Linux window host factory.", nameof(windowHostFactory));
        return CreateSurfaceCoreAsync(options, windowHostFactory, cancellationToken);
    }

    // rax-host/1 window mode (host-protocol.md, Page admission): a surface whose window shows a hosted application's
    // page, loaded top-level from the guest's one-time launch address. The window injects no credential, has the guest's
    // origin as its only application origin and uses the host session's ephemeral data store (dataStore, from
    // Internal.EphemeralDataStores.Begin). Only an embedded window presents it.
    internal ValueTask<DesktopSurface> CreateHostedSurfaceAsync(Uri launchUrl, string dataStore, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(launchUrl);
        ArgumentException.ThrowIfNullOrEmpty(dataStore);
        return CreateSurfaceCoreAsync(new DesktopSurfaceOptions { Content = new DesktopContent.ExternalUrl(launchUrl) },
            windowHostFactory: null, cancellationToken, dataStore);
    }

    private async ValueTask<DesktopSurface> CreateSurfaceCoreAsync(
        DesktopSurfaceOptions? options,
        IDesktopWindowHostFactory? windowHostFactory,
        CancellationToken cancellationToken,
        string? hostedDataStore = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var configured = options ?? new DesktopSurfaceOptions();
        var content = configured.Content ?? throw new ArgumentException(
            "The surface content is required.", nameof(options));
        // Only directory content serves local files.
        string? rootFolder = null;
        if (content is DesktopContent.Directory directory)
        {
            rootFolder = Path.GetFullPath(directory.Root);
            if (!Directory.Exists(rootFolder))
            {
                throw new DirectoryNotFoundException($"The Desktop content root does not exist: {rootFolder}");
            }
            if (directory.Entry is { } entry && !File.Exists(Path.Combine(rootFolder, entry)))
            {
                throw DesktopContent.EntryNotFound(entry, rootFolder);
            }
        }

        var id = Guid.NewGuid();
        var path = configured.Path ?? $"surface-{id:N}";
        var isolatedCore = configured.UseIsolatedListener ? CreateCore(_options, port: 0) : null;
        if (isolatedCore is not null) isolatedCore.PeerAdmission = PeerAdmission;
        var core = isolatedCore ?? _core;
        var security = ToCorePolicy(configured.Security ?? _options.Security);
        // A browser's proxy for the surface (DesktopSurfaceOptions.ServedThrough) is one of its origins.
        if (configured.ServedThrough is { } servedThrough)
            security = security with
            {
                AdditionalOrigins = new HashSet<string>(security.AdditionalOrigins, StringComparer.Ordinal) { PresentationSecurityPolicy.CanonicalOrigin(servedThrough) },
            };
        var surfaceFactory = windowHostFactory ?? _options.WindowHostFactory;
        IWebUiEmbeddedHostFactory embeddedFactory = surfaceFactory is null
            ? _options.BuiltInHostFactory ?? new WebUiEmbeddedHostFactory(_options.Linux.EmbeddedBackend)
            : new DesktopWindowHostFactoryAdapter(surfaceFactory);
        var runtime = new PresentationSurfaceRuntimeOptions(
            rootFolder,
            NormalizeOptionalPath(_options.BrowserFolder),
            embeddedFactory,
            _options.WaitForConnection,
            _options.ConnectionTimeout,
            _options.DiagnosticSink,
            _logger,
            _options.BrowserLaunchAttempts)
        {
            MenuHost = this,
            ContentSecurityPolicy = configured.ContentSecurityPolicy,
            GlobalMenu = _options.Linux.GlobalMenu,
            TimeProvider = _options.TimeProvider,
            ServedThrough = configured.ServedThrough,
        };
        var engine = new WebUiWindow(core, path, security, runtime) { HostedDataStore = hostedDataStore };
        var surface = new DesktopSurface(this, id, engine, isolatedCore, windowHostFactory);
        if (!_surfaces.TryAdd(id, surface))
        {
            await engine.DisposeAsync().ConfigureAwait(false);
            if (isolatedCore is not null)
            {
                await isolatedCore.DisposeAsync().ConfigureAwait(false);
            }
            throw new InvalidOperationException("The surface identifier could not be reserved.");
        }

        try
        {
            if (content is DesktopContent.Handler { Resolve: var handler })
            {
                engine.SetRequestHandler(Adapt(handler));
            }
            if (configured.Resources is { } resources)
            {
                engine.SetResourceHandler(Adapt(resources));
            }
            await engine.StartServerAsync(content, cancellationToken).ConfigureAwait(false);
            return surface;
        }
        catch
        {
            _surfaces.TryRemove(id, out _);
            await surface.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static Func<PresentationExchange, string, CancellationToken, ValueTask<WebUiContent?>> Adapt(
        ContentHandler handler) => async (context, requestPath, token) =>
        {
            var response = await handler(CreateRequest(context, requestPath), token).ConfigureAwait(false);
            return response?.ToCompatibilityContent();
        };

    private static ContentRequest CreateRequest(PresentationExchange context, string requestPath)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in context.RequestHeaders)
        {
            headers[header.Key] = header.Value;
        }
        return new ContentRequest(
            requestPath,
            context.Method,
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(headers),
            context.RequestServices ?? EmptyServices.Instance,
            context.Cancellation)
        {
            QueryString = context.QueryString,
            RawPath = context.Path,
            RemoteIpAddress = context.RemoteIpAddress,
        };
    }

    /// <summary>
    /// A handler for <c>GET</c> and <c>HEAD</c> requests on the host's listener whose path is outside every surface's
    /// own path, which are otherwise 404 Not Found. Internal: <c>dotnet rax dev</c>'s development server forwarding
    /// (RunicArtifex.Application.Views.Desktop) serves the Vite DevTools dock's root-relative files with it (#1086). The first
    /// handler set stays; a surface on an isolated listener does not use it.
    /// </summary>
    internal ContentHandler? ListenerResources
    {
        get => _listenerResources;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (Interlocked.CompareExchange(ref _listenerResources, value, null) is not null) return;
            _core.UnmatchedRequestHandler = async exchange =>
            {
                if (!exchange.IsGet && !exchange.IsHead) return false;
                var path = WebUiWindow.GetDecodedPath(exchange.Path);
                var response = await value(CreateRequest(exchange, path), exchange.RequestAborted).ConfigureAwait(false);
                if (response is null) return false;
                await WebUiWindow.SendContentAsync(exchange, path, response.ToCompatibilityContent(), exchange.RequestAborted)
                    .ConfigureAwait(false);
                return true;
            };
        }
    }

    private ContentHandler? _listenerResources;

    private sealed class EmptyServices : IServiceProvider
    {
        internal static readonly EmptyServices Instance = new();

        public object? GetService(Type serviceType) => null;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return ValueTask.CompletedTask;
        }
        lock (LiveGate) Live.Remove(this);
        if (OperatingSystem.IsMacOS()) MacOsApplication.HostsChanged();
        // Disposal ends every drain that is still running (DesktopWindowOptions.CloseDrainAsync).
        Cancel(_drainsEnded);

        var calledFromCallback = _surfaces.Values.Any(static surface => surface.IsExecutingCallback);
        var dispose = DisposeCoreAsync();
        GC.SuppressFinalize(this);
        return calledFromCallback ? ValueTask.CompletedTask : new ValueTask(dispose);
    }

    private async Task DisposeCoreAsync()
    {
        foreach (var surface in _surfaces.Values.ToArray())
        {
            await surface.DisposeFromHostAsync().ConfigureAwait(false);
        }
        _surfaces.Clear();
        await _core.DisposeAsync().ConfigureAwait(false);
    }

    internal void Detach(Guid id) => _surfaces.TryRemove(id, out _);

    // Starts the orderly shutdown a termination signal requests: cancels ShutdownRequested and force-closes every
    // open window. Each window host marshals its close to its own UI thread. The application then returns and its
    // owner disposes the host; this never disposes it. Returns false when shutdown was already requested.
    internal bool RequestShutdown(string reason, bool quit = false)
    {
        if (Interlocked.Exchange(ref _shutdownRequested, 1) != 0) return false;
        if (quit)
        {
            if (_logger is { } quitLogger) DesktopLog.QuitRequested(quitLogger, reason);
            else System.Diagnostics.Trace.TraceInformation($"{reason} quits the application; closing Desktop windows.");
        }
        else if (_logger is { } logger) DesktopLog.ShutdownRequested(logger, reason);
        else System.Diagnostics.Trace.TraceInformation($"{reason} received; closing Desktop windows. Send it again to terminate immediately.");
        // Signal handlers run on a runtime thread; keep it free.
        _ = Task.Run(ShutdownAsync);
        return true;
    }

    // A termination signal: without DesktopHostOptions.ConfirmQuitAsync the shutdown starts now, as in 0.11. With it, the
    // application decides first; a refusal calls refused so that a later signal asks again. Returns false when shutdown
    // was already requested or a decision is pending, as RequestShutdown does for a repeat.
    internal bool RequestShutdownForSignal(string reason, Action refused)
    {
        if (_options.ConfirmQuitAsync is null) return RequestShutdown(reason);
        if (IsShutdownRequested || Interlocked.Exchange(ref _signalQuitPending, 1) != 0) return false;
        _ = Task.Run(async () =>
        {
            bool confirmed = false;
            try { confirmed = await ConfirmQuitAsync(DesktopQuitSource.Signal).ConfigureAwait(false); }
            finally { Volatile.Write(ref _signalQuitPending, 0); }
            if (confirmed) RequestShutdown(reason);
            else refused();
        });
        return true;
    }

    // DesktopHostOptions.ConfirmQuitAsync. A failure is a refusal; a shutdown that started meanwhile goes ahead.
    internal async Task<bool> ConfirmQuitAsync(DesktopQuitSource source)
    {
        if (IsShutdownRequested) return true;
        if (_options.ConfirmQuitAsync is not { } confirm) return true;
        try
        {
            return await confirm(new DesktopQuitRequest(source), _shutdownStarting.Token).ConfigureAwait(false) || IsShutdownRequested;
        }
        catch (OperationCanceledException) when (IsShutdownRequested)
        {
            return true;
        }
        catch (Exception error)
        {
            if (IsShutdownRequested) return true;
            // A failed prompt must never become implicit permission to discard application state.
            if (_logger is { } logger) DesktopLog.QuitConfirmationFailed(logger, error, DesktopLog.ErrorType(error));
            else System.Diagnostics.Trace.TraceError($"DesktopHostOptions.ConfirmQuitAsync failed; the application keeps running: {error}");
            return false;
        }
    }

    // Asks each window's close guard in turn; a window whose guard agrees closes. False when one keeps its window.
    internal async Task<bool> RequestWindowsCloseAsync()
    {
        // Owned windows are asked through their owners, innermost first, as a dialog is answered before the window it blocks.
        foreach (var surface in _surfaces.Values.ToArray())
        {
            if (IsShutdownRequested) return true;
            try
            {
                if (!await surface.ConfirmCloseForQuitAsync(_shutdownStarting.Token).ConfigureAwait(false)) return false;
            }
            catch (OperationCanceledException) when (IsShutdownRequested)
            {
                return true;
            }
            catch (ObjectDisposedException)
            {
                // A surface disposed meanwhile has no window to keep.
            }
        }
        return true;
    }

    // D064.15: ShutdownStarting, then the windows that drain do so in parallel while the others close, then, when every
    // drain returned or ShutdownDrainTimeout passed, ShutdownRequested and the remaining windows close. Runic Artifex cancels no
    // work at the limit; only the visible windows close. Without a drain both tokens are cancelled together, as before.
    private async Task ShutdownAsync()
    {
        Cancel(_shutdownStarting);
        var surfaces = _surfaces.Values.ToArray();
        var draining = surfaces.Select(static surface => surface.DrainingWindowForShutdown()).OfType<DesktopWindow>().ToArray();
        var external = _drains.Keys.ToArray();
        if (draining.Length > 0 || external.Length > 0)
        {
            await DrainForShutdownAsync(surfaces, draining, external).ConfigureAwait(false);
        }
        Cancel(_shutdown);
        Cancel(_drainsEnded);
        foreach (var surface in surfaces)
        {
            try
            {
                await surface.CloseWindowForShutdownAsync().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                ReportShutdownFailure(error);
            }
        }
    }

    private async Task DrainForShutdownAsync(DesktopSurface[] surfaces, DesktopWindow[] draining, Task[] external)
    {
        var timeout = _options.ShutdownDrainTimeout;
        var count = draining.Length + external.Length;
        if (_logger is { } logger) DesktopLog.ShutdownDraining(logger, count, timeout.TotalSeconds);
        else System.Diagnostics.Trace.TraceInformation($"Waiting up to {timeout.TotalSeconds} seconds for {count} Desktop windows to drain before the shutdown closes them.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_drainsEnded.Token);
        if (timeout != Timeout.InfiniteTimeSpan) limit.CancelAfter(timeout);
        // The windows without a drain close at once, as before 0.19.
        foreach (var surface in surfaces)
        {
            if (surface.DrainingWindowForShutdown() is not null) continue;
            try { await surface.CloseWindowForShutdownAsync().ConfigureAwait(false); }
            catch (Exception error) { ReportShutdownFailure(error); }
        }
        var drains = draining.Select(window => window.DrainForShutdownAsync(limit.Token))
            .Concat(external.Select(drain => drain.WaitAsync(limit.Token)));
        try { await Task.WhenAll(drains).ConfigureAwait(false); }
        catch (OperationCanceledException) when (limit.IsCancellationRequested) { }
        catch (Exception error) { ReportShutdownFailure(error); }
    }

    private void Cancel(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (AggregateException error)
        {
            ReportShutdownFailure(error);
        }
    }

    private void ReportShutdownFailure(Exception error)
    {
        if (_logger is { } logger) DesktopLog.ShutdownFailed(logger, error, DesktopLog.ErrorType(error));
        else System.Diagnostics.Trace.TraceError($"Closing Desktop windows for shutdown failed: {error}");
    }

    internal void Report(DesktopDiagnostic diagnostic) => _options.DiagnosticSink?.Invoke(diagnostic);

    // Reports a configuration limitation found while opening, to the sink and the Desktop logger.
    internal void ReportConfiguration(DesktopDiagnostic diagnostic)
    {
        Report(diagnostic);
        if (_logger is { } logger) DesktopLog.Diagnostic(logger, diagnostic);
        else if (diagnostic.Severity != DesktopDiagnosticSeverity.Information)
            System.Diagnostics.Trace.TraceWarning($"{diagnostic.Code}: {diagnostic.Message}");
    }

    // The availability of a surface's presentation: with its own window host factory, that factory's.
    internal DesktopPresentationAvailability GetPresentation(BrowserKind browser, IDesktopWindowHostFactory? windowHostFactory = null) =>
        // Tests only: the test's built-in host is there whatever the platform.
        browser == BrowserKind.Embedded && windowHostFactory is null && _options is { WindowHostFactory: null, BuiltInHostFactory: not null }
            ? new DesktopPresentationAvailability(browser, IsAvailable: true, ExecutablePath: null, DesktopWindowCapabilities.None, [])
            : DesktopPlatform.GetAvailability(windowHostFactory is null ? _options : _options with { WindowHostFactory = windowHostFactory })
            .GetPresentation(browser);

    internal static DesktopPresentationAvailability Unavailable(BrowserKind browser) => new(
        browser,
        IsAvailable: false,
        ExecutablePath: null,
        DesktopWindowCapabilities.None,
        [!DesktopWindowOptionValidation.IsLaunchable(browser)
            ? DesktopWindowOptionValidation.BrowserUnsupported(browser)
            : new DesktopDiagnostic(
            DesktopErrorCategory.Unavailable,
            "presentation-unavailable",
            $"No supported presentation was discovered for {browser}.",
            Retryable: false,
            Remediation: "Install a supported browser or WebView runtime; DesktopHost.Validate(windowOptions) lists what is missing.")]);

    // The peers every listener of this host serves (host-protocol.md, Elevated-peer admission): set by an elevated
    // guest before its first window opens; null serves every peer.
    internal LoopbackPeerAdmission? PeerAdmission
    {
        get => _core.PeerAdmission;
        set => _core.PeerAdmission = value;
    }

    private static PresentationHostCore CreateCore(DesktopHostOptions options, int port) => new(
        new PresentationHostCoreOptions(
            port,
            options.NetworkExposure == DesktopNetworkExposure.AllInterfaces
                ? PresentationNetworkExposure.AllInterfaces
                : PresentationNetworkExposure.Loopback,
            options.ConfigureServices));

    private static PresentationSecurityPolicy ToCorePolicy(DesktopSecurityPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var origins = policy.AdditionalOrigins
            .Select(PresentationSecurityPolicy.CanonicalOrigin)
            .ToHashSet(StringComparer.Ordinal);
        return new PresentationSecurityPolicy(
            policy.RequireSessionCredential,
            policy.AllowMissingOrigin,
            policy.ClientAdmission == DesktopClientAdmission.Multiple,
            UseClientCookies: true,
            origins);
    }

    private static string? NormalizeOptionalPath(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path);

    private static void ValidateOptions(DesktopHostOptions options)
    {
        ArgumentNullException.ThrowIfNull(options.Linux);
        ArgumentNullException.ThrowIfNull(options.MacOS);
        ArgumentNullException.ThrowIfNull(options.MacOS.DockMenu, nameof(options));
        if (options.MacOS.DockMenu.Count > 0) DesktopMenuRules.ContextMenu([.. options.MacOS.DockMenu]);
        if (options.Linux.EmbeddedBackend is { } backend && !Enum.IsDefined(backend))
            throw new ArgumentOutOfRangeException(nameof(options), "Linux.EmbeddedBackend contains an undefined value; select Gtk3WebKit41 or Gtk4WebKit6.");
        if (options.WindowHostFactory is ILinuxDesktopWindowHostFactory linux && options.Linux.EmbeddedBackend != linux.Backend)
            throw new ArgumentException("Linux.EmbeddedBackend must match the configured Linux window host factory.", nameof(options));
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegative(options.Port);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.Port, ushort.MaxValue);
        if (options.ConnectionTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "ConnectionTimeout must be positive.");
        }
        if (options.ShutdownDrainTimeout < TimeSpan.Zero && options.ShutdownDrainTimeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "ShutdownDrainTimeout must be zero, positive or Timeout.InfiniteTimeSpan.");
        }
        ArgumentNullException.ThrowIfNull(options.MenuBar);
        _ = DesktopMenuBar.Check(options.MenuBar, DesktopMenuPlanner.CurrentPlatform, DesktopMenuBarPresentation.Native, nativeBar: true);
        options.StandardMenuTitles?.Validate();
        _ = CheckSpellCheckingLanguages(options.SpellCheckingLanguages, nameof(options));
        Internal.DevToolsExtensionFolders.Validate(options.DevToolsExtensions, nameof(options));
        if (options.BrowserLaunchAttempts is < 1 or > DesktopHostOptions.MaximumBrowserLaunchAttempts)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                $"BrowserLaunchAttempts must be between 1 and {DesktopHostOptions.MaximumBrowserLaunchAttempts}.");
        }
        // The application must choose a policy; which instance it chose is irrelevant.
        if (options.NetworkExposure == DesktopNetworkExposure.AllInterfaces && !options.HasExplicitSecurity)
        {
            throw new ArgumentException(
                "Non-loopback binding requires an explicit security policy.",
                nameof(options));
        }
    }
}
