using System.Runtime.ExceptionServices;
using CsWebUi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Application.Views.Menus;
using RunicArtifex.Navigation;
using RunicArtifex.Platform;

namespace RunicArtifex.Application.Views.CsWebUi;

/// <summary>
/// Opens Runic Artifex Windows with CS-WebUI, in an installed browser in app mode or the platform WebView. Start it with
/// <see cref="Run(IServiceProvider, Func{RaxCsWebUiHost, Task{int}})"/> and open Windows with
/// <see cref="RaxWindowHostExtensions.OpenWindowAsync{TWindow}"/>:
/// <code>
/// return RaxCsWebUiHost.Run(provider, async host =&gt;
/// {
///     await using var window = await host.OpenWindowAsync&lt;MainWindow&gt;();
///     await window.WaitForCloseAsync();
///     return 0;
/// });
/// </code>
/// Replacing <c>RaxCsWebUiHost</c> with <c>RaxDesktopHost</c> (package <c>RunicArtifex.Application.Views.Desktop</c>) runs the
/// same application in a native window.
/// </summary>
/// <remarks>
/// As with <c>RaxDesktopHost</c>, the application runs as long as the body passed to <c>Run</c>, with or without
/// open Windows.
/// CS-WebUI is supported on a best-effort basis. Its windows have no native owner, so platform services report
/// <c>OwnerUnavailable</c>, and it reports closing for all of its windows at once. A
/// <see cref="RaxCsWebUiHostOptions.UseWebView"/> window on Windows (WebView2) or Linux (WebKitGTK) stays open while a
/// Window with <see cref="RaxWindow{TViewModel}.GuardClose"/> decides the user's close. A browser window, a macOS
/// WebView, a window that <see cref="RaxCsWebUiHostOptions.ShowWindow"/> shows and serve-only mode cannot keep a window
/// open, so such a Window opens unguarded and logs <c>WindowCloseGuardUnavailable</c> (event 1053).
/// When the <c>RAX_APPLICATION_SERVE_ONLY</c> environment variable is <c>1</c>, no browser is launched: each
/// window starts its local server, writes <c>RAX_APPLICATION_URL=&lt;url&gt;</c> to standard output, and keeps
/// serving until a line is read from standard input or the process ends. Test harnesses and remote browsers use
/// this without changing application code.
/// <see cref="RaxWindowHostExtensions.ValidateWindow{TWindow}"/> reports a <c>CSWEBUI_BROWSER_PATH</c> that names
/// no file (<c>browser-not-found</c>). Whether WebUI finds another browser, the system default browser or the WebView
/// runtime shows only when a window opens, so <see cref="RaxWindowHostExtensions.OpenWindowAsync{TWindow}"/> reports
/// those failures.
/// </remarks>
public sealed class RaxCsWebUiHost : IRaxWindowHost
{
    private MainThreadLoop? _loop;

    /// <summary>Creates a host that opens Windows from <paramref name="services"/>.</summary>
    /// <remarks>
    /// <see cref="Run(IServiceProvider, Func{RaxCsWebUiHost, Task{int}})"/> creates the host for you and keeps the
    /// process main thread in WebUI's wait loop, as CS-WebUI expects. A host created here shows windows on the
    /// calling thread, and <see cref="RaxWindow{TViewModel}.WaitForCloseAsync"/> polls
    /// <see cref="WebUiApplication.WaitAsync"/>; call <see cref="WebUiApplication.Clean"/> after the last window is disposed.
    /// </remarks>
    public RaxCsWebUiHost(IServiceProvider services)
        : this(services, DefaultOptions)
    {
    }

    /// <summary>Creates a host that opens Windows from <paramref name="services"/> with <paramref name="options"/>.</summary>
    /// <param name="services">The application's service provider.</param>
    /// <param name="options">How the host shows each window.</param>
    /// <inheritdoc cref="RaxCsWebUiHost(IServiceProvider)" path="/remarks"/>
    public RaxCsWebUiHost(IServiceProvider services, RaxCsWebUiHostOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        // D079.25: a variable of a former name that is set is reported once, as an error, and the host starts anyway.
        RenamedEnvironmentReport.ReportOnce(services.GetService<ILoggerFactory>());
        Services = services;
        UseWebView = options.UseWebView;
        ConfigureWindow = options.ConfigureWindow;
        ShowWindow = options.ShowWindow;
        _includeFailureDetail = options.IncludeFailureDetail;
        _flowCultureFromLocale = options.FlowCultureFromLocale;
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
        _assets = options.Assets;
        Placement = options.Placement;
        _closeDrain = options.CloseDrain;
        _menuBar = new CsWebUiMenuBar(options.MenuBar ?? throw new ArgumentNullException(nameof(options), "MenuBar is null."));
    }

    private readonly CsWebUiMenuBar _menuBar;

    /// <summary>
    /// Gets the menus of each window's menu bar: <see cref="RaxCsWebUiHostOptions.MenuBar"/>, or those of the last
    /// <see cref="SetMenuBar"/>.
    /// </summary>
    public IReadOnlyList<DesktopMenu> MenuBar => _menuBar.MenuBar;

    /// <summary>
    /// Replaces the menus of the menu bar in the page of every Window this host opened, for example with new checked
    /// state or titles in a new language.
    /// </summary>
    /// <param name="menus">The new menus; empty removes the bar.</param>
    /// <remarks>
    /// The pages follow at once, and each Window's root ViewModel is asked again for the commands of the new ids. The
    /// rules are those of <see cref="RaxCsWebUiHostOptions.MenuBar"/>.
    /// </remarks>
    /// <exception cref="ArgumentException">A menu or item is incomplete; see <see cref="RaxCsWebUiHostOptions.MenuBar"/>.</exception>
    public void SetMenuBar(IReadOnlyList<DesktopMenu> menus) => _menuBar.Set(menus);

    // RaxCsWebUiHostOptions.CloseDrain: the drain of the Windows whose options set none (sdk#1190).
    private readonly RaxCloseDrain? _closeDrain;
    private readonly bool? _includeFailureDetail;
    private readonly bool? _flowCultureFromLocale;
    private readonly RunicArtifex.Assets.IAssetSource? _assets;
    private readonly int? _maximumInputBytes;
    private readonly long? _maximumUploadBytes;
    private readonly long? _maximumPendingUploadBytes;
    private readonly int? _maximumPendingUploads;

    private static readonly RaxCsWebUiHostOptions DefaultOptions = new();

    /// <inheritdoc />
    public IServiceProvider Services { get; }

    /// <summary>Whether windows open in the platform WebView: <see cref="RaxCsWebUiHostOptions.UseWebView"/>.</summary>
    public bool UseWebView { get; }

    /// <summary>Configures each native window before it is shown: <see cref="RaxCsWebUiHostOptions.ConfigureWindow"/>.</summary>
    public Action<WebUiWindow>? ConfigureWindow { get; }

    /// <summary>Shows each native window in place of the selected presentation: <see cref="RaxCsWebUiHostOptions.ShowWindow"/>.</summary>
    public Action<WebUiWindow, string>? ShowWindow { get; }

    /// <summary>Chooses the saved placement each Window restores: <see cref="RaxCsWebUiHostOptions.Placement"/>.</summary>
    public Func<IRaxWindow, RaxWindowPlacement?>? Placement { get; }

    /// <summary>
    /// Runs <paramref name="application"/> while the process main thread waits for WebUI, then releases WebUI's
    /// process-wide state with <see cref="WebUiApplication.Clean"/>.
    /// </summary>
    /// <remarks>
    /// Call it from the process entry point and return its result as the exit code. The application runs on the
    /// thread pool. The main thread shows the windows the application opens while it is idle, and blocks in
    /// <see cref="WebUiApplication.Wait"/> while windows are shown; when that returns, every shown window's
    /// <see cref="RaxWindow{TViewModel}.WaitForCloseAsync"/> completes. Dispose <paramref name="services"/> after
    /// this method returns.
    /// <para>
    /// A window that WebUI cannot show, for example because no browser is installed, the browser selected with
    /// <c>CSWEBUI_BROWSER_PATH</c> or <see cref="WebUiApplication.SetBrowserPath"/> does not exist or fails to start,
    /// or its page does not connect in time, fails <see cref="RaxWindowHostExtensions.OpenWindowAsync{TWindow}"/> with a
    /// <see cref="RaxWindowConfigurationException"/>. Its diagnostic names the browser, its path and the reason, with a
    /// code such as <c>browser-not-found</c>, and WebUI's exception is the inner exception. The failure is logged as
    /// event 2100 <c>CsWebUiWindowShowFailed</c>. When the application does not handle it, this method writes the
    /// message to standard error and returns 1.
    /// </para>
    /// </remarks>
    /// <param name="services">The application's service provider.</param>
    /// <param name="application">The application. Its result becomes the return value.</param>
    /// <returns>The value returned by <paramref name="application"/>, or 1 when it did not handle a window that could not be shown.</returns>
    public static int Run(IServiceProvider services, Func<RaxCsWebUiHost, Task<int>> application) =>
        Run(services, DefaultOptions, application);

    /// <summary>Runs <paramref name="application"/> with a host that shows each window as <paramref name="options"/> say.</summary>
    /// <param name="services">The application's service provider.</param>
    /// <param name="options">How the host shows each window, for example in the platform WebView.</param>
    /// <param name="application">The application. Its result becomes the return value.</param>
    /// <returns>The value returned by <paramref name="application"/>, or 1 when it did not handle a window that could not be shown.</returns>
    /// <inheritdoc cref="Run(IServiceProvider, Func{RaxCsWebUiHost, Task{int}})" path="/remarks"/>
    public static int Run(IServiceProvider services, RaxCsWebUiHostOptions options, Func<RaxCsWebUiHost, Task<int>> application)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(application);
        var host = new RaxCsWebUiHost(services, options);
        // With unowned file dialogs on macOS, the main thread serves the main run loop, which their AppKit panels need, by
        // blocking in it; WebUI's WKWebView windows run AppKit's own loop while they are shown. Without the dialogs, or for
        // windows that cannot show them, the main thread blocks as WebUI's wait does.
        bool panels = OperatingSystem.IsMacOS() && services.GetService<CsWebUiUnownedDialogs>() is not null
            && options.ShowWindow is null && Environment.GetEnvironmentVariable(ServeOnlyEnvironmentVariable) != "1";
        var loop = new MainThreadLoop(serveMainQueue: panels, serveWhileWaiting: panels && !options.UseWebView);
        host._loop = loop;
        try
        {
            var work = Task.Run(() => application(host));
            loop.Run(work);
            return work.GetAwaiter().GetResult();
        }
        // Already logged as event 2100. An application that does not handle it exits with its message instead of
        // an unhandled exception.
        catch (RaxWindowConfigurationException error) when (error.InnerException is WebUiException)
        {
            Console.Error.WriteLine(error.Message);
            return ShowFailedExitCode;
        }
        finally
        {
            host._loop = null;
            loop.Stop();
            WebUiApplication.Clean();
        }
    }

    // The exit code of Run when a window could not be shown and the application did not handle it.
    internal const int ShowFailedExitCode = 1;

    // Checks what can be known before a window shows. Serve-only mode, ShowWindow and UseWebView launch no browser. A
    // browser selected with CSWEBUI_BROWSER_PATH is used without fallback, so one that names no file fails every open,
    // as dotnet rax doctor reports. WebUI's recommended presentation falls back from an installed browser to the
    // system default browser and then to the WebView, and the WebView runtime is loaded only when a window shows, so
    // neither can be checked without showing one: such an open still fails with a Window diagnostic.
    IReadOnlyList<RaxWindowDiagnostic> IRaxWindowHost.Validate(RaxWindowOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var browser = ValidateBrowser();
        return options.Owner is null ? browser : [.. browser, OwnerUnsupported];
    }

    /// <summary>
    /// The code of the warning <see cref="RaxWindowHostExtensions.ValidateWindow{TWindow}"/> reports for a
    /// <see cref="RaxWindowOptions.Owner"/>: CS-WebUI opens every Window on its own.
    /// </summary>
    public const string OwnerUnsupportedCode = "window-owner-unsupported";

    private static readonly RaxWindowDiagnostic OwnerUnsupported = new(OwnerUnsupportedCode,
        "CS-WebUI cannot own windows or make one modal, so the Window opens on its own.",
        "Remove RaxWindowOptions.Owner and Modality on CS-WebUI, or run on Runic Artifex Desktop.")
    {
        Severity = RaxWindowDiagnosticSeverity.Warning,
        Option = "RaxWindowOptions.Owner",
    };

    private IReadOnlyList<RaxWindowDiagnostic> ValidateBrowser()
    {
        if (Environment.GetEnvironmentVariable(ServeOnlyEnvironmentVariable) == "1" || ShowWindow is not null || UseWebView) return [];
        var configured = Environment.GetEnvironmentVariable(WebUiApplication.BrowserPathEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(configured)) return [];
        string path;
        try { path = Path.GetFullPath(configured); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { path = configured; }
        // On macOS the variable names the .app bundle, a directory.
        return File.Exists(path) || Directory.Exists(path)
            ? []
            : [new RaxWindowDiagnostic(BrowserNotFoundCode,
                $"{WebUiApplication.BrowserPathEnvironmentVariable} names the browser '{configured}', which does not exist.",
                $"Set {WebUiApplication.BrowserPathEnvironmentVariable} to an installed browser that WebUI can launch, or unset it.")];
    }

    private const string ServeOnlyEnvironmentVariable = "RAX_APPLICATION_SERVE_ONLY";

    // dotnet rax dev's development server, read once from the environment (DevelopmentServerForwarding).
    private readonly Lazy<DevelopmentServerForwarding?> _developmentServer =
        new(() => DevelopmentServerForwarding.Resolve(Environment.GetEnvironmentVariable));
    private DevelopmentServerForwarding? DevelopmentServer => _developmentServer.Value;
    private const string BrowserNotFoundCode = "browser-not-found";

    async ValueTask<IBridgeWindow> IRaxWindowHost.OpenAsync<TViewModel>(RaxWindowOpening<TViewModel> opening,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(opening);
        var scope = opening.Scope;
        var loop = _loop;
        WebUiWindow? window = null;
        CsWebUiBridgeTransport? transport = null;
        WindowContentSession? content = null;
        MenuBarPageRoutes? menuRoutes = null;
        CsWebUiBridgeWindow<TViewModel>? host = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // RaxCsWebUiHostOptions.Assets or the build's embedded frontend, unless the Window names a content root.
            var assets = opening.Options.ContentRoot is null ? _assets ?? RunicArtifex.Application.Views.Desktop.FrontendArchive.FromBuild : null;
            if (assets is not null) CsWebUiAssets.RequireStartPage(assets, opening.Options.StartPage);
            var viewModel = opening.ViewModel;
            CsWebUiLog.WarnIfNativeLibraryUnchecked(scope.ServiceProvider);
            window = new WebUiWindow();
            transport = new CsWebUiBridgeTransport(window);
            content = new WindowContentSession(transport, new WindowContentSessionOptions
            {
                ViewLocator = scope.ServiceProvider.GetService<IRaxViewLocator>(),
                RootModel = viewModel,
                ModelContext = scope.ServiceProvider.GetService<IRaxModelContext>(),
                LoggerFactory = scope.ServiceProvider.GetService<ILoggerFactory>(),
                IncludeFailureDetail = opening.Options.IncludeFailureDetail ?? _includeFailureDetail,
                Validation = scope.ServiceProvider.GetService<RaxValidationOptions>(),
                FlowCultureFromLocale = opening.Options.FlowCultureFromLocale ?? _flowCultureFromLocale ?? false,
                MaximumInputBytes = opening.Options.MaximumInputBytes ?? _maximumInputBytes,
                MaximumUploadBytes = opening.Options.MaximumUploadBytes ?? _maximumUploadBytes,
                MaximumPendingUploadBytes = opening.Options.MaximumPendingUploadBytes ?? _maximumPendingUploadBytes,
                MaximumPendingUploads = opening.Options.MaximumPendingUploads ?? _maximumPendingUploads,
            });
            var menuLogger = (scope.ServiceProvider.GetService<ILoggerFactory>()?.CreateLogger(CsWebUiLog.LogCategory))
                ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
            // The reserved route of the in-page menu bar, served before the page loads (D036.14). The transport reports
            // closed connections to the window's dispatcher, which releases their mounts and menu bar watches.
            menuRoutes = new MenuBarPageRoutes(_menuBar, transport, menuLogger);
            var menu = menuRoutes;
            var bindings = new Bindings(menuRoutes);
            menuRoutes = null;
            // blobs/1: the window's blobs and uploads, from a loopback listener of its own (CsWebUiBlobEndpoint).
            if (CsWebUiBlobEndpoint.Start(BridgeDispatcher.For(transport).Blobs, window, menuLogger) is { } blobEndpoint)
                bindings.Add(blobEndpoint);
            host = new CsWebUiBridgeWindow<TViewModel>(scope, window, transport, content, bindings, viewModel);
            var attachment = opening.AttachBridge(transport, content);
            try { host.Attach(attachment); }
            catch { attachment.Dispose(); throw; }
            // The root ViewModel runs the bar's commands; the window releases them with its routes.
            MenuCommandBinding? menuCommands = null;
            if (MenuCommandBinding.Binds(viewModel))
            {
                menuCommands = await MenuCommandBinding.BindViewModelAsync(_menuBar, content.ModelContext, viewModel!, menuLogger, content)
                    .ConfigureAwait(false);
                bindings.Add(menuCommands);
            }
            menu.Attach(new CsWebUiMenuBarPageWindow(_menuBar, menuCommands), menuCommands);
            var native = window;
            bool serveOnly = Environment.GetEnvironmentVariable(ServeOnlyEnvironmentVariable) == "1", customShow = ShowWindow is not null;
            // sdk#1149: serve-only shows no window, so the Window then has no presentation.
            var presentation = serveOnly ? null : new CsWebUiWindowPresentation(native, UseWebView && !customShow);
            host.Presentation = presentation;
            // RaxCsWebUiHostOptions.Placement, chosen once the ViewModel is set; a callback that throws fails the open.
            var initialPlacement = serveOnly ? null : Placement?.Invoke(opening.Window);
            // sdk#1190: a WebView window on Windows or Linux stays open while the Window drains (sdk#900), and serve-only
            // mode drains when serving ends. Elsewhere the window closes at once, with a warning; the Window's scope still
            // waits for durable work.
            var drain = opening.Options.CloseDrain ?? _closeDrain ?? RaxCloseDrain.None;
            if (drain.KeepWindow && CsWebUiUserClose.DrainUnavailableReason(serveOnly, UseWebView, customShow, WebUiWindow.IsCloseHandlerSupported) is { } noDrain)
            {
                opening.ReportCloseDrainUnavailable(noDrain);
                drain = RaxCloseDrain.None;
            }
            // sdk#1148: a WebView window on Windows or Linux asks before it closes, so a guarded Window keeps it open while
            // CanCloseAsync decides. A browser window closes without asking the application, a macOS WebView tells WebUI
            // only afterwards, and serve-only mode has no window: there a guarded Window opens unguarded, with a warning
            // (D018.10).
            var userClose = CreateUserClose(opening, host, native, presentation, serveOnly ? RaxCloseDrain.None : drain, serveOnly, UseWebView, customShow);
            opening.ReportOwnerIgnored("CS-WebUI cannot own windows");

            var options = opening.Options;
            var windowName = opening.Window.GetType().Name;
            var windowType = opening.Window.GetType();
            var shown = host;
            // cs-webui#32: CS-WebUI's own pages and WebUI's banners in DesktopPlatformTexts.Current, in the window's locale.
            var sessionContent = content;
            var pageTexts = new CsWebUiPageTexts(native, () => sessionContent.Locale);
            void Show()
            {
                if (assets is not null) CsWebUiAssets.Serve(native, assets, pageTexts);
                // dotnet rax dev with a development server: what www/ does not have comes from the server (#1085).
                else if (DevelopmentServerForwarding.IsSupported && DevelopmentServer is { } forwarding)
                    CsWebUiDevelopmentServer.Serve(native, options.ResolveContentRoot(), forwarding, pageTexts);
                else
                {
                    native.SetRootFolder(options.ResolveContentRoot());
                    // Only the banner script; WebUI serves the folder, and its 404 page stays English.
                    native.SetFileHandler(pageTexts.Handler(inner: null));
                    // As in CsWebUiAssets.Serve: WebUI's authentication cookie, which a file handler turns off, stays on.
                    WebUiApplication.SetConfiguration(WebUiConfiguration.UseCookies, true);
                }
                if (initialPlacement is not null)
                {
                    // What WebUI takes before the window shows; the WebView takes the whole placement once it is shown.
                    var (size, position) = CsWebUiPlacement.BeforeShow(initialPlacement, options.Width, options.Height, CsWebUiWorkAreas.Read());
                    if (size is var (sizeWidth, sizeHeight)) native.SetSize(sizeWidth, sizeHeight);
                    if (position is var (x, y)) native.SetPosition(x, y);
                }
                else if (options.Width is { } width && options.Height is { } height) native.SetSize((uint)width, (uint)height);
                // Before ConfigureWindow: an application that sets a close handler of its own there replaces the guard's.
                if (userClose is not null) native.SetCloseHandler(userClose.OnUserClose);
                // sdk#1221: the Development DevTools Protocol endpoint a browser window's Chromium opens when
                // RAX_WEBUI_REMOTE_DEBUGGING_PORT asks, with the run's own profile (DEV-SEC-85); before ConfigureWindow,
                // whose own custom parameters or profile replace them.
                using var debugging = CsWebUiRemoteDebugging.ForWindow(native,
                    browserWindow: !UseWebView && !customShow && !serveOnly);
                ConfigureWindow?.Invoke(native);
                debugging?.ReleasePort();
                // A browser that cannot be found, started or connected fails the open with its reason, logged as
                // event 2100, instead of WebUI's exception (#265).
                try { shown.Show(options.StartPage, UseWebView, ShowWindow, windowType); }
                catch (WebUiException error) { throw CsWebUiLog.ShowFailed(scope.ServiceProvider, windowName, error); }
                if (initialPlacement is not null) presentation?.ApplyInitial(initialPlacement);
                presentation?.StartPolling();
                debugging?.Start(native);
            }
            if (loop is null) Show();
            else
            {
                var closed = host.WebUiClosed = await loop.ShowAsync(Show, cancellationToken).ConfigureAwait(false);
                // Once WebUI's wait returned, no user close is left to decide.
                if (userClose is not null)
                    _ = closed.ContinueWith(static (_, state) => ((CsWebUiUserClose)state!).Abandon(), userClose,
                        CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
            if (serveOnly && drain.KeepWindow)
            {
                var serving = opening.Window;
                var timeout = drain.Timeout;
                host.ServeOnlyDrain = CsWebUiServeOnlyStop.Register(() =>
                {
                    serving.MarkClosing();
                    return host.DrainForCloseAsync(timeout, CancellationToken.None);
                });
            }
            // Unowned file dialogs (AddRaxPlatformServices(unownedFileDialogs)) open only for a window no other computer
            // can reach; each request checks the window again, as an application may make it public later.
            scope.ServiceProvider.GetService<CsWebUiWindowLocality>()?.Attach(() => CsWebUiWindowLocality.For(serveOnly, customShow, () => (int)native.Port));
            if (presentation is not null) opening.UsePresentation(presentation);
            return host;
        }
        catch
        {
            if (host is not null) await host.DisposeAsync().ConfigureAwait(false);
            else
            {
                menuRoutes?.Dispose();
                content?.Dispose();
                transport?.Dispose();
                window?.Dispose();
                await scope.DisposeAsync().ConfigureAwait(false);
            }
            throw;
        }
    }

    // WebUI's close handler of a WebView window on Windows or Linux, or null where WebUI has none. sdk#1148: the guard of
    // the user's close, after reporting event 1053 where WebUI cannot keep the window open; RaxWindow.RequestCloseAsync
    // then joins the user's decision, and its approved close releases the Window as before. sdk#1149: the handler reads
    // the window's placement before it closes.
    // sdk#1190: with a close drain, a decided close, the user's or RequestCloseAsync's, keeps the window open while the
    // Window drains.
    private static CsWebUiUserClose? CreateUserClose<TViewModel>(RaxWindowOpening<TViewModel> opening,
        CsWebUiBridgeWindow<TViewModel> host, WebUiWindow native, CsWebUiWindowPresentation? presentation, RaxCloseDrain drain,
        bool serveOnly, bool webView, bool customShow) where TViewModel : class
    {
        var guard = opening.CloseGuard;
        if (guard is not null && CsWebUiUserClose.GuardUnavailableReason(serveOnly, webView, customShow, WebUiWindow.IsCloseHandlerSupported) is { } reason)
        {
            opening.ReportCloseGuardUnavailable(reason);
            guard = null;
        }
        if (guard is null && !drain.KeepWindow && presentation is not { ReportsPlacement: true }) return null;
        var window = opening.Window;
        var userClose = new CsWebUiUserClose(guard,
            () =>
            {
                presentation?.Refresh();
                native.Close();
            },
            async cancellationToken => _ = await host.CloseAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false),
            window.MarkClosing)
        {
            BeforeUserClose = presentation is null ? null : () => presentation.Refresh(),
            Drain = drain.KeepWindow ? () => host.DrainForCloseAsync(drain.Timeout, CancellationToken.None) : null,
        };
        host.UserClose = userClose;
        if (guard is not null || drain.KeepWindow) opening.UseCloseRequest(userClose.RequestAsync);
        return userClose;
    }

    // The window's menu bar route and its menu commands, released together when the window closes. A binding added
    // after the window closed is released at once.
    private sealed class Bindings(IDisposable routes) : IDisposable
    {
        private readonly object _gate = new();
        private MenuCommandBinding? _commands;
        private CsWebUiBlobEndpoint? _blobs;
        private bool _disposed;

        // blobs/1: the window's blob endpoint (CsWebUiBlobEndpoint).
        internal void Add(CsWebUiBlobEndpoint blobs)
        {
            lock (_gate)
            {
                if (!_disposed)
                {
                    _blobs = blobs;
                    return;
                }
            }
            blobs.Dispose();
        }

        internal void Add(MenuCommandBinding commands)
        {
            lock (_gate)
            {
                if (!_disposed)
                {
                    _commands = commands;
                    return;
                }
            }
            commands.Dispose();
        }

        public void Dispose()
        {
            MenuCommandBinding? commands;
            CsWebUiBlobEndpoint? blobs;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                commands = _commands;
                blobs = _blobs;
            }
            try { routes.Dispose(); }
            finally
            {
                try { commands?.Dispose(); }
                finally { blobs?.Dispose(); }
            }
        }
    }

    // The process main thread: shows windows while idle, then waits in WebUiApplication.Wait while any is shown. With
    // serveMainQueue it blocks in the macOS main run loop while idle, and with serveWhileWaiting also while browser windows
    // are shown, with WebUI's wait on a thread of its own; Signal and the end of that wait wake it.
    private sealed class MainThreadLoop(bool serveMainQueue = false, bool serveWhileWaiting = false)
    {
        private readonly object _gate = new();
        private readonly Queue<(Action Show, TaskCompletionSource<Task> Done)> _pending = new();
        // Set when the application posts a window or finishes; guarded by _gate.
        private bool _signaled;
        // Completes when the next WebUI wait returns, which covers every window shown before it does.
        private TaskCompletionSource _webUiClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _waiting;
        private bool _stopped;
        private int _shown;

        public void Run(Task work)
        {
            _ = work.ContinueWith(_ =>
            {
                bool waiting;
                lock (_gate) waiting = _waiting;
                // The application returned while WebUI still reports a window, for example one it never released:
                // end WebUI's wait so Run can clean up and return.
                if (waiting) WebUiApplication.Exit();
                Signal();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            while (!work.IsCompleted)
            {
                RunPending();
                bool wait;
                lock (_gate) _waiting = wait = _shown > 0;
                if (!wait)
                {
                    WaitForSignal();
                    continue;
                }
                try { WaitForWebUi(); }
                finally { WebUiClosed(); }
            }
        }

        // Wakes when the application posts a window or finishes.
        private void WaitForSignal()
        {
            while (true)
            {
                lock (_gate)
                {
                    if (_signaled)
                    {
                        _signaled = false;
                        return;
                    }
                    if (!serveMainQueue)
                    {
                        Monitor.Wait(_gate);
                        continue;
                    }
                }
                // Returns after each main-queue block, or when Signal wakes it. A run loop that cannot wait returns at
                // once: wait on the gate instead of spinning.
                if (!ServeMainQueue())
                    lock (_gate)
                        while (!_signaled) Monitor.Wait(_gate);
            }
        }

        // Returns once every shown window has closed, or WebUI exits.
        private void WaitForWebUi()
        {
            // WebUI's WKWebView windows need its wait on the main thread, where it runs [NSApp run], which also runs the
            // main queue. Its browser-window wait only waits, on any thread.
            if (!serveWhileWaiting || !OperatingSystem.IsMacOS() || CsWebUiMacMainQueue.WebUiRunsAppKit())
            {
                WebUiApplication.Wait();
                return;
            }
            ExceptionDispatchInfo? failure = null;
            var waited = 0;
            var waiter = new Thread(() =>
            {
                try { WebUiApplication.Wait(); }
                catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
                finally
                {
                    Volatile.Write(ref waited, 1);
                    if (OperatingSystem.IsMacOS()) CsWebUiMacMainQueue.Wake();
                }
            })
            { IsBackground = true, Name = "Runic Artifex CS-WebUI wait" };
            waiter.Start();
            while (Volatile.Read(ref waited) == 0)
                if (!ServeMainQueue()) break;
            waiter.Join();
            failure?.Throw();
        }

        private static bool ServeMainQueue() => OperatingSystem.IsMacOS() && CsWebUiMacMainQueue.Serve();

        // On the main thread while it is idle, as WebUI expects; inline while it waits for shown windows.
        // Returns the task that completes when WebUI reports this window closed.
        public async Task<Task> ShowAsync(Action show, CancellationToken cancellationToken)
        {
            var done = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool inline;
            lock (_gate)
            {
                inline = _waiting || _stopped;
                if (!inline) _pending.Enqueue((show, done));
            }
            if (inline) return Shown(show);
            Signal();
            return await done.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        private void Signal()
        {
            lock (_gate)
            {
                _signaled = true;
                Monitor.PulseAll(_gate);
            }
            if (serveMainQueue && OperatingSystem.IsMacOS()) CsWebUiMacMainQueue.Wake();
        }

        public void Stop()
        {
            lock (_gate) _stopped = true;
            RunPending();
        }

        private Task Shown(Action show)
        {
            show();
            lock (_gate)
            {
                _shown++;
                return _webUiClosed.Task;
            }
        }

        private void RunPending()
        {
            while (true)
            {
                (Action Show, TaskCompletionSource<Task> Done) item;
                lock (_gate)
                {
                    if (!_pending.TryDequeue(out item)) return;
                }
                try { item.Done.TrySetResult(Shown(item.Show)); }
                catch (Exception error) { item.Done.TrySetException(error); }
            }
        }

        // WebUI's wait returns once every shown window has closed.
        private void WebUiClosed()
        {
            TaskCompletionSource closed;
            lock (_gate)
            {
                _waiting = false;
                _shown = 0;
                closed = _webUiClosed;
                _webUiClosed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            closed.TrySetResult();
        }
    }
}
