using System.Collections.Immutable;
using System.Text;
using RunicArtifex.Platform;
using RunicArtifex.Desktop.Internal;

namespace RunicArtifex.Desktop;

/// <summary>Owns content, capabilities, sessions, requests, and optional presentations for one namespace.</summary>
public sealed class DesktopSurface : IAsyncDisposable, Internal.IWindowCloseDrain
{
    private const string ConnectionTimeoutCode = "presentation-connection-timeout";
    private const string ConnectionTimeoutMessage =
        "The presentation opened, but its page did not connect before the connection timeout.";
    private const string BrowserHandedOffCode = "presentation-browser-handed-off";
    private const string BrowserHandedOffMessage =
        "The browser handed off to another process and no window connected before the connection timeout.";

    private readonly DesktopHost _host;
    private readonly Guid _id;
    private readonly WebUiWindow _engine;
    private readonly Internal.PresentationHostCore? _isolatedCore;
    // The surface's own embedded-window factory, or null for the host's DesktopHostOptions.WindowHostFactory.
    private readonly IDesktopWindowHostFactory? _windowHostFactory;
    private readonly SemaphoreSlim _windowGate = new(1, 1);
    private DesktopWindow? _window;
    private int _disposed;

    internal DesktopSurface(
        DesktopHost host,
        Guid id,
        WebUiWindow engine,
        Internal.PresentationHostCore? isolatedCore,
        IDesktopWindowHostFactory? windowHostFactory = null)
    {
        _host = host;
        _id = id;
        _engine = engine;
        _isolatedCore = isolatedCore;
        _windowHostFactory = windowHostFactory;
    }

    /// <summary>Gets the surface URL.</summary>
    public Uri Url => _engine.Url ?? throw new ObjectDisposedException(nameof(DesktopSurface));

    // The one-time address a host application's window opens this surface with in rax-host/1 hosted mode
    // (WebUiWindow.BeginHostedLaunch).
    // connection completes after the page's Connected event.
    internal Uri BeginHostedLaunch(out Task connection)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _engine.BeginHostedLaunch(out connection);
    }

    // sdk#864, P1a: the side panel's page connection slot (WebUiWindow.OpenPanelSlot): a second page of this surface
    // that connects to the same window as its page. Opening returns the panel credential for the panel view's
    // document-start script (SidePanelDocumentStartScript); closing revokes it and disconnects the panel's page.
    internal string OpenSidePanelSlot()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _engine.OpenPanelSlot();
    }

    internal bool CloseSidePanelSlot() => _engine.ClosePanelSlot();

    internal string? SidePanelDocumentStartScript => _engine.CreatePanelDocumentStartScript();

    internal string? SidePanelCredential => _engine.PanelCredential;

    // Diagnostics: the slots of the window's connected pages.
    internal string DescribeConnectedSlots() => _engine.DescribeConnectedSlots();

    // rax-host/1 region/1: the window shows in a region of a host page, in a frame (WebUiWindow.EnterRegionMode).
    internal void EnterRegionMode()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        _engine.EnterRegionMode();
    }

    // rax-host/1 region-attach: a new frame launch address for a frame of embedder (WebUiWindow.BeginFrameLaunchAsync).
    internal Task<DesktopFrameLaunch> BeginFrameLaunchAsync(string embedder, bool allowSameSite, bool measuresHeight,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _engine.BeginFrameLaunchAsync(embedder, allowSameSite, measuresHeight, cancellationToken);
    }

    // rax-host/1 region-detach: the frame's code and token are revoked and its page disconnected.
    internal void EndFrameLaunch()
    {
        if (Volatile.Read(ref _disposed) == 0) _engine.EndFrameLaunch();
    }

    // rax-host/1 region-component/1: a new component token for a component in the host page of embedder
    // (WebUiWindow.BeginComponentAsync).
    internal Task<DesktopComponentLaunch> BeginComponentAsync(string embedder, bool allowSameSite, bool browser,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _engine.BeginComponentAsync(embedder, allowSameSite, browser, cancellationToken);
    }

    // rax-host/1 region-detach of a component: its token is revoked and its page disconnected.
    internal void EndComponent()
    {
        if (Volatile.Read(ref _disposed) == 0) _engine.EndComponent();
    }

    // rax-host/1 region-focus enter: the frame's page focuses an element; false without a connected page.
    internal Task<bool> FocusFrameAsync(string direction, CancellationToken cancellationToken) =>
        Volatile.Read(ref _disposed) != 0 ? Task.FromResult(false) : _engine.FocusFrameAsync(direction, cancellationToken);

    // What the frame's page reports of itself: its title and content height.
    internal event Action<DesktopFrameReport>? FrameReported
    {
        add => _engine.FrameReported += value;
        remove => _engine.FrameReported -= value;
    }

    // A launch conflict revoked the frame token.
    internal event Action? FrameRevoked
    {
        add => _engine.FrameRevoked += value;
        remove => _engine.FrameRevoked -= value;
    }

    /// <summary>Registers or replaces a named presentation capability.</summary>
    /// <remarks>
    /// Each browser connection admits one invocation or connection event at a time, but only until the
    /// handler first awaits an incomplete task. The rest of the handler can run concurrently with other
    /// invocations and connection events, so a long wait leaves Cancel and other control calls available.
    /// Invocations are not guaranteed to start in arrival order, and replies are sent as handlers complete.
    /// A handler that needs exclusive access across awaits must serialize itself, for example with a
    /// <see cref="SemaphoreSlim"/>. <see cref="PresentationEventKind.Disconnected"/> follows the completion
    /// of every invocation the connection accepted.
    /// </remarks>
    internal PresentationCapabilityRegistration RegisterCapability(
        string capability,
        PresentationCapabilityHandler handler)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        ArgumentNullException.ThrowIfNull(handler);
        var binding = _engine.BindAsync(capability, async (webUiEvent, token) =>
        {
            var invocation = new PresentationInvocation(this, webUiEvent);
            try
            {
                return (await handler(invocation, token).ConfigureAwait(false))
                    .ToCompatibilityResult();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                _host.Report(new DesktopDiagnostic(
                    DesktopErrorCategory.OperationFailed,
                    "capability-failed",
                    "The presentation capability failed.",
                    Retryable: false,
                    CorrelationId: invocation.CorrelationId));
                return WebUiResult.None;
            }
        });
        return new PresentationCapabilityRegistration(binding);
    }

    /// <summary>Observes the pages that connect to this surface and disconnect from it.</summary>
    /// <param name="handler">Called for each event, on a thread-pool thread.</param>
    /// <returns>A subscription; dispose it to stop observing.</returns>
    /// <remarks>
    /// A page connects once it has authenticated with the surface's session credential. The events of one page run
    /// one at a time, <see cref="DesktopConnectionEventKind.Connected"/> before
    /// <see cref="DesktopConnectionEventKind.Disconnected"/>, and its disconnection follows every call of that page
    /// the surface accepted, such as a Bridge call of Runic Artifex Windows and Views. Every subscription receives every
    /// event, in subscription order. Subscribing does not change how the page navigates or reloads. With
    /// <see cref="DesktopHostOptions.WaitForConnection"/>, opening the window returns after its page's
    /// <see cref="DesktopConnectionEventKind.Connected"/> handlers, so a handler must not wait for that open.
    /// </remarks>
    public IDisposable SubscribeConnectionEvents(Action<DesktopConnectionEvent> handler)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentNullException.ThrowIfNull(handler);
        return _engine.ObserveConnections(webUiEvent => handler(new DesktopConnectionEvent(this, webUiEvent)));
    }

    // The admitted Origin of the connected page whose DesktopConnectionEvent.SessionId this is, or null: the origin a page
    // has in the browser, such as a development server's, which a region's frame must name as its embedder (region/1).
    internal string? ConnectionOrigin(ulong sessionId) => _engine.ConnectionOrigin(sessionId);

    /// <summary>Gets the number of pages connected to this surface.</summary>
    /// <remarks>
    /// A page counts from its <see cref="DesktopConnectionEventKind.Connected"/> event until its
    /// <see cref="DesktopConnectionEventKind.Disconnected"/> event, and a handler of either event already sees the count
    /// with that change. A window's page, every tab of a served surface and each reload count separately. A reload
    /// can disconnect before or after the reloaded page connects, so the count can drop to zero for a moment: to
    /// end serving when the last browser tab closes, wait a short time after it reaches zero and check again.
    /// </remarks>
    public int ConnectionCount => _engine.ConnectedSessionCount;

    /// <summary>Opens this surface in one installed browser or embedded WebView.</summary>
    /// <remarks>
    /// On Windows, a WebView2 window that is not ready within about 1.5 seconds is shown before its page, with a loading
    /// indicator, and the WebView takes its place once it exists. A user who closes the window then has closed it: this
    /// method returns the window with <see cref="DesktopWindow.IsOpen"/> false, and no fallback opens.
    /// </remarks>
    public async ValueTask<DesktopWindow> OpenWindowAsync(
        DesktopWindowOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var configured = (options ?? new DesktopWindowOptions()).WithPlacementApplied();
        DesktopWindow window;
        await _windowGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (_window is { IsOpen: true })
            {
                throw new InvalidOperationException("This surface already has an open window presentation.");
            }

            ValidateWindowOptions(configured);
            RequireCloseConfirmationSupport(configured);
            var chain = PresentationChain(configured);
            // A hosted application's page is shown only in an embedded window, with the host session's own data store:
            // an installed browser would send it the user's cookies (host-protocol.md, Page admission).
            if (_engine.HostedDataStore is not null && chain is not [BrowserKind.Embedded])
                throw new ArgumentException("A hosted application's window opens only in an embedded window, without fallbacks.", nameof(options));
            ApplyWindowOptions(configured);
            var requestedBrowser = configured.Browser;
            var actualBrowser = chain[0];
            var fellBack = false;
            List<DesktopPresentationAttempt>? attempts = chain.Count > 1 ? [] : null;
            var withheld = false;
            for (var index = 0; ; index++)
            {
                var candidate = chain[index];
                try
                {
                    if (index > 0)
                    {
                        // An installed browser cannot honour the grants or close confirmation of the preferred
                        // presentation; an embedded fallback can.
                        var browserFallback = candidate != BrowserKind.Embedded;
                        _engine.SetAllowedPermissions(browserFallback ? DesktopPermissionGrant.None : configured.AllowedPermissions);
                        _engine.SetCloseConfirmation(browserFallback ? null : AskingOwnedWindows(configured.ConfirmCloseAsync));
                        if (browserFallback && !withheld)
                        {
                            withheld = true;
                            var correlationId = attempts![^1].Failure.CorrelationId;
                            WithholdGrantsFromFallback(configured, correlationId);
                            WithholdCloseConfirmationFromFallback(configured, correlationId);
                        }
                    }
                    await OpenCheckedAsync(candidate, cancellationToken).ConfigureAwait(false);
                    actualBrowser = candidate;
                    fellBack = index > 0;
                    break;
                }
                // The user closed the window while it was opening, such as a WebView2 window showing its loading
                // surface: the window is returned closed, as if it had opened and been closed, and no fallback opens.
                catch (Internal.WindowClosedWhileOpeningException)
                {
                    actualBrowser = candidate;
                    fellBack = index > 0;
                    break;
                }
                // A presentation that opened but never connected is not
                // unavailable: the next one would load the same frontend, so report it.
                catch (DesktopException exception) when (
                    attempts is not null && exception.Code is not (ConnectionTimeoutCode or BrowserHandedOffCode))
                {
                    attempts.Add(new DesktopPresentationAttempt(candidate, exception));
                    if (index == chain.Count - 1) throw new DesktopPresentationException(attempts);
                    _host.Report(new DesktopDiagnostic(
                        DesktopErrorCategory.Unavailable,
                        candidate == BrowserKind.Embedded ? "embedded-presentation-fallback" : "presentation-fallback",
                        candidate == BrowserKind.Embedded
                            ? "The embedded presentation was unavailable; the explicit fallback will be used."
                            : $"The {candidate} presentation was unavailable; the next fallback will be used.",
                        Retryable: true,
                        exception.CorrelationId,
                        FallbackRemediation(candidate, exception))
                    {
                        Severity = DesktopDiagnosticSeverity.Warning,
                    });
                }
            }

            // A concrete installed browser was selected successfully once its
            // process launched. Its process can exit before this async method
            // observes CurrentBrowser, which is intentionally reset during
            // cleanup; keep the presentation snapshot observable instead of
            // degrading it to Any because of that scheduling race.
            if (actualBrowser is BrowserKind.Any or BrowserKind.ChromiumBased)
            {
                actualBrowser = FromCompatibilityBrowser(_engine.CurrentBrowser);
            }
            window = new DesktopWindow(this, _engine, requestedBrowser, actualBrowser, fellBack);
            // sdk#1455: the one report of the options a fallback ignores, now that it opened.
            if (fellBack)
                _host.ReportFallbackOpened(chain[0], actualBrowser, _host.FallbackIgnoredOptions(configured, actualBrowser, _windowHostFactory));
            // DesktopWindowOptions.CloseDrainAsync (sdk#900): an embedded window that can refuse a close stays open while it
            // drains; any other drains after it is gone, with a warning.
            if (configured.CloseDrainAsync is { } closeDrain)
            {
                var visible = actualBrowser == BrowserKind.Embedded && _engine.HasCloseConfirmation;
                window.UseCloseDrain(closeDrain, visible);
                if (!visible) ReportCloseDrainUnavailable(actualBrowser, fellBack);
            }
            // The window's own confirmation, which its owner's close asks before its owner's (ConfirmOwnedAsync).
            if (actualBrowser == BrowserKind.Embedded && _engine.HasCloseConfirmation) window.OwnConfirmation = configured.ConfirmCloseAsync;
            window.InitializeColorScheme(configured.ColorScheme,
                fromApplication: configured.ColorScheme == DesktopColorScheme.NoPreference && _host.ColorScheme != DesktopColorScheme.NoPreference);
            window.InitializeLayoutDirection(configured.LayoutDirection);
            _window = window;
            // Once published, so the window reports itself open. An embedded window that received its owner: it closes, hides and shows with a DesktopWindow owner.
            if (actualBrowser == BrowserKind.Embedded && configured.Owner is { } owner && _engine.OpenedOwnerHandle != 0 &&
                window.Capabilities.HasFlag(DesktopWindowCapabilities.Ownership))
            {
                window.AttachOwner(owner, configured.Modality);
            }
        }
        finally
        {
            _windowGate.Release();
        }
        // A shutdown requested while this window opened closes it too. The gate release orders this check after
        // the window was published, so either the shutdown sees the window or the window sees the shutdown.
        if (_host.IsShutdownRequested) await window.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        return window;
    }

    /// <summary>Runs JavaScript in every authenticated presentation session.</summary>
    // The language of the pages the surface serves itself (WebUiWindow.PageLanguage): the window locale, which
    // RunicArtifex.Application.Views.Desktop sets.
    internal string? PageLanguage
    {
        get => _engine.PageLanguage;
        set => _engine.PageLanguage = value;
    }

    internal Task RunJavaScriptAsync(string script, CancellationToken cancellationToken = default) =>
        _engine.RunJavaScriptAsync(script, cancellationToken);

    /// <summary>Pushes one Views message to every authenticated presentation session.</summary>
    /// <remarks>
    /// The message travels as data to the served bridge script, not as script, so a policy without
    /// <c>'unsafe-eval'</c> allows it. The bridge script hands its text to the listeners of
    /// <c>globalThis.__raxDesktopViews</c>. The packets are built before this returns.
    /// </remarks>
    internal Task PushViewsMessageAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken = default) =>
        _engine.PushViewsMessageAsync(message, cancellationToken);

    /// <summary>Pushes one Views message to the presentation session of one connection.</summary>
    /// <returns>False when the connection (<see cref="PresentationSession.Id"/>) is not open.</returns>
    internal Task<bool> PushViewsMessageAsync(ulong connectionId, ReadOnlyMemory<byte> message,
        CancellationToken cancellationToken = default) =>
        _engine.PushViewsMessageAsync(checked((nuint)connectionId), message, cancellationToken);

    /// <summary>Runs JavaScript and returns its string result from an authenticated presentation session.</summary>
    /// <param name="script">The script; its <c>return</c> value is the result.</param>
    /// <param name="cancellationToken">Cancels waiting for the result. To wait for a limited time, pass a token from a
    /// <see cref="CancellationTokenSource"/> created with a delay.</param>
    /// <returns>The whole result.</returns>
    /// <remarks>
    /// The script runs in one authenticated session. While several are connected, such as browser tabs of a served
    /// surface, which one answers is not specified. A result is never cut: one larger than 16 MiB of UTF-8 fails
    /// instead. Typical callers are in-process tests of an embedded View and an application asking its page before
    /// it closes. The page evaluates the script with the <c>Function</c> constructor, so a
    /// <see cref="DesktopSurfaceOptions.ContentSecurityPolicy"/> without <c>'unsafe-eval'</c> refuses it, and the call
    /// fails with <see cref="InvalidOperationException"/>.
    /// </remarks>
    /// <exception cref="DesktopException">The result is larger than 16 MiB
    /// (<see cref="DesktopErrorCategory.LimitExceeded"/>, code <c>script-result-too-large</c>).</exception>
    /// <exception cref="InvalidOperationException">No authenticated session is connected, or the script failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask<string> ExecuteJavaScriptAsync(string script, CancellationToken cancellationToken = default) =>
        new(_engine.ExecuteJavaScriptAsync(script, timeout: null, MaximumScriptResultBytes, cancellationToken));

    // The largest result ExecuteJavaScriptAsync returns, in UTF-8 bytes; documented on the method.
    internal const int MaximumScriptResultBytes = 16 * 1024 * 1024;

    /// <summary>Navigates every authenticated presentation session.</summary>
    internal Task NavigateAsync(string url, CancellationToken cancellationToken = default) =>
        _engine.NavigateAsync(url, cancellationToken);

    /// <summary>
    /// Navigates the open embedded window of this surface through its native WebView, without a page connection.
    /// False when the surface has no open embedded window.
    /// </summary>
    internal Task<bool> NavigateWindowAsync(Uri url, CancellationToken cancellationToken = default) =>
        _engine.NavigateEmbeddedWindowAsync(url, cancellationToken);

    /// <summary>Sends opaque bytes to every authenticated presentation session.</summary>
    internal Task SendAsync(
        string function,
        ReadOnlyMemory<byte> data,
        CancellationToken cancellationToken = default) =>
        _engine.SendRawAsync(function, data, cancellationToken);

    /// <summary>Closes the surface without stopping a listener shared by other surfaces.</summary>
    public ValueTask CloseAsync(CancellationToken cancellationToken = default)
    {
        var close = DisposeCoreAsync(detach: true, cancellationToken);
        return _engine.IsExecutingCallback ? ValueTask.CompletedTask : new ValueTask(close);
    }

    /// <inheritdoc />
    /// <remarks>
    /// From a capability or event callback, disposal continues after the callback returns:
    /// teardown waits for that callback's session to finish its disconnection event.
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        var dispose = DisposeCoreAsync(detach: true, CancellationToken.None);
        GC.SuppressFinalize(this);
        return _engine.IsExecutingCallback ? ValueTask.CompletedTask : new ValueTask(dispose);
    }

    internal ValueTask DisposeFromHostAsync() => new(DisposeCoreAsync(detach: false, CancellationToken.None));

    internal bool IsExecutingCallback => _engine.IsExecutingCallback;

    // blobs/1: serves the surface's blob and upload requests (WebUiWindow.BlobsPath and UploadPath) through handler,
    // after the window admitted them, until the result is disposed.
    internal IDisposable ServeBlobs(Func<Internal.PresentationExchange, string?, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        _engine.SetBlobHandler(handler);
        return new BlobLease(_engine, handler);
    }

    // The base URL that the surface's page requests from, or null before the surface is attached or after it closed:
    // the surface URL, or in region mode the listener of the frame or component that shows it (blobs/1 addresses).
    internal Uri? CurrentUrl => _engine.Url is null ? null : _engine.PageUrl;

    // region-component/1: lets the host page at embedder load the surface's component build (WebUiWindow.ComponentPath)
    // with CORS, or, with null, refuses it to everyone.
    internal void SetComponentEmbedder(Uri? embedder) => _engine.SetComponentEmbedder(embedder);

    private sealed class BlobLease(WebUiWindow engine, Func<Internal.PresentationExchange, string?, Task> handler) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) engine.ClearBlobHandler(handler);
        }
    }

    // Child presentation adapters use this to retire their borrowed-model session on unload.
    internal event EventHandler? PresentationClosed
    {
        add => _engine.PresentationClosed += value;
        remove => _engine.PresentationClosed -= value;
    }

    internal bool IsCurrentWindow(DesktopWindow window) => ReferenceEquals(Volatile.Read(ref _window), window);

    // The monitors of the host that owns this surface.
    internal RunicArtifex.Platform.IDesktopMonitors Monitors => _host.Monitors;

    internal async ValueTask RunWindowOperationAsync(DesktopWindow window,
        DesktopWindowCapabilities capability, Func<ValueTask> operation, CancellationToken cancellationToken)
    {
        await _windowGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            ObjectDisposedException.ThrowIf(!ReferenceEquals(_window, window) || !window.IsOpen, window);
            window.RequireCapability(capability);
            // Keep replacement behind the admitted native operation, including queued dispatch.
            await operation().ConfigureAwait(false);
        }
        finally { _windowGate.Release(); }
    }

    internal async ValueTask<bool> RequestCloseWindowAsync(DesktopWindow window, DesktopCloseReason reason, CancellationToken cancellationToken)
    {
        Task<bool> decision;
        await _windowGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _disposed) != 0 || !ReferenceEquals(_window, window) || !window.IsOpen) return true;
            if (!_engine.HasCloseConfirmation)
            {
                await _engine.ClosePresentationAsync().ConfigureAwait(false);
                _window = null;
                return true;
            }
            decision = _engine.RequestCloseAsync(reason, cancellationToken);
        }
        finally
        {
            _windowGate.Release();
        }
        // The application's decision must not hold the gate needed by forced shutdown.
        return await decision.ConfigureAwait(false);
    }

    // A quit asks the open window's close guard, which first asks the windows it owns; a window without one closes with
    // the shutdown that follows, after the windows it owns were asked. An owned window is asked through its owner.
    internal async ValueTask<bool> ConfirmCloseForQuitAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _window) is not { IsOpen: true } window || window.Owner?.Window is not null) return true;
        if (_engine.HasCloseConfirmation) return await RequestCloseWindowAsync(window, DesktopCloseReason.Quit, cancellationToken).ConfigureAwait(false);
        return await window.ConfirmOwnedAsync(cancellationToken).ConfigureAwait(false);
    }

    // Force-closes the current window for a host shutdown. It does not wait for the gate: a window that is still
    // opening checks the shutdown itself once it is published.
    internal ValueTask CloseWindowForShutdownAsync() =>
        Volatile.Read(ref _window) is { } window ? window.CloseAsync() : ValueTask.CompletedTask;

    // The current window drains before the shutdown closes it (DesktopWindowOptions.CloseDrainAsync): it is open, or it
    // is a browser's that drains after it closed.
    internal DesktopWindow? DrainingWindowForShutdown() =>
        Volatile.Read(ref _window) is { HasCloseDrain: true } window && (window.IsOpen || window.IsDraining) ? window : null;

    internal bool IsShuttingDown => _host.IsShutdownRequested;

    // The close controller's drain (IWindowCloseDrain): the current window's.
    bool Internal.IWindowCloseDrain.IsDraining => Volatile.Read(ref _window)?.IsDraining == true;

    Task Internal.IWindowCloseDrain.DrainAsync(DesktopCloseReason reason) =>
        Volatile.Read(ref _window)?.DrainAsync(reason) ?? Task.CompletedTask;

    // A presentation that cannot refuse a close cannot keep its window open while it drains.
    private void ReportCloseDrainUnavailable(BrowserKind browser, bool fellBack) =>
        _host.ReportConfiguration(Internal.DesktopWindowOptionValidation.CloseDrainUnavailable(
            browser == BrowserKind.Embedded ? "The embedded window's host" : fellBack ? "The browser fallback" : $"The {browser} browser")
        with
        {
            CorrelationId = Guid.NewGuid().ToString("N"),
        });

    // A window's own scheme, else the application's (DesktopHost.ColorScheme).
    internal DesktopColorScheme EffectiveColorScheme(DesktopColorScheme own) =>
        own != DesktopColorScheme.NoPreference ? own : _host.ColorScheme;

    // DesktopHost.SetColorSchemeAsync: the current embedded window follows the application's scheme unless it has its
    // own and it is its alone; the next window opens with it (ApplyWindowOptions). Returns the shared scope it set.
    internal async ValueTask<string?> ApplyApplicationColorSchemeAsync(bool shared, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _window) is not { IsOpen: true } window) return null;
        try
        {
            return await window.ApplyApplicationColorSchemeAsync(shared, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidOperationException or ObjectDisposedException && !window.IsOpen)
        {
            // The window closed meanwhile.
            return null;
        }
    }

    // The current window, for the shared color schemes.
    internal DesktopWindow? CurrentWindow => Volatile.Read(ref _window);

    // The host that created this surface, for RunicArtifex.Application.Views.Desktop (DesktopWindowLocality).
    internal DesktopHost Host => _host;

    internal DesktopColorScheme SharedColorScheme(string scope) => _host.SharedColorScheme(scope);

    internal void SharedColorSchemeApplied(string scope, DesktopColorScheme colorScheme) => _host.SharedColorSchemeApplied(scope, colorScheme);

    // DesktopHost.SetSpellCheckingLanguagesAsync: the current embedded window applies them; a window that is opening
    // applies them once it is open (WebUiWindow), and one that closes meanwhile needs none.
    internal async ValueTask ApplySpellCheckingLanguagesAsync(IReadOnlyList<string> languages, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _window) is not { IsOpen: true } window) return;
        try
        {
            await _engine.SetEmbeddedSpellCheckingLanguagesAsync(languages, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is InvalidOperationException or ObjectDisposedException && !window.IsOpen)
        {
            // The window closed meanwhile.
        }
    }

    internal async ValueTask CloseWindowAsync(DesktopWindow window)
    {
        await _windowGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (ReferenceEquals(_window, window))
            {
                await _engine.ClosePresentationAsync().ConfigureAwait(false);
                _window = null;
            }
        }
        finally
        {
            _windowGate.Release();
        }
    }

    private async Task DisposeCoreAsync(bool detach, CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        // Disposing the surface or its host ends a window's close drain (DesktopWindowOptions.CloseDrainAsync).
        Volatile.Read(ref _window)?.EndDrain();

        // Reject new admission first, then drain admitted mutations before native teardown.
        // Native release callbacks use the owner's dispatcher directly and do not acquire this gate.
        await _windowGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            await _engine.CloseAsync(cancellationToken).ConfigureAwait(false);
            await _engine.DisposeAsync().ConfigureAwait(false);
            if (_isolatedCore is not null)
            {
                await _isolatedCore.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _window = null;
            // Queued callers still need to acquire, observe disposal, and release. This
            // managed semaphore has no allocated wait handle and can be collected with the surface.
            _windowGate.Release();
            if (detach)
            {
                _host.Detach(_id);
            }
        }
    }

    // The native window size of a DesktopWindowOptions value: a positive number of pixels.
    private static uint WindowSize(int value, string name)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, name);
        return (uint)value;
    }

    private void ApplyWindowOptions(DesktopWindowOptions options)
    {
        _engine.ResetDesktopPresentationOptions();
        _engine.SetSize(WindowSize(options.Width, nameof(options.Width)), WindowSize(options.Height, nameof(options.Height)));
        if (options.MinimumWidth is { } minimumWidth && options.MinimumHeight is { } minimumHeight)
        {
            _engine.SetMinimumSize(WindowSize(minimumWidth, nameof(options.MinimumWidth)),
                WindowSize(minimumHeight, nameof(options.MinimumHeight)));
        }
        if (options.X is { } x && options.Y is { } y)
        {
            _engine.SetPosition(x, y);
        }
        if (options.Centered)
        {
            _engine.Center();
        }
        if (options.Placement is { } placement)
        {
            _engine.SetPlacement(placement);
        }
        _engine.SetResizable(options.Resizable);
        _engine.SetFrameless(options.Frameless);
        _engine.SetTransparent(options.Transparent);
        _engine.SetHidden(options.Hidden);
        _engine.SetKiosk(options.Kiosk);
        if (options.HighContrast is { } highContrast)
        {
            _engine.SetHighContrast(highContrast);
        }
        if (options.IconFile is { } iconFile)
        {
            _engine.SetIconFile(iconFile);
        }
        if (options.ProfileName is not null || options.ProfilePath is not null)
        {
            _engine.SetProfile(options.ProfileName ?? string.Empty, options.ProfilePath ?? string.Empty);
        }
        if (options.ProxyServer is { } proxy)
        {
            _engine.SetProxy(proxy);
        }
        if (options.BrowserArguments is { } arguments)
        {
            _engine.SetBrowserArguments(arguments);
        }
        _engine.SetAllowedPermissions(options.AllowedPermissions);
        _engine.SetWebContent(options.WebContent);
        _engine.SetCloseConfirmation(AskingOwnedWindows(options.ConfirmCloseAsync));
        _engine.SetCloseDrain(options.CloseDrainAsync is null ? null : this);
        _engine.SetMenuBarPresentation(options.MenuBarPresentation);
        _engine.SetColorScheme(EffectiveColorScheme(options.ColorScheme),
            fromApplication: options.ColorScheme == DesktopColorScheme.NoPreference && _host.ColorScheme != DesktopColorScheme.NoPreference);
        _engine.SetMonitorAndLanguage(options.MonitorId, options.LayoutDirection, options.Language);
        _engine.SetMacOS(options.MacOS);
        _engine.SetSpellChecking(options.SpellChecking);
        _engine.SetOwner(ResolveOwner(options), options.Modality);
    }

    // The owner's native handle, or zero when there is none. An owner that is not an open embedded window is ignored and
    // reported, so the window still opens (window-owner-unavailable).
    private nint ResolveOwner(DesktopWindowOptions options)
    {
        if (options.Owner is not { } owner) return 0;
        var handle = owner.ResolveHandle();
        if (handle == 0)
        {
            _host.Report(new DesktopDiagnostic(
                DesktopErrorCategory.Unavailable,
                OwnerUnavailableCode,
                "The window's owner is not an open embedded window, so the window opens without an owner.",
                Retryable: false,
                Remediation: "Open the window while its owner is open, and give it an owner shown in an embedded window.")
            {
                Severity = DesktopDiagnosticSeverity.Warning,
                Option = "DesktopWindowOptions.Owner",
            });
        }
        return handle;
    }

    internal const string OwnerUnavailableCode = "window-owner-unavailable";

    // A window's close confirmation first asks the windows it owns, innermost first (DesktopWindow.ConfirmOwnedAsync).
    private Func<CancellationToken, ValueTask<bool>>? AskingOwnedWindows(Func<CancellationToken, ValueTask<bool>>? confirm) =>
        confirm is null ? null : async cancellationToken =>
            (Volatile.Read(ref _window) is not { } window || await window.ConfirmOwnedAsync(cancellationToken).ConfigureAwait(false))
            && await confirm(cancellationToken).ConfigureAwait(false);

    // A chain is a handful of entries: a pairwise check, without a set of the enum type.
    private static bool HasRepeat(IReadOnlyList<BrowserKind> chain)
    {
        for (var index = 1; index < chain.Count; index++)
        {
            for (var earlier = 0; earlier < index; earlier++)
            {
                if (chain[earlier] == chain[index]) return true;
            }
        }
        return false;
    }

    // The presentations a window tries in order: the preferred one, then its fallbacks.
    internal static IReadOnlyList<BrowserKind> PresentationChain(DesktopWindowOptions options)
    {
        var embeddedFirst = options.PresentationPolicy == DesktopPresentationPolicy.EmbeddedThenBrowser;
        List<BrowserKind> chain = [embeddedFirst ? BrowserKind.Embedded : options.Browser];
        if (options.Fallbacks.Count > 0) chain.AddRange(options.Fallbacks);
        else if (embeddedFirst) chain.Add(options.Browser == BrowserKind.Embedded ? BrowserKind.Any : options.Browser);
        return chain;
    }

    private static string FallbackRemediation(BrowserKind browser, DesktopException exception) =>
        browser != BrowserKind.Embedded
            ? $"Install {browser} to restore this presentation, or remove it from DesktopWindowOptions.Fallbacks."
            : FallbackRemediation(exception);

    private static string FallbackRemediation(Exception exception) => exception is DesktopException { Code: var code }
        ? code switch
        {
            "linux-embedded-backend-not-selected" =>
                "Select a Linux toolkit with DesktopHostOptions.Linux.EmbeddedBackend to restore the preferred presentation.",
            "gtk4-provider-missing" =>
                "Call DesktopHostOptions.WithGtk4() from RunicArtifex.Desktop.Gtk4 to restore the GTK4 presentation.",
            _ => "Install the platform WebView prerequisite to restore the preferred presentation.",
        }
        : "Install the platform WebView prerequisite to restore the preferred presentation.";

    // A browser cannot limit a grant to the presented origin: Chromium's flag accepts capture for every
    // origin, and Firefox has no equivalent. The fallback therefore opens with the deny-by-default policy.
    private void WithholdGrantsFromFallback(DesktopWindowOptions options, string correlationId)
    {
        if (options.AllowedPermissions == DesktopPermissionGrant.None)
        {
            return;
        }
        _engine.SetAllowedPermissions(DesktopPermissionGrant.None);
        _host.ReportConfiguration(Internal.DesktopWindowOptionValidation.GrantWithheld("The browser fallback") with
        {
            CorrelationId = correlationId,
        });
    }

    // The embedded window confirms close requests; a browser fallback cannot, so it opens without confirmation.
    private void WithholdCloseConfirmationFromFallback(DesktopWindowOptions options, string correlationId)
    {
        if (options.ConfirmCloseAsync is null)
        {
            return;
        }
        _engine.SetCloseConfirmation(null);
        _host.ReportConfiguration(Internal.DesktopWindowOptionValidation.CloseConfirmationUnavailable(
            "The browser fallback", isFallback: true) with
        {
            CorrelationId = correlationId,
        });
    }

    // An explicitly selected browser cannot honour close confirmation; fail before anything opens.
    private void RequireCloseConfirmationSupport(DesktopWindowOptions options)
    {
        if (options.ConfirmCloseAsync is null || options.Browser == BrowserKind.Embedded ||
            options.PresentationPolicy == DesktopPresentationPolicy.EmbeddedThenBrowser)
        {
            return;
        }
        var diagnostic = Internal.DesktopWindowOptionValidation.CloseConfirmationUnavailable(
            $"The {options.Browser} browser", isFallback: false) with
        {
            CorrelationId = Guid.NewGuid().ToString("N"),
        };
        _host.ReportConfiguration(diagnostic);
        throw new DesktopException(
            diagnostic.Category,
            diagnostic.Code,
            diagnostic.Message + " " + diagnostic.Remediation,
            diagnostic.Retryable,
            correlationId: diagnostic.CorrelationId);
    }

    private async Task OpenCheckedAsync(BrowserKind browser, CancellationToken cancellationToken)
    {
        var availability = _host.GetPresentation(browser, _windowHostFactory);
        if (!availability.IsAvailable)
        {
            var diagnostic = availability is { Diagnostics: [var first, ..] } ? first : DesktopHost.Unavailable(browser).Diagnostics[0];
            var correlationId = Guid.NewGuid().ToString("N");
            diagnostic = diagnostic with { CorrelationId = correlationId };
            _host.Report(diagnostic);
            throw new DesktopException(
                diagnostic.Category,
                diagnostic.Code,
                diagnostic.Message,
                diagnostic.Retryable,
                correlationId: correlationId);
        }

        try
        {
            await _engine.OpenPresentationAsync(ToCompatibilityBrowser(browser), cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (DesktopException)
        {
            throw;
        }
        catch (Internal.WindowClosedWhileOpeningException)
        {
            throw;
        }
        catch (Internal.BrowserHandOffTimeoutException exception)
        {
            // A browser that restarted itself (#1097): its new copy may still open a window, so no fallback opens.
            var correlationId = Guid.NewGuid().ToString("N");
            const string remediation =
                "Check that nothing else stops the browser's new copy, or increase DesktopHostOptions.ConnectionTimeout.";
            _host.Report(new DesktopDiagnostic(
                DesktopErrorCategory.TimedOut,
                BrowserHandedOffCode,
                BrowserHandedOffMessage,
                Retryable: true,
                correlationId,
                remediation));
            throw new DesktopException(
                DesktopErrorCategory.TimedOut,
                BrowserHandedOffCode,
                BrowserHandedOffMessage,
                retryable: true,
                exception,
                correlationId);
        }
        catch (TimeoutException exception)
        {
            var correlationId = Guid.NewGuid().ToString("N");
            _host.Report(new DesktopDiagnostic(
                DesktopErrorCategory.TimedOut,
                ConnectionTimeoutCode,
                ConnectionTimeoutMessage,
                Retryable: true,
                correlationId,
                "Check that the page loads its Runic Artifex client script, or increase DesktopHostOptions.ConnectionTimeout."));
            throw new DesktopException(
                DesktopErrorCategory.TimedOut,
                ConnectionTimeoutCode,
                ConnectionTimeoutMessage,
                retryable: true,
                exception,
                correlationId);
        }
        catch (Exception exception)
        {
            var correlationId = Guid.NewGuid().ToString("N");
            _host.Report(new DesktopDiagnostic(
                DesktopErrorCategory.Unavailable,
                "presentation-start-failed",
                "The selected presentation could not be started.",
                Retryable: true,
                correlationId,
                "Run DesktopHost.Validate(windowOptions) for the missing prerequisites, install them, or select another presentation."));
            throw new DesktopException(
                DesktopErrorCategory.Unavailable,
                "presentation-start-failed",
                "The selected presentation could not be started.",
                retryable: true,
                exception,
                correlationId);
        }
    }

    internal static void ValidateWindowOptions(DesktopWindowOptions options)
    {
        const DesktopPermissionGrant supported = DesktopPermissionGrant.MediaCapture;
        if (!Enum.IsDefined(options.Browser))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Browser contains an unsupported value.");
        }
        if (!Enum.IsDefined(options.PresentationPolicy))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "PresentationPolicy contains an unsupported value.");
        }
        if (options.Fallbacks is null)
        {
            throw new ArgumentNullException(nameof(options), "Fallbacks must not be null.");
        }
        foreach (var browser in options.Fallbacks)
        {
            if (!Enum.IsDefined(browser)) throw new ArgumentOutOfRangeException(nameof(options), "Fallbacks contains an unsupported value.");
        }
        if (options.Fallbacks.Count > 0 && options.PresentationPolicy == DesktopPresentationPolicy.EmbeddedThenBrowser &&
            options.Browser != BrowserKind.Embedded)
        {
            throw new ArgumentException(
                "Fallbacks replaces the EmbeddedThenBrowser fallback browser: set Browser to BrowserKind.Embedded, or list the browser in Fallbacks.",
                nameof(options));
        }
        var chain = PresentationChain(options);
        if (HasRepeat(chain))
        {
            throw new ArgumentException("Fallbacks must not repeat the first presentation or another entry.", nameof(options));
        }
        if (!Enum.IsDefined(options.MenuBarPresentation))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MenuBarPresentation contains an unsupported value.");
        }
        if (!Enum.IsDefined(options.ColorScheme))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "ColorScheme contains an unsupported value.");
        }
        if (!Enum.IsDefined(options.Modality))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Modality contains an unsupported value.");
        }
        if (options.Modality != DesktopWindowModality.None && options.Owner is null)
        {
            throw new ArgumentException("A window-modal window needs an Owner: set Owner, or Modality to None.", nameof(options));
        }
        if ((options.AllowedPermissions & ~supported) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "AllowedPermissions contains an unsupported value.");
        }
        if (options.WebContent is null)
        {
            throw new ArgumentNullException(nameof(options), "WebContent must not be null.");
        }
        if (!Enum.IsDefined(options.WebContent.ExternalNavigation))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "WebContent.ExternalNavigation contains an unsupported value.");
        }
        if (options.Width <= 0 || options.Height <= 0 || options.MinimumWidth <= 0 || options.MinimumHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options),
                "Width, Height, MinimumWidth and MinimumHeight must be positive numbers of pixels.");
        }
        if (!Enum.IsDefined(options.LayoutDirection))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "LayoutDirection contains an unsupported value.");
        }
        if (options.MonitorId is { } monitor && (monitor.Length == 0 || monitor.Contains('\0')))
        {
            throw new ArgumentException("Monitor must be a monitor identifier from DesktopHost.Monitors, or null.", nameof(options));
        }
        if (options.Language is { } language && !IsLanguageTag(language))
        {
            throw new ArgumentException(
                "Language must be a BCP 47 language tag such as en-US or ar-EG: letters and digits in subtags of 1 to 8, joined by hyphens.",
                nameof(options));
        }
        if (options.MacOS is null)
        {
            throw new ArgumentNullException(nameof(options), "MacOS must not be null.");
        }
        if (!Enum.IsDefined(options.MacOS.TitleBar))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MacOS.TitleBar contains an unsupported value.");
        }
        if (options.MacOS.TrafficLightPosition is { } trafficLights && (trafficLights.X < 0 || trafficLights.Y < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MacOS.TrafficLightPosition must not have a negative coordinate.");
        }
    }

    // The shape of a BCP 47 tag: a 2-3 or 5-8 letter primary subtag (or i/x) and subtags of 1 to 8 letters and digits.
    internal static bool IsLanguageTag(string tag)
    {
        if (tag.Length is 0 or > 85) return false;
        var subtags = tag.Split('-');
        for (var index = 0; index < subtags.Length; index++)
        {
            var subtag = subtags[index];
            if (subtag.Length is 0 or > 8 || !All(subtag, char.IsAsciiLetterOrDigit)) return false;
            if (index == 0 && (!All(subtag, char.IsAsciiLetter) || subtag.Length is 4 || subtag.Length == 1 && subtag is not ("i" or "x" or "I" or "X")))
                return false;
        }
        return true;

        static bool All(string subtag, Func<char, bool> test)
        {
            foreach (var character in subtag)
            {
                if (!test(character)) return false;
            }
            return true;
        }
    }

    private static WebUiBrowser ToCompatibilityBrowser(BrowserKind browser) => browser switch
    {
        BrowserKind.Any => WebUiBrowser.AnyBrowser,
        BrowserKind.Chrome => WebUiBrowser.Chrome,
        BrowserKind.Firefox => WebUiBrowser.Firefox,
        BrowserKind.Edge => WebUiBrowser.Edge,
        BrowserKind.Safari => WebUiBrowser.Safari,
        BrowserKind.Chromium => WebUiBrowser.Chromium,
        BrowserKind.Opera => WebUiBrowser.Opera,
        BrowserKind.Brave => WebUiBrowser.Brave,
        BrowserKind.Vivaldi => WebUiBrowser.Vivaldi,
        BrowserKind.Epic => WebUiBrowser.Epic,
        BrowserKind.Yandex => WebUiBrowser.Yandex,
        BrowserKind.ChromiumBased => WebUiBrowser.ChromiumBased,
        BrowserKind.Embedded => WebUiBrowser.WebView,
        _ => throw new ArgumentOutOfRangeException(nameof(browser)),
    };

    private static BrowserKind FromCompatibilityBrowser(WebUiBrowser browser) => browser switch
    {
        WebUiBrowser.Chrome => BrowserKind.Chrome,
        WebUiBrowser.Firefox => BrowserKind.Firefox,
        WebUiBrowser.Edge => BrowserKind.Edge,
        WebUiBrowser.Safari => BrowserKind.Safari,
        WebUiBrowser.Chromium => BrowserKind.Chromium,
        WebUiBrowser.Opera => BrowserKind.Opera,
        WebUiBrowser.Brave => BrowserKind.Brave,
        WebUiBrowser.Vivaldi => BrowserKind.Vivaldi,
        WebUiBrowser.Epic => BrowserKind.Epic,
        WebUiBrowser.Yandex => BrowserKind.Yandex,
        WebUiBrowser.WebView => BrowserKind.Embedded,
        _ => BrowserKind.Any,
    };
}

/// <summary>Represents one installed-browser or embedded-WebView presentation of a surface.</summary>
public sealed partial class DesktopWindow : IAsyncDisposable
{
    private readonly DesktopSurface _surface;
    private readonly WebUiWindow _engine;
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _disposed;
    private DesktopWindowState? _state;
    private DesktopWindowState? _raisedState;
    private int _stateSignaled;
    private int _stateDispatching;
    private readonly object? _stateSource;

    // region/1: routes the frame of a region attached in this window's page to the region's guest until the result is
    // disposed (Internal.RegionFrames); null when this window's host routes none, such as an installed browser or a
    // window host of the application's own.
    internal IDisposable? AttachRegionFrame(Internal.RegionFrameRoute route) =>
        _engine.SupportsRegionFrames ? _engine.RegionFrames.Add(route) : null;

    // The surface that opened this window, for RunicArtifex.Application.Views.Desktop (DesktopPlatformServices.AttachWindowServices).
    internal DesktopSurface Surface => _surface;

    internal DesktopWindow(
        DesktopSurface surface,
        WebUiWindow engine,
        BrowserKind requestedBrowser,
        BrowserKind browser,
        bool fellBack)
    {
        _surface = surface;
        _engine = engine;
        RequestedBrowser = requestedBrowser;
        Browser = browser;
        IsFallback = fellBack;
        if (browser == BrowserKind.Embedded)
        {
            // The window may have reported its state while it opened, before this object existed.
            _stateSource = _engine.EmbeddedHostIdentity;
            _engine.EmbeddedWindowStateChanged += OnEngineStateChanged;
            _engine.EmbeddedFilesDropped += OnEngineFilesDropped;
            _engine.EmbeddedMenuBarPlacementChanged += OnEngineMenuBarPlacementChanged;
            _engine.EmbeddedWindowActivityChanged += OnEngineActivityChanged;
            _engine.PresentationClosed += OnEnginePresentationClosed;
            _state = _engine.EmbeddedWindowState;
            _raisedState = _state;
            _activity = _engine.EmbeddedWindowActivity;
            _raisedActivity = _activity;
        }
    }

    /// <summary>
    /// Gets the window's bounds, maximized and full-screen state as the window last reported them, also after it has
    /// closed; <see langword="null"/> when the presentation reports none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An embedded window whose <see cref="Capabilities"/> include <see cref="DesktopWindowCapabilities.State"/>
    /// reports its state when it opens and after every move, resize, maximize, restore and full-screen change. An
    /// installed browser and a custom window host that does not implement <see cref="IDesktopWindowStateHost"/> report
    /// none. Reading it is cheap and does not reach the native window.
    /// </para>
    /// <para>
    /// The value stays readable after the window has closed and is then the last state before closing, so an
    /// application saves <see cref="DesktopWindowState.Placement"/> after <see cref="WaitForCloseAsync"/> returns and
    /// restores it with <see cref="DesktopWindowOptions.Placement"/>. The units differ per platform; see
    /// <see cref="DesktopWindowState"/>.
    /// </para>
    /// </remarks>
    public DesktopWindowState? State => Volatile.Read(ref _state);

    /// <summary>Occurs after the window's <see cref="State"/> has changed.</summary>
    /// <remarks>
    /// Raised on the thread pool, never on the window's native thread and never concurrently. While the user drags or
    /// resizes the window, changes that arrive faster than the handlers run are combined, so a handler sees the latest
    /// state, not every intermediate one. A handler that throws is logged (event 3011, <c>WindowStateHandlerFailed</c>)
    /// and does not stop later events. No event is raised after the window has closed or was replaced.
    /// </remarks>
    public event EventHandler<DesktopWindowStateChangedEventArgs>? StateChanged;

    private bool AcceptsState => Volatile.Read(ref _disposed) == 0 && _surface.IsCurrentWindow(this);

    private void OnEngineStateChanged(object host, DesktopWindowState state)
    {
        // The engine lives as long as the surface and may later present a replacement window; this object keeps
        // the last state of its own window only.
        if (!ReferenceEquals(host, _stateSource))
        {
            _engine.EmbeddedWindowStateChanged -= OnEngineStateChanged;
            _engine.EmbeddedFilesDropped -= OnEngineFilesDropped;
            _engine.EmbeddedMenuBarPlacementChanged -= OnEngineMenuBarPlacementChanged;
            _engine.EmbeddedWindowActivityChanged -= OnEngineActivityChanged;
            return;
        }
        Volatile.Write(ref _state, state);
        if (Interlocked.Exchange(ref _stateSignaled, 1) == 0 && Interlocked.CompareExchange(ref _stateDispatching, 1, 0) == 0)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static window => window.DispatchStateChanged(), this, preferLocal: false);
        }
    }

    private DesktopWindowActivity? _activity;
    private DesktopWindowActivity? _raisedActivity;
    // Every report in order: a change the window reverts before the handlers run, such as a hide and a show, still
    // raises its own event (#1014). Reading only the latest report raised nothing for it.
    private readonly System.Collections.Concurrent.ConcurrentQueue<DesktopWindowActivity> _activityReports = new();
    private int _activityDispatching;

    /// <summary>
    /// Gets whether the window is active, minimized and visible, as the window last reported it; <see langword="null"/>
    /// when the presentation reports none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An embedded window whose <see cref="Capabilities"/> include <see cref="DesktopWindowCapabilities.Activity"/>
    /// reports it when it opens and whenever it gains or loses the keyboard focus, is minimized or restored, and is
    /// shown or hidden. Every built-in embedded window does; an installed browser and a custom window host that does not
    /// implement <see cref="IDesktopActivityWindowHost"/> report none. Reading it is cheap and does not reach the native
    /// window. After the window closed it reports the window inactive and not visible.
    /// </para>
    /// <para>
    /// Runic Artifex Windows read it through <c>IRaxWindowPresentation</c> (RunicArtifex.Application.Views), which a ViewModel takes
    /// in its constructor on every host.
    /// </para>
    /// </remarks>
    public DesktopWindowActivity? Activity => Volatile.Read(ref _activity);

    /// <summary>Occurs after the window's <see cref="Activity"/> has changed.</summary>
    /// <remarks>
    /// Raised on the thread pool, never on the window's native thread and never concurrently. Every change raises one
    /// event, in the order the window reported them, also when changes arrive faster than the handlers run: the event's
    /// <see cref="DesktopWindowActivityChangedEventArgs.Activity"/> is that change's activity, while <see cref="Activity"/>
    /// may already be a later one. A handler that throws is logged (event 3040, <c>WindowActivityHandlerFailed</c>) and
    /// does not stop later events. The last event of a window that closes
    /// reports it inactive and not visible; no event is raised after that or after the window was replaced.
    /// </remarks>
    public event EventHandler<DesktopWindowActivityChangedEventArgs>? ActivityChanged;

    private static readonly DesktopWindowActivity ClosedActivity = new();

    private void OnEngineActivityChanged(object host, DesktopWindowActivity activity)
    {
        if (!ReferenceEquals(host, _stateSource))
        {
            _engine.EmbeddedWindowActivityChanged -= OnEngineActivityChanged;
            return;
        }
        Volatile.Write(ref _activity, activity);
        _activityReports.Enqueue(activity);
        SignalActivity();
    }

    private void SignalActivity()
    {
        if (Interlocked.CompareExchange(ref _activityDispatching, 1, 0) == 0)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static window => window.DispatchActivityChanged(), this, preferLocal: false);
        }
    }

    // The user or the platform closed the embedded window.
    private void OnEnginePresentationClosed(object? sender, EventArgs eventArgs)
    {
        if (IsOpen) return;
        _engine.PresentationClosed -= OnEnginePresentationClosed;
        // A visible drain ends with its window, such as one the platform destroyed (sdk#900).
        if (DrainsVisibly) EndDrain();
        CloseSidePanelWithWindow();
        ReportClosedActivity();
    }

    // The window closed: it reports itself inactive and hidden once, also when its host's last report was active.
    private void ReportClosedActivity()
    {
        if (Volatile.Read(ref _activity) is null) return;
        Volatile.Write(ref _activity, ClosedActivity);
        _activityReports.Enqueue(ClosedActivity);
        SignalActivity();
    }

    private void DispatchActivityChanged()
    {
        while (true)
        {
            while (_activityReports.TryDequeue(out var activity))
            {
                // The closing report is raised after the window is no longer the surface's open window.
                var closing = ReferenceEquals(activity, ClosedActivity);
                if (Equals(activity, _raisedActivity) || !(closing || AcceptsState)) continue;
                _raisedActivity = activity;
                if (ActivityChanged is { } handlers)
                {
                    var args = new DesktopWindowActivityChangedEventArgs(activity);
                    foreach (EventHandler<DesktopWindowActivityChangedEventArgs> handler in handlers.GetInvocationList())
                    {
                        try
                        {
                            handler(this, args);
                        }
                        catch (Exception error) when (error is not OutOfMemoryException)
                        {
                            if (_engine.Logger is { } logger)
                                Internal.DesktopLog.WindowActivityHandlerFailed(logger, error, Internal.DesktopLog.ErrorType(error));
                            else
                                System.Diagnostics.Trace.TraceError($"A DesktopWindow.ActivityChanged handler failed with {error.GetType().FullName}.");
                        }
                    }
                }
            }
            Volatile.Write(ref _activityDispatching, 0);
            // A report queued after the last dequeue and before the flag cleared found the dispatch running.
            if (_activityReports.IsEmpty || Interlocked.CompareExchange(ref _activityDispatching, 1, 0) != 0)
            {
                return;
            }
        }
    }

    // The window's own scheme (DesktopWindowOptions.ColorScheme or its last SetColorSchemeAsync), and the one it shows.
    private DesktopColorScheme _ownColorScheme;
    private DesktopColorScheme _colorScheme;
    private string? _colorSchemeScope;

    /// <summary>
    /// Gets the light or dark appearance the window shows now, as Runic Artifex set it: its own scheme
    /// (<see cref="DesktopWindowOptions.ColorScheme"/> or its last <see cref="SetColorSchemeAsync"/>), else the
    /// application's (<see cref="DesktopHost.ColorScheme"/>); <see cref="DesktopColorScheme.NoPreference"/> when it
    /// follows the system.
    /// </summary>
    /// <remarks>
    /// Without <see cref="DesktopWindowCapabilities.PerWindowColorScheme"/> the scheme is shared, by every GTK window of
    /// the process or by the windows of one WebView2 profile, and this is the last scheme set for all of them, whichever
    /// window or the application set it. An installed browser reports <see cref="DesktopColorScheme.NoPreference"/>.
    /// </remarks>
    public DesktopColorScheme ColorScheme => _colorScheme;

    // Raised after ColorScheme changed, on the thread that changed it; RunicArtifex.Application.Views.Desktop reports it.
    internal event Action? ColorSchemeChanged;

    // What this window's scheme belongs to: null for the window alone, else the key the windows sharing it have in common.
    internal string? ColorSchemeScope => _colorSchemeScope;

    /// <summary>Changes the window's light or dark appearance while it is open, for example when the user picks a theme.</summary>
    /// <param name="colorScheme">
    /// <see cref="DesktopColorScheme.Light"/> or <see cref="DesktopColorScheme.Dark"/>, or
    /// <see cref="DesktopColorScheme.NoPreference"/> to follow the application's scheme (<see cref="DesktopHost.ColorScheme"/>),
    /// which by default follows the system.
    /// </param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window and its page show the scheme.</returns>
    /// <remarks>
    /// <para>
    /// Requires <see cref="DesktopWindowCapabilities.ColorScheme"/>. The page's <c>prefers-color-scheme</c> and its form
    /// controls follow, as for <see cref="DesktopWindowOptions.ColorScheme"/>, and so does the window's own frame: on
    /// Windows the WebView2 profile's preferred color scheme and the title bar's dark mode, on macOS
    /// <c>NSWindow.appearance</c>.
    /// </para>
    /// <para>
    /// Without <see cref="DesktopWindowCapabilities.PerWindowColorScheme"/> the scheme is not this window's alone, and the
    /// call changes every window that shares it: on Linux every GTK window of the application (GTK's settings, or the
    /// libadwaita style manager, belong to the process), on Windows every window that shares the WebView2 profile of a
    /// <see cref="DesktopWindowOptions.ProfilePath"/>. <see cref="ColorScheme"/> of each of them reports it. The next
    /// <see cref="DesktopHost.SetColorSchemeAsync"/> sets the application's scheme for all of them again.
    /// </para>
    /// <para>
    /// <see cref="ColorScheme"/> changes only once the window applied the scheme; a call that fails leaves it as it was.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="colorScheme"/> is not a defined value.</exception>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask SetColorSchemeAsync(DesktopColorScheme colorScheme, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(colorScheme)) throw new ArgumentOutOfRangeException(nameof(colorScheme));
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.ColorScheme, async () =>
        {
            var effective = _surface.EffectiveColorScheme(colorScheme);
            await _engine.SetEmbeddedColorSchemeAsync(effective, cancellationToken).ConfigureAwait(false);
            _ownColorScheme = colorScheme;
            if (_colorSchemeScope is { } scope) _surface.SharedColorSchemeApplied(scope, effective);
            else ShowsColorScheme(effective);
        }, cancellationToken);
    }

    // When the window opened: its own scheme (DesktopWindowOptions.ColorScheme), what it shares the scheme with, and
    // the scheme it shows. A shared scheme is what the window's open set for every window sharing it, else the last one.
    internal void InitializeColorScheme(DesktopColorScheme own, bool fromApplication)
    {
        _ownColorScheme = own;
        // Before the surface publishes the window, so Capabilities, which needs that, cannot tell yet.
        if (Browser != BrowserKind.Embedded || (_engine.WindowCapabilities & DesktopWindowCapabilities.ColorScheme) == 0) return;
        var effective = _surface.EffectiveColorScheme(own);
        _colorSchemeScope = _engine.EmbeddedColorSchemeScope;
        if (_colorSchemeScope is not { } scope)
        {
            _colorScheme = effective;
            return;
        }
        // WebView2 sets the profile's scheme when it opens with one; GTK takes only the application's, pushed once open.
        var applied = scope.StartsWith("profile:", StringComparison.Ordinal) ? effective != DesktopColorScheme.NoPreference : fromApplication;
        if (applied)
        {
            _colorScheme = effective;
            _surface.SharedColorSchemeApplied(scope, effective);
        }
        else
        {
            _colorScheme = _surface.SharedColorScheme(scope);
        }
    }

    internal void ShowsColorScheme(DesktopColorScheme colorScheme)
    {
        if (_colorScheme == colorScheme) return;
        _colorScheme = colorScheme;
        ColorSchemeChanged?.Invoke();
    }

    // DesktopHost.SetColorSchemeAsync, in two passes: first the windows whose scheme is their own, which keep theirs or
    // follow the application's; then the shared ones, which all take the application's last, so it wins whatever order
    // the windows come in. Returns the scope it set, if any.
    internal async ValueTask<string?> ApplyApplicationColorSchemeAsync(bool shared, CancellationToken cancellationToken)
    {
        if (!IsOpen || Browser != BrowserKind.Embedded || (Capabilities & DesktopWindowCapabilities.ColorScheme) == 0) return null;
        if ((_colorSchemeScope is not null) != shared) return null;
        var effective = shared ? _surface.EffectiveColorScheme(DesktopColorScheme.NoPreference) : _surface.EffectiveColorScheme(_ownColorScheme);
        await _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.ColorScheme,
            () => _engine.SetEmbeddedColorSchemeAsync(effective, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (!shared) ShowsColorScheme(effective);
        return _colorSchemeScope;
    }

    private DesktopLayoutDirection _layoutDirection;

    /// <summary>
    /// Gets the direction of the window's native parts: <see cref="DesktopWindowOptions.LayoutDirection"/>, or the one of
    /// its last <see cref="SetLayoutDirectionAsync"/>. <see cref="DesktopLayoutDirection.Default"/> keeps the platform's.
    /// </summary>
    public DesktopLayoutDirection LayoutDirection => _layoutDirection;

    /// <summary>
    /// Changes the direction of the window's native parts while it is open, for example after a switch to or from a
    /// right-to-left language.
    /// </summary>
    /// <param name="layoutDirection">
    /// <see cref="DesktopLayoutDirection.RightToLeft"/> or <see cref="DesktopLayoutDirection.LeftToRight"/>, or
    /// <see cref="DesktopLayoutDirection.Default"/> to return to the platform's.
    /// </param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window shows the direction.</returns>
    /// <remarks>
    /// <para>
    /// Requires <see cref="DesktopWindowCapabilities.LayoutDirection"/>. It applies what
    /// <see cref="DesktopWindowOptions.LayoutDirection"/> applies when the window opens: on Windows the frame, caption
    /// buttons, system menu and native menu bar are mirrored; on Linux the GTK window and Runic Artifex's widgets in it, such as
    /// the menu bar, change direction. The page keeps its own layout, which it sets with <c>&lt;html dir&gt;</c>
    /// (<c>syncDocumentLocale</c> in <c>@runic-artifex/views</c>). macOS reports no capability: AppKit lays windows out
    /// for the application bundle's localization.
    /// </para>
    /// <para><see cref="LayoutDirection"/> changes only once the window applied the direction.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layoutDirection"/> is not a defined value.</exception>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask SetLayoutDirectionAsync(DesktopLayoutDirection layoutDirection, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(layoutDirection)) throw new ArgumentOutOfRangeException(nameof(layoutDirection));
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.LayoutDirection, async () =>
        {
            if (_layoutDirection == layoutDirection) return;
            await _engine.SetEmbeddedLayoutDirectionAsync(layoutDirection, cancellationToken).ConfigureAwait(false);
            _layoutDirection = layoutDirection;
        }, cancellationToken);
    }

    // DesktopWindowOptions.LayoutDirection of the window, when it opened.
    internal void InitializeLayoutDirection(DesktopLayoutDirection layoutDirection) =>
        _layoutDirection = Browser == BrowserKind.Embedded ? layoutDirection : DesktopLayoutDirection.Default;

    private IDesktopMenuCommandTarget? _menuCommands;

    /// <summary>
    /// Gets or sets the target of the menu bar's commands while this window is the key window; <see langword="null"/>,
    /// the default, leaves them to <see cref="DesktopHost.MenuCommands"/>.
    /// </summary>
    /// <remarks>
    /// An item of <see cref="DesktopHostOptions.MenuBar"/> asks the window's target first: on macOS the key window's.
    /// It is enabled while <see cref="IDesktopMenuCommandTarget.CanExecute"/> returns <see langword="true"/> and runs
    /// <see cref="IDesktopMenuCommandTarget.Execute"/> when chosen, when its shortcut is pressed, or through
    /// <see cref="TryExecuteMenuItemAsync"/>. Runic Artifex Windows set it for a root ViewModel that implements
    /// <c>IRaxMenuCommandSource</c>.
    /// </remarks>
    public IDesktopMenuCommandTarget? MenuCommands
    {
        get => Volatile.Read(ref _menuCommands);
        set
        {
            Volatile.Write(ref _menuCommands, value);
            if (AcceptsState) _engine.SetEmbeddedMenuCommands(value);
        }
    }

    /// <summary>Gets where the window shows the menu bar of <see cref="DesktopHostOptions.MenuBar"/> now.</summary>
    /// <remarks>
    /// <para>
    /// <see cref="DesktopMenuBarPlacement.Global"/> on macOS, where the application menu bar holds the declared menus for
    /// every presentation; <see cref="DesktopMenuBarPlacement.Window"/> for a bar in the window, and on Linux
    /// <see cref="DesktopMenuBarPlacement.Global"/> while the desktop's global menu shows it. A window with
    /// <see cref="DesktopMenuBarPresentation.Page"/> elsewhere reports <see cref="DesktopMenuBarPlacement.Page"/> once its
    /// host supports the in-page bar, and <see cref="DesktopMenuBarPlacement.None"/> before that. An installed browser, a
    /// window host without <see cref="DesktopWindowCapabilities.MenuBar"/>, the <see cref="DesktopMenuBarPresentation.None"/>
    /// presentation and a closed window report <see cref="DesktopMenuBarPlacement.None"/>.
    /// </para>
    /// <para>A page that renders the bar itself does so only while the placement is <see cref="DesktopMenuBarPlacement.Page"/>.</para>
    /// </remarks>
    public DesktopMenuBarPlacement MenuBarPlacement => IsOpen && Browser == BrowserKind.Embedded
        ? _engine.EmbeddedMenuBarPlacement
        : DesktopMenuBarPlacement.None;

    /// <summary>Occurs after <see cref="MenuBarPlacement"/> has changed, for example when a Linux desktop's global menu appeared or went away.</summary>
    /// <remarks>
    /// Raised on the thread pool. A handler that throws is logged (event 3017, <c>MenuBarPlacementHandlerFailed</c>) and
    /// does not stop later events.
    /// </remarks>
    public event EventHandler? MenuBarPlacementChanged;

    private void OnEngineMenuBarPlacementChanged(object host)
    {
        if (!ReferenceEquals(host, _stateSource))
        {
            _engine.EmbeddedMenuBarPlacementChanged -= OnEngineMenuBarPlacementChanged;
            return;
        }
        ThreadPool.UnsafeQueueUserWorkItem(static window =>
        {
            if (!window.AcceptsState || window.MenuBarPlacementChanged is not { } handlers) return;
            foreach (EventHandler handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(window, EventArgs.Empty);
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    if (window._engine.Logger is { } logger)
                        Internal.DesktopLog.MenuBarPlacementHandlerFailed(logger, error, Internal.DesktopLog.ErrorType(error));
                    else
                        System.Diagnostics.Trace.TraceError($"A DesktopWindow.MenuBarPlacementChanged handler failed with {error.GetType().FullName}.");
                }
            }
        }, this, preferLocal: false);
    }

    /// <summary>Runs a menu item's command as the native menu bar does, and returns whether a command ran.</summary>
    /// <param name="item">The item, usually one of <see cref="DesktopHost.MenuBar"/>, such as the one a page's menu bar chose.</param>
    /// <param name="cancellationToken">Cancels waiting for the window's UI thread.</param>
    /// <returns>
    /// <see langword="true"/> when a target ran the item; <see langword="false"/> when the item is disabled
    /// (<see cref="DesktopMenuItem.IsEnabled"/>) or neither <see cref="MenuCommands"/> nor
    /// <see cref="DesktopHost.MenuCommands"/> can run it now.
    /// </returns>
    /// <remarks>
    /// The one command path of the native bar, a global menu, shortcuts and an in-page bar: the window's target, then the
    /// application's, each asked <see cref="IDesktopMenuCommandTarget.CanExecute"/> before
    /// <see cref="IDesktopMenuCommandTarget.Execute"/>, on the window's UI thread where the window has one. A target that
    /// throws is logged (event 3014) and does not reach the caller. It works for every presentation, including an
    /// installed browser.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="item"/> breaks a menu item rule.</exception>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask<bool> TryExecuteMenuItemAsync(DesktopMenuItem item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        DesktopMenuRules.Title(item.Title, "The menu item");
        DesktopMenuRules.Item(item, $"the menu item '{item.Title}'", standardCommands: true);
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(!IsOpen, this);
        return new ValueTask<bool>(_engine.TryExecuteMenuItemAsync(item, MenuCommands, cancellationToken));
    }

    // The in-page menu bar (RunicArtifex.Application.Views.Desktop): runs the item on the application's commands only, as
    // TryExecuteMenuItemAsync does, but never on this window's MenuCommands. The page runs the window's own commands
    // itself, with the identity of the page that clicked; this window's target has none.
    internal ValueTask<bool> TryExecuteApplicationMenuItemAsync(DesktopMenuItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(!IsOpen, this);
        return new ValueTask<bool>(_engine.TryExecuteMenuItemAsync(item, window: null, cancellationToken));
    }

    // The in-page menu bar (RunicArtifex.Application.Views.Desktop): whether each item can run now, asked as
    // TryExecuteMenuItemAsync asks, and its check mark, on the window's UI thread where it has one.
    internal Task<(bool Enabled, bool? Checked)[]> MenuItemStatesAsync(IReadOnlyList<DesktopMenuItem> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        ObjectDisposedException.ThrowIf(!IsOpen, this);
        return _engine.MenuItemStatesAsync(items, MenuCommands, cancellationToken);
    }

    // rax-host/1 menus/1 (RunicArtifex.Application.Views.Desktop): a hosted window's own menus, checked by the caller, which
    // it shows instead of DesktopHost.MenuBar; on macOS they join the application menu bar while the window is key.
    internal Task SetHostedMenuBarAsync(IReadOnlyList<DesktopMenu> menus)
    {
        ArgumentNullException.ThrowIfNull(menus);
        if (!AcceptsState || !IsOpen) return Task.CompletedTask;
        return _engine.SetHostedMenuBarAsync(menus);
    }

    // The in-page menu bar: a page that matches the items' shortcuts itself suspends the host's own matching.
    internal void SuspendHostMenuShortcuts(bool suspended)
    {
        if (AcceptsState) _engine.SetEmbeddedMenuShortcutsSuspended(suspended);
    }

    /// <summary>Shows a native context menu over the window and returns the item the user chose.</summary>
    /// <param name="items">
    /// The menu's entries: the rules of <see cref="DesktopMenuItem"/> and <see cref="DesktopMenu"/>, at most four nested
    /// submenus and 256 entries, and at least one entry. Command ids may repeat; <see cref="DesktopMenu.Role"/> is ignored.
    /// </param>
    /// <param name="options">Where the menu opens, in CSS pixels of the page's viewport; <see langword="null"/> opens it at the pointer.</param>
    /// <param name="cancellationToken">Cancels waiting for the window, and closes the open menu.</param>
    /// <returns>
    /// The chosen item, one of <paramref name="items"/>, or <see langword="null"/> when the user dismissed the menu, a
    /// later context menu of the window replaced it, or the window closed.
    /// </returns>
    /// <remarks>
    /// Requires <see cref="DesktopWindowCapabilities.ContextMenu"/>. The menu is modal for the window. Disabled items and
    /// the items of disabled submenus cannot be chosen, and a shortcut is shown as a hint without being registered. The
    /// caller runs the chosen item's command, for example with its <see cref="DesktopMenuItem.CommandParameter"/>.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="items"/> is empty or breaks a menu rule, or <paramref name="options"/> sets only one coordinate or one
    /// that is not finite.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async ValueTask<DesktopMenuItem?> ShowContextMenuAsync(ImmutableArray<DesktopMenuEntry> items,
        DesktopContextMenuOptions? options = null, CancellationToken cancellationToken = default)
    {
        WindowPlatformServices.CheckContextMenu(items, options, cancellationToken);
        Task<DesktopMenuItem?>? menu = null;
        // Admitted like every window operation, but awaited outside the window gate: the menu stays open while other
        // operations, a closing window or the next context menu run.
        await _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.ContextMenu, () =>
        {
            menu = _engine.ShowContextMenuAsync(items, options ?? new DesktopContextMenuOptions(), cancellationToken);
            return ValueTask.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);
        return await menu!.ConfigureAwait(false);
    }

    /// <summary>Starts a native drag of files, text or URIs out of the window, and returns the effect of the drop.</summary>
    /// <param name="data">What to drag; the rules of <see cref="DesktopDragData"/>.</param>
    /// <param name="cancellationToken">Cancels waiting for the window before the drag starts; a running drag ends with the pointer.</param>
    /// <returns>
    /// The effect the drop target chose, one of <see cref="DesktopDragData.AllowedEffects"/>, or
    /// <see cref="DesktopDragEffects.None"/> when the user cancelled the drag (Escape), dropped it where nothing accepted
    /// it, or no mouse button was held when the call reached the window.
    /// </returns>
    /// <remarks>
    /// <para>
    /// Requires <see cref="DesktopWindowCapabilities.FileDrag"/>. Call it while the user holds the primary mouse button
    /// on the window. The page asks for the drag from its <c>dragstart</c> event through an ordinary command, after
    /// calling <c>event.preventDefault()</c> so the web view starts no HTML5 drag of its own; the application builds
    /// <paramref name="data"/> from its own state, never from paths the page supplies:
    /// </para>
    /// <code>
    /// row.addEventListener("dragstart", event =&gt; { event.preventDefault(); client.commands.dragItem(row.dataset.key); });
    /// </code>
    /// <para>
    /// The window offers <see cref="DesktopDragData.Paths"/> as the platform's file list (<c>CF_HDROP</c>,
    /// <c>public.file-url</c>, <c>text/uri-list</c>), <see cref="DesktopDragData.Text"/> as plain text and
    /// <see cref="DesktopDragData.Uris"/> as links. <see cref="DesktopDragEffects.Move"/> means the target asked for a
    /// move: the files may already be gone (an optimized move on Windows, a file manager on macOS or Linux), so delete
    /// what remains.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="data"/> breaks a rule of <see cref="DesktopDragData"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="data"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async ValueTask<DesktopDragEffects> StartDragAsync(DesktopDragData data, CancellationToken cancellationToken = default)
    {
        DesktopDragRules.Check(data);
        cancellationToken.ThrowIfCancellationRequested();
        Task<DesktopDragEffects>? drag = null;
        // Admitted like every window operation, but awaited outside the window gate, as a context menu is: the drag's
        // modal loop runs while other operations or a closing window proceed.
        await _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.FileDrag, () =>
        {
            drag = _engine.StartDragAsync(data, cancellationToken);
            return ValueTask.CompletedTask;
        }, cancellationToken).ConfigureAwait(false);
        return DesktopDragRules.Single(await drag!.ConfigureAwait(false), data.AllowedEffects);
    }

    /// <summary>Occurs when the user drops files onto the embedded window, with their native paths.</summary>
    /// <remarks>
    /// <para>
    /// An embedded window whose <see cref="Capabilities"/> include <see cref="DesktopWindowCapabilities.FileDrop"/>
    /// raises it once per drop, with the absolute local paths the platform reported: WebView2 from the
    /// <c>File</c> objects of the page's drop event, WKWebView from the dragging pasteboard, WebKitGTK from the drag's
    /// <c>text/uri-list</c> or GTK 4 file list. The page never supplies a path; on WebView2 page script can at most
    /// hand over <c>File</c> objects the user gave it by dropping or choosing them. The page still receives its own
    /// <c>dragenter</c>, <c>dragover</c> and <c>drop</c> events to show a drop target, and dropping a file never
    /// navigates the window. <see cref="DesktopFileDropEventArgs.Target"/> is the page's untrusted routing label.
    /// </para>
    /// <para>
    /// Raised on the thread pool, one drop at a time and in drop order. A handler that throws is logged (event 3012,
    /// <c>FileDropHandlerFailed</c>). An installed browser reports no drops: its page only has HTML5 <c>File</c>
    /// objects without paths.
    /// </para>
    /// </remarks>
    public event EventHandler<DesktopFileDropEventArgs>? FilesDropped;

    private readonly System.Collections.Concurrent.ConcurrentQueue<DesktopFileDropEventArgs> _drops = new();
    private int _dropDispatching;

    private void OnEngineFilesDropped(object host, DesktopFileDropEventArgs drop)
    {
        if (!ReferenceEquals(host, _stateSource))
        {
            _engine.EmbeddedFilesDropped -= OnEngineFilesDropped;
            return;
        }
        _drops.Enqueue(drop);
        if (Interlocked.CompareExchange(ref _dropDispatching, 1, 0) == 0)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static window => window.DispatchDrops(), this, preferLocal: false);
        }
    }

    private void DispatchDrops()
    {
        while (true)
        {
            while (_drops.TryDequeue(out var drop))
            {
                if (!AcceptsState || FilesDropped is not { } handlers)
                {
                    // Nobody can read the staged copies of promised files: delete them.
                    foreach (var file in drop.PromisedFiles) _ = file.DisposeAsync().AsTask().ContinueWith(static task => _ = task.Exception,
                        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                    continue;
                }
                foreach (EventHandler<DesktopFileDropEventArgs> handler in handlers.GetInvocationList())
                {
                    try
                    {
                        handler(this, drop);
                    }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        if (_engine.Logger is { } logger)
                            Internal.DesktopLog.FileDropHandlerFailed(logger, error, Internal.DesktopLog.ErrorType(error));
                        else
                            System.Diagnostics.Trace.TraceError($"A DesktopWindow.FilesDropped handler failed with {error.GetType().FullName}.");
                    }
                }
            }
            Volatile.Write(ref _dropDispatching, 0);
            if (_drops.IsEmpty || Interlocked.CompareExchange(ref _dropDispatching, 1, 0) != 0)
            {
                return;
            }
        }
    }

    private void DispatchStateChanged()
    {
        while (true)
        {
            Volatile.Write(ref _stateSignaled, 0);
            var state = Volatile.Read(ref _state);
            if (state is not null && !Equals(state, _raisedState) && AcceptsState)
            {
                _raisedState = state;
                if (StateChanged is { } handlers)
                {
                    var args = new DesktopWindowStateChangedEventArgs(state);
                    foreach (EventHandler<DesktopWindowStateChangedEventArgs> handler in handlers.GetInvocationList())
                    {
                        try
                        {
                            handler(this, args);
                        }
                        catch (Exception error) when (error is not OutOfMemoryException)
                        {
                            if (_engine.Logger is { } logger)
                                Internal.DesktopLog.WindowStateHandlerFailed(logger, error, Internal.DesktopLog.ErrorType(error));
                            else
                                System.Diagnostics.Trace.TraceError($"A DesktopWindow.StateChanged handler failed with {error.GetType().FullName}.");
                        }
                    }
                }
            }
            Volatile.Write(ref _stateDispatching, 0);
            if (Volatile.Read(ref _stateSignaled) == 0 || Interlocked.CompareExchange(ref _stateDispatching, 1, 0) != 0)
            {
                return;
            }
        }
    }

    /// <summary>Gets the presentation requested by <see cref="DesktopWindowOptions.Browser"/>.</summary>
    public BrowserKind RequestedBrowser { get; }

    /// <summary>Gets the presentation that opened.</summary>
    /// <remarks>
    /// For a <see cref="BrowserKind.Any"/> or <see cref="BrowserKind.ChromiumBased"/> request this is the concrete
    /// browser that was launched, or <see cref="BrowserKind.Any"/> when it could not be identified.
    /// </remarks>
    public BrowserKind Browser { get; }

    /// <summary>
    /// Gets whether the first presentation, such as the embedded WebView, could not open and one of its fallbacks
    /// (<see cref="DesktopWindowOptions.Fallbacks"/>, <see cref="DesktopPresentationPolicy.EmbeddedThenBrowser"/>) opened
    /// instead; <see cref="Browser"/> names it.
    /// </summary>
    public bool IsFallback { get; }

    /// <summary>Gets whether this is the surface's current window and its browser process or embedded window is still open.</summary>
    public bool IsOpen => Volatile.Read(ref _disposed) == 0 && _surface.IsCurrentWindow(this)
        && (Browser == BrowserKind.Embedded ? _engine.IsEmbeddedWindowOpen : _engine.IsShown);

    /// <summary>Gets the installed browser's process identifier, or zero for an embedded or closed window.</summary>
    public int ProcessId => IsOpen ? (int)_engine.BrowserProcessId : 0;

    /// <summary>Gets the native top-level handle of an open embedded window, or zero for an installed browser or closed window.</summary>
    /// <remarks>
    /// <para>The handle kind depends on the window host:</para>
    /// <list type="table">
    /// <listheader><term>Host</term><description>Handle</description></listheader>
    /// <item><term>Windows, WebView2</term><description>The top-level window's <c>HWND</c>.</description></item>
    /// <item><term>macOS, WKWebView</term><description>An <c>NSWindow*</c>.</description></item>
    /// <item><term>Linux, GTK 3 and WebKitGTK 4.1</term><description>A GTK 3 <c>GtkWindow*</c>.</description></item>
    /// <item><term>Linux, GTK 4 (<c>RunicArtifex.Desktop.Gtk4</c>)</term><description>A GTK 4 <c>GtkWindow*</c>.</description></item>
    /// <item><term>A custom window host</term><description>Whatever its <see cref="IDesktopWindowHost.NativeHandle"/> reports.</description></item>
    /// </list>
    /// <para>
    /// Reading the value on another thread is for identity only, such as comparing windows. AppKit and GTK objects may be
    /// used only on their UI thread: pass any call on the handle to <see cref="InvokeNativeAsync"/>, which runs it there
    /// with the handle. The handle is invalid once the window closes.
    /// </para>
    /// </remarks>
    public nint NativeHandle => IsOpen ? _engine.NativeWindowHandle : 0;

    // The handle a window this one owns receives: the native handle of an open embedded window that can own windows.
    internal nint OwnerHandle => Browser == BrowserKind.Embedded && Capabilities.HasFlag(DesktopWindowCapabilities.Ownership)
        ? NativeHandle
        : 0;

    private readonly Lock _ownedGate = new();
    private List<DesktopWindow> _owned = [];
    // The owned windows that SetVisibleAsync(false) hid with this one, shown again with it.
    private List<DesktopWindow> _hiddenWithOwner = [];

    /// <summary>
    /// Gets the owner this window opened with (<see cref="DesktopWindowOptions.Owner"/>), or <see langword="null"/> for a
    /// window of its own, including one whose owner was ignored.
    /// </summary>
    public DesktopWindowOwner? Owner { get; private set; }

    /// <summary>
    /// Gets whether this window blocks its <see cref="Owner"/> (<see cref="DesktopWindowOptions.Modality"/>);
    /// <see cref="DesktopWindowModality.None"/> without an owner.
    /// </summary>
    public DesktopWindowModality Modality { get; private set; }

    /// <summary>Gets the open windows that this window owns, in the order they opened.</summary>
    /// <remarks>
    /// A window owned through <see cref="DesktopWindowOwner.FromWindow"/> is listed from its open until it closes, so not
    /// once <see cref="WaitForCloseAsync"/> returned for it. Closing this window closes them without asking.
    /// </remarks>
    public IReadOnlyList<DesktopWindow> OwnedWindows
    {
        get
        {
            // The owner forgets a window in its Closed handler, which can run after WaitForCloseAsync returned (sdk#965).
            lock (_ownedGate) return [.. _owned.Where(static window => window.IsOpen)];
        }
    }

    // DesktopSurface.OpenWindowAsync: the window opened owned by owner.
    internal void AttachOwner(DesktopWindowOwner owner, DesktopWindowModality modality)
    {
        Owner = owner;
        Modality = modality;
        if (owner.Window is not { } ownerWindow) return;
        lock (ownerWindow._ownedGate) ownerWindow._owned = [.. ownerWindow._owned, this];
        EventHandler closeWithOwner = (_, _) => _ = CloseWithOwnerAsync();
        ownerWindow.Closed += closeWithOwner;
        // The owner forgets the window, and its handler, once the window closed.
        Closed += (_, _) =>
        {
            ownerWindow.Closed -= closeWithOwner;
            ownerWindow.ReleaseOwned(this);
        };
        // The owner closed while this window opened.
        if (!ownerWindow.IsOpen) _ = CloseWithOwnerAsync();
    }

    private void ReleaseOwned(DesktopWindow owned)
    {
        lock (_ownedGate)
        {
            _owned = [.. _owned.Where(window => !ReferenceEquals(window, owned))];
            _hiddenWithOwner = [.. _hiddenWithOwner.Where(window => !ReferenceEquals(window, owned))];
        }
    }

    // The owner closed: an owned window closes with it, as an owned Win32 window does, without asking.
    private async Task CloseWithOwnerAsync()
    {
        try
        {
            if (IsOpen) await CloseAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception error) when (error is ObjectDisposedException or InvalidOperationException or DesktopException)
        {
            // Closed meanwhile.
        }
    }

    // SetVisibleAsync of the owner: owned windows hide before it and show after it.
    private async ValueTask SetOwnedVisibleAsync(bool visible, CancellationToken cancellationToken)
    {
        List<DesktopWindow> windows;
        lock (_ownedGate)
        {
            if (visible)
            {
                windows = _hiddenWithOwner;
                _hiddenWithOwner = [];
            }
            else
            {
                windows = [.. _owned.Where(static window => window.Activity?.IsVisible != false)];
                _hiddenWithOwner = [.. _hiddenWithOwner, .. windows];
            }
        }
        foreach (var window in windows)
        {
            try
            {
                if (window.IsOpen) await window.SetVisibleAsync(visible, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is ObjectDisposedException or DesktopException)
            {
                // Closed meanwhile, or a window that cannot be hidden.
            }
        }
    }

    // DesktopWindowOptions.ConfirmCloseAsync of this window, when its presentation confirms closes.
    internal Func<CancellationToken, ValueTask<bool>>? OwnConfirmation { get; set; }

    // Before this window closes on a confirmed close or a quit: the windows it owns are asked, the last opened first and
    // each one's own windows before it. One that refuses keeps this window open. A window-modal one that agrees closes at
    // once, so this window's own confirmation never asks while that window blocks it.
    internal async ValueTask<bool> ConfirmOwnedAsync(CancellationToken cancellationToken)
    {
        DesktopWindow[] owned;
        lock (_ownedGate) owned = [.. _owned.Where(static window => window.IsOpen).Reverse()];
        foreach (var window in owned)
        {
            if (!await window.ConfirmOwnedAsync(cancellationToken).ConfigureAwait(false)) return false;
            if (window.OwnConfirmation is { } confirm && window.IsOpen && !await confirm(cancellationToken).ConfigureAwait(false)) return false;
            if (window.Modality == DesktopWindowModality.Window && window.IsOpen)
            {
                try { await window.CloseAsync(CancellationToken.None).ConfigureAwait(false); }
                catch (Exception error) when (error is ObjectDisposedException or InvalidOperationException or DesktopException) { }
            }
        }
        return true;
    }

    // The window-modal window that should have the focus instead of this one, if any: the last one opened.
    internal DesktopWindow? ModalOwned()
    {
        lock (_ownedGate)
            return _owned.LastOrDefault(static window => window.Modality == DesktopWindowModality.Window && window.IsOpen);
    }

    /// <summary>Whether this live embedded owner supports native-thread callbacks.</summary>
    public bool SupportsNativeDispatch => IsOpen && _engine.SupportsNativeDispatch;

    /// <summary>Whether the caller is executing on the live native owner's thread.</summary>
    public bool CheckNativeAccess() => SupportsNativeDispatch && _engine.CheckNativeAccess();

    /// <summary>Runs native work on this owner's thread. Cancellation prevents queued work;
    /// a running callback is awaited to completion. No native handle may outlive this window.</summary>
    public ValueTask InvokeNativeAsync(Action<nint> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (!SupportsNativeDispatch) throw new NotSupportedException("The presentation has no native dispatcher.");
        return _engine.InvokeNativeAsync(() =>
        {
            ObjectDisposedException.ThrowIf(!IsOpen || NativeHandle == 0, this);
            action(NativeHandle);
        }, cancellationToken);
    }

    /// <summary>Gets the platform-window operations the open window supports.</summary>
    /// <remarks>Only embedded windows report capabilities; installed browsers and closed windows report <see cref="DesktopWindowCapabilities.None"/>.</remarks>
    public DesktopWindowCapabilities Capabilities => IsOpen && Browser == BrowserKind.Embedded
        ? _engine.WindowCapabilities | DesktopWindowCapabilities.Visibility |
          (_engine.SupportsCloseConfirmation ? DesktopWindowCapabilities.CloseConfirmation : DesktopWindowCapabilities.None)
        : DesktopWindowCapabilities.None;

    /// <summary>Activates the window and gives it keyboard focus.</summary>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window has been focused.</returns>
    /// <remarks>
    /// Requires <see cref="DesktopWindowCapabilities.Focus"/>. It also shows a window opened with
    /// <see cref="DesktopWindowOptions.Hidden"/>: every built-in embedded host shows the window before it activates it,
    /// and this is the way to reveal a hidden window. The windows it owns that <see cref="SetVisibleAsync"/> hid with it
    /// are shown again, and when a window-modal window blocks it (<see cref="OwnedWindows"/>), that window is focused
    /// after it, as the platform does for a dialog's owner.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async ValueTask FocusAsync(CancellationToken cancellationToken = default)
    {
        await _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.Focus,
            () => new ValueTask(_engine.FocusAsync(cancellationToken)), cancellationToken).ConfigureAwait(false);
        // A window that a window-modal window blocks hands the focus to it, as a dialog's owner does.
        await SetOwnedVisibleAsync(true, cancellationToken).ConfigureAwait(false);
        if (ModalOwned() is { } modal)
        {
            try { await modal.FocusAsync(cancellationToken).ConfigureAwait(false); }
            catch (Exception error) when (error is ObjectDisposedException or DesktopException) { }
        }
    }

    /// <summary>Shows or hides the window without closing it.</summary>
    /// <param name="visible"><see langword="true"/> to show the window; <see langword="false"/> to hide it.</param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the native window has been shown or hidden.</returns>
    /// <remarks>
    /// <para>
    /// Requires <see cref="DesktopWindowCapabilities.Visibility"/>, which every embedded window reports; an installed
    /// browser cannot be hidden. A hidden window stays open: <see cref="IsOpen"/> stays <see langword="true"/>, its page
    /// keeps running and its Bridge stays connected, and <see cref="WaitForCloseAsync"/> keeps waiting. A window opened
    /// with <see cref="DesktopWindowOptions.Hidden"/> is shown the same way. Whether showing also activates the window is
    /// up to the platform and window manager; <see cref="FocusAsync"/> shows and activates it everywhere.
    /// </para>
    /// <para>
    /// Hiding a window hides the windows it owns (<see cref="OwnedWindows"/>) first, and showing it shows them again.
    /// </para>
    /// <para>
    /// Only the application can show a hidden window again, so keep a way to reach it, such as a status icon or a second
    /// launch that calls <see cref="FocusAsync"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default)
    {
        // The windows this one owns hide with it, before it, and show again after it.
        if (!visible) await SetOwnedVisibleAsync(false, cancellationToken).ConfigureAwait(false);
        await _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.Visibility,
            () => _engine.SetEmbeddedVisibleAsync(visible, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (visible) await SetOwnedVisibleAsync(true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Hides the window without closing it, as <see cref="SetVisibleAsync"/> with <see langword="false"/>.</summary>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the native window has been hidden.</returns>
    /// <remarks>Requires <see cref="DesktopWindowCapabilities.Visibility"/>. <see cref="ShowAsync"/> or <see cref="FocusAsync"/> shows it again.</remarks>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask HideAsync(CancellationToken cancellationToken = default) => SetVisibleAsync(false, cancellationToken);

    /// <summary>
    /// Shows a hidden window, as <see cref="SetVisibleAsync"/> with <see langword="true"/>. A window that is shown stays
    /// as it is.
    /// </summary>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the native window has been shown.</returns>
    /// <remarks>
    /// Requires <see cref="DesktopWindowCapabilities.Visibility"/>. Whether showing also activates the window is up to the
    /// platform and window manager; <see cref="FocusAsync"/> shows and activates it everywhere.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask ShowAsync(CancellationToken cancellationToken = default) => SetVisibleAsync(true, cancellationToken);

    /// <summary>Asks the screen reader to announce a message, such as the result of an action.</summary>
    /// <param name="message">The text to speak, in the page's language.</param>
    /// <param name="priority">
    /// <see cref="DesktopAnnouncementPriority.Polite"/>, the default, waits for what the screen reader is saying;
    /// <see cref="DesktopAnnouncementPriority.Assertive"/> interrupts it.
    /// </param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the message has been passed to the platform's accessibility API.</returns>
    /// <remarks>
    /// Requires <see cref="DesktopWindowCapabilities.Announcements"/>, which the embedded window reports on every
    /// platform. It is the native counterpart of an ARIA live region, which WebKitGTK does not report to Orca: on
    /// Linux the window's accessible object emits the AT-SPI <c>Announcement</c> event (ATK's <c>notification</c>
    /// signal with GTK 3, <c>gtk_accessible_announce</c> with GTK 4.14 or later), on Windows the window raises a
    /// UI Automation notification event, or, while the page or the window itself has the keyboard focus, the page's
    /// Bridge says the message in a live region that it adds to the page, and on macOS it posts
    /// <c>NSAccessibilityAnnouncementRequestedNotification</c>. Whether and when the message is spoken is up to the
    /// screen reader. A browser cannot be asked: an installed browser, including one opened after a fallback, reports
    /// no such capability, so keep a live region in the page for it.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="message"/> is empty or white space.</exception>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask AnnounceAsync(string message, DesktopAnnouncementPriority priority = DesktopAnnouncementPriority.Polite,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        if (!Enum.IsDefined(priority)) throw new ArgumentOutOfRangeException(nameof(priority));
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.Announcements,
            () => new ValueTask(_engine.AnnounceAsync(message, priority, cancellationToken)), cancellationToken);
    }

    /// <summary>Opens the page's developer tools in a window of their own, for debugging in Development.</summary>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>
    /// A task that completes with <see langword="true"/> when the window asked its WebView to open the developer tools, or
    /// <see langword="false"/> when it cannot: its developer tools are off (<see cref="DesktopWebContentPolicy.DevTools"/>,
    /// by default on only in Development), or the window is not a WebView2 window.
    /// </returns>
    /// <remarks>
    /// <para>
    /// WebView2 windows open Microsoft Edge DevTools (<c>ICoreWebView2::OpenDevToolsWindow</c>), the same window that F12,
    /// Ctrl+Shift+I and Inspect open. While the developer tools are on, the window's system menu (Alt+Space, or a right
    /// click on the title bar) also has an Open DevTools item. DevTools extensions in
    /// <see cref="DesktopHostOptions.DevToolsExtensions"/> appear as panels of that window.
    /// </para>
    /// <para>
    /// WebKitGTK windows (GTK 3 and GTK 4) show WebKit's Web Inspector, as Inspect Element from the page's context menu
    /// does (since 0.23). WKWebView windows return <see langword="false"/>: WKWebView opens its Web Inspector only from
    /// Safari. An installed browser has its own developer tools. The menu bar item of
    /// <see cref="RunicArtifex.Platform.DesktopMenuItem.OpenDevToolsCommandId"/> runs this for the key window.
    /// </para>
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async ValueTask<bool> OpenDevToolsAsync(CancellationToken cancellationToken = default)
    {
        var opened = false;
        await _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.None,
            async () => opened = await _engine.OpenDevToolsAsync(cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        return opened;
    }

    /// <summary>Minimizes the window.</summary>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window has been minimized.</returns>
    /// <remarks>Requires <see cref="DesktopWindowCapabilities.Minimize"/>.</remarks>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask MinimizeAsync(CancellationToken cancellationToken = default)
    {
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.Minimize,
            () => new ValueTask(_engine.MinimizeAsync(cancellationToken)), cancellationToken);
    }

    /// <summary>Maximizes the window, or restores it when it is already maximized.</summary>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window state has changed.</returns>
    /// <remarks>
    /// Requires <see cref="DesktopWindowCapabilities.Maximize"/>. Its result depends on the window's state when the call
    /// reaches it; <see cref="MaximizeAsync"/> and <see cref="RestoreAsync"/> ask for a state and do nothing when the window
    /// is in it already.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask ToggleMaximizedAsync(CancellationToken cancellationToken = default)
    {
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.Maximize,
            () => new ValueTask(_engine.MaximizeAsync(cancellationToken)), cancellationToken);
    }

    /// <summary>Enters or leaves full screen.</summary>
    /// <param name="fullScreen"><see langword="true"/> to fill the window's monitor without a frame; <see langword="false"/> to return to its bounds before.</param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window has been asked to change; <see cref="StateChanged"/> reports the change.</returns>
    /// <remarks>
    /// Requires <see cref="DesktopWindowCapabilities.FullScreen"/>. Does nothing when the window already is, or is not,
    /// full-screen. On macOS the window moves into its own full-screen space with AppKit's animation, so
    /// <see cref="DesktopWindowState.IsFullScreen"/> changes when the animation ends. <see cref="DesktopWindowState.Placement"/>
    /// records the state, so a window closed full-screen opens full-screen again.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="InvalidOperationException"><paramref name="fullScreen"/> is <see langword="false"/> for a <see cref="DesktopWindowOptions.Kiosk"/> window, which stays full-screen.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask SetFullScreenAsync(bool fullScreen, CancellationToken cancellationToken = default)
    {
        if (!fullScreen && IsOpen && _engine.IsKiosk)
        {
            throw new InvalidOperationException("A kiosk window stays full-screen.");
        }
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.FullScreen,
            () => _engine.SetFullScreenAsync(fullScreen, cancellationToken), cancellationToken);
    }

    /// <summary>Moves the window to a monitor, centered on its work area and shrunk to fit it.</summary>
    /// <param name="monitorId">The <see cref="RunicArtifex.Platform.DesktopMonitor.Id"/> of a connected monitor, from <see cref="DesktopHost.Monitors"/>.</param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window has moved.</returns>
    /// <remarks>
    /// Requires <see cref="DesktopWindowCapabilities.MonitorPlacement"/>. A maximized window moves maximized. A
    /// full-screen window moves full-screen on Windows; macOS keeps a full-screen window in its space, and moves it
    /// when it leaves full screen.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="monitorId"/> is empty, or no connected monitor has this identifier.</exception>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask MoveToMonitorAsync(string monitorId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(monitorId);
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.MonitorPlacement,
            () => _engine.MoveToMonitorAsync(monitorId, cancellationToken), cancellationToken);
    }

    /// <summary>Resizes the window.</summary>
    /// <param name="width">The new width in pixels.</param>
    /// <param name="height">The new height in pixels.</param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window has been resized.</returns>
    /// <remarks>
    /// Requires <see cref="DesktopWindowCapabilities.Resize"/>. The units are those of <see cref="DesktopWindowState.Width"/>,
    /// which on Windows round device-independent pixels; to move and resize by an exact amount in one operation, use
    /// <see cref="SetBoundsAsync"/> with <see cref="DesktopWindowState.Bounds"/>.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is not positive.</exception>
    public ValueTask ResizeAsync(int width, int height, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        return RequireAndResize((uint)width, (uint)height, cancellationToken);
    }

    /// <summary>Moves the window to a screen position.</summary>
    /// <param name="x">The new horizontal position in pixels; negative values are left of the primary screen's origin.</param>
    /// <param name="y">The new vertical position in pixels; negative values are above the primary screen's origin.</param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window has been moved.</returns>
    /// <remarks>
    /// Requires <see cref="DesktopWindowCapabilities.Move"/>. Moving and then resizing shows the window moved but not
    /// yet resized in between; <see cref="SetBoundsAsync"/> does both in one operation. On macOS a position that would
    /// put the title bar behind a menu bar, such as <c>y</c> 0, puts it just below the menu bar (the work area's top),
    /// as <see cref="SetBoundsAsync"/> does.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask MoveAsync(int x, int y, CancellationToken cancellationToken = default) =>
        RequireAndMove(x, y, cancellationToken);

    /// <summary>Moves and resizes the window in one native operation, in units that round-trip exactly.</summary>
    /// <param name="bounds">
    /// The new frame in the units of <see cref="DesktopWindowState.Bounds"/>: physical pixels on Windows, points on macOS,
    /// logical pixels on Linux (see <see cref="DesktopWindowBounds"/>). <see cref="DesktopWindowBounds.X"/> and
    /// <see cref="DesktopWindowBounds.Y"/> <see langword="null"/> keep the top-left corner where it is.
    /// <see cref="DesktopWindowBounds.Scale"/> is ignored.
    /// </param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window has been asked to take the bounds; <see cref="StateChanged"/> reports them.</returns>
    /// <remarks>
    /// <para>
    /// Requires <see cref="DesktopWindowCapabilities.Bounds"/>. Unlike <see cref="MoveAsync"/> followed by
    /// <see cref="ResizeAsync"/>, the window never shows at the new position with the old size: Windows sets both with one
    /// <c>SetWindowPos</c>, macOS with one <c>setFrame:display:</c>, GTK 3 sends one configure request
    /// (<c>gtk_window_move</c> and <c>gtk_window_resize</c> in one main-loop turn), and GTK 4 on X11 one
    /// <c>XMoveResizeWindow</c>. Bounds read from <see cref="DesktopWindowState.Bounds"/> set the same frame again, so a
    /// window grown with <see cref="DesktopWindowBounds.Expand"/> and shrunk again is exactly as before:
    /// </para>
    /// <code>
    /// var bounds = window.State!.Bounds!;
    /// await window.SetBoundsAsync(bounds.Expand(DesktopWindowEdge.Left, 372)); // the right edge stays in place
    /// </code>
    /// <para>
    /// The platform still applies the window's minimum size, and a window manager may adjust the frame, as it may for
    /// <see cref="MoveAsync"/>.
    /// </para>
    /// <para>Refusals:</para>
    /// <list type="bullet">
    /// <item><description>An installed browser, a custom window host without <see cref="IDesktopBoundsWindowHost"/>, and
    /// WPF's <c>RaxWebView</c>, whose WPF window the application sizes itself, lack the capability
    /// (<c>window-capability-unavailable</c>). A serve-only application has no <see cref="DesktopWindow"/>, and a hosted
    /// application's guest (<c>rax-host/1</c>) only asks its host to move or resize the window; the host application's
    /// <see cref="DesktopWindow"/> of a hosted window sets bounds as any other.</description></item>
    /// <item><description>On Wayland, a position fails with <c>window-position-unavailable</c>: pass bounds without
    /// <see cref="DesktopWindowBounds.X"/> and <see cref="DesktopWindowBounds.Y"/>, which only resize the window.</description></item>
    /// <item><description>A maximized, full-screen or minimized window fails with <see cref="InvalidOperationException"/>:
    /// its frame belongs to the desktop until it is restored.</description></item>
    /// </list>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="bounds"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The width or height is not positive, or only one of <see cref="DesktopWindowBounds.X"/> and
    /// <see cref="DesktopWindowBounds.Y"/> is set.
    /// </exception>
    /// <exception cref="InvalidOperationException">The window is maximized, full-screen or minimized.</exception>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">
    /// The window lacks the required capability (<c>window-capability-unavailable</c>), or cannot be positioned
    /// (<c>window-position-unavailable</c>).
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask SetBoundsAsync(DesktopWindowBounds bounds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bounds);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            throw new ArgumentException($"The bounds need a positive width and height, not {bounds.Width}x{bounds.Height}.", nameof(bounds));
        }
        if (bounds.X is null != bounds.Y is null)
        {
            throw new ArgumentException("Set both X and Y of the bounds, or neither to keep the window's position.", nameof(bounds));
        }
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.Bounds, () =>
        {
            RequireRestored();
            return _engine.SetBoundsAsync(bounds, cancellationToken);
        }, cancellationToken);
    }

    /// <summary>Changes the window's minimum size while it is open.</summary>
    /// <param name="width">The minimum width, or zero for none.</param>
    /// <param name="height">The minimum height, or zero for none.</param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the platform enforces the new minimum.</returns>
    /// <remarks>
    /// <para>
    /// Requires <see cref="DesktopWindowCapabilities.MinimumSize"/>. The values use the units of
    /// <see cref="DesktopWindowOptions.MinimumWidth"/> and <see cref="DesktopWindowOptions.MinimumHeight"/>, which it
    /// replaces, and of <see cref="ResizeAsync"/>: device-independent pixels of the outer frame on Windows, the content
    /// size in points on macOS and in logical pixels on Linux. They stay device-independent, so the minimum keeps its
    /// size when the window moves to a monitor of another scale.
    /// </para>
    /// <para>
    /// The user cannot make the window smaller from then on: Windows answers <c>WM_GETMINMAXINFO</c> with it, macOS sets
    /// <c>contentMinSize</c>, and GTK sets the size request of the window's content. A window that is smaller grows to the
    /// minimum and keeps its top-left corner. A maximized or full-screen window keeps its frame and applies the minimum when
    /// it is restored.
    /// </para>
    /// <para>
    /// Refusals: an installed browser, a custom window host without <see cref="IDesktopBoundsWindowHost"/> and WPF's
    /// <c>RaxWebView</c> lack the capability (<c>window-capability-unavailable</c>).
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is negative.</exception>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="DesktopException">The window lacks the required capability (<c>window-capability-unavailable</c>).</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask SetMinimumSizeAsync(int width, int height, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.MinimumSize,
            () => _engine.SetMinimumSizeAsync(width, height, cancellationToken), cancellationToken);
    }

    // SetBoundsAsync: the frame of a maximized, full-screen or minimized window is the desktop's. The hosts check again on
    // their own thread, where the state cannot change meanwhile.
    private void RequireRestored()
    {
        if (State is { IsMaximized: true } or { IsFullScreen: true } || Activity is { IsMinimized: true })
        {
            throw Internal.WindowBoundsSupport.NotRestored();
        }
    }

    /// <summary>
    /// Sets the file that the window shows a document of: on macOS the title bar's proxy icon and the path menu that
    /// Command-clicking the title opens.
    /// </summary>
    /// <param name="path">The document's fully qualified path, or <see langword="null"/> to remove the icon.</param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window represents the file.</returns>
    /// <remarks>
    /// <para>
    /// On macOS this sets <c>NSWindow.representedURL</c> of the embedded window; the window's title stays the page's
    /// title, so set the page's <c>document.title</c> to the document's name. The file need not exist. In the App
    /// Sandbox, pass the <c>LocalPath</c> of an open document lease (<c>IDocumentFileLease</c>), whose access lets the
    /// title bar show the file's icon.
    /// </para>
    /// <para>
    /// Windows and Linux have no such convention: the call checks its arguments and the window, and does nothing. It
    /// also does nothing for an installed browser or a custom window host; a custom host on macOS can set the property
    /// itself through <see cref="InvokeNativeAsync"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty, not fully qualified, or contains a NUL character.</exception>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask SetRepresentedFileAsync(string? path, CancellationToken cancellationToken = default)
    {
        if (path is not null) DesktopHost.ValidateDocumentPath(path, nameof(path));
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.None,
            () => OperatingSystem.IsMacOS() ? _engine.SetRepresentedFileAsync(path, cancellationToken) : ValueTask.CompletedTask,
            cancellationToken);
    }

    /// <summary>Sets whether the window's document has unsaved changes: on macOS the dot in the close button.</summary>
    /// <param name="edited"><see langword="true"/> while the document has unsaved changes; <see langword="false"/> after it was saved or reverted.</param>
    /// <param name="cancellationToken">Cancels waiting for the window and the queued native operation.</param>
    /// <returns>A task that completes when the window shows the state.</returns>
    /// <remarks>
    /// <para>
    /// On macOS this sets <c>NSWindow.documentEdited</c> of the embedded window. It only marks the window: closing it
    /// still asks <see cref="DesktopWindowOptions.ConfirmCloseAsync"/>, and quitting
    /// <see cref="DesktopHostOptions.ConfirmQuitAsync"/>, which decide about the unsaved changes.
    /// </para>
    /// <para>
    /// Windows and Linux have no such convention: the call checks the window and does nothing, as for an installed
    /// browser or a custom window host. Show unsaved changes in the page or the title there, such as with a leading
    /// <c>•</c> or a trailing <c>*</c>.
    /// </para>
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The surface is disposed, or this window is closed or was replaced.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public ValueTask SetDocumentEditedAsync(bool edited, CancellationToken cancellationToken = default) =>
        _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.None,
            () => OperatingSystem.IsMacOS() ? _engine.SetDocumentEditedAsync(edited, cancellationToken) : ValueTask.CompletedTask,
            cancellationToken);

    private readonly object _closedGate = new();
    private EventHandler? _closedHandlers;
    private int _closedMonitor;
    private int _closedRaised;

    /// <summary>Occurs once after the window has closed.</summary>
    /// <remarks>
    /// <para>
    /// Raised whatever closed the window: the user, <see cref="RequestCloseAsync"/>, <see cref="CloseAsync"/>, disposing
    /// the surface or host, a host shutdown, or the user closing an installed browser's window or the browser itself. It
    /// is the event counterpart of <see cref="WaitForCloseAsync"/>, like <c>Window.Closed</c> in WPF and Avalonia:
    /// <see cref="IsOpen"/> is then <see langword="false"/> and <see cref="State"/> holds the last state to save. The
    /// native window's resources may still be being released; <see cref="WaitForCloseAsync"/> waits for that too.
    /// </para>
    /// <para>
    /// Raised on the thread pool, never on the window's native thread. Watching starts when the first handler is added,
    /// so a handler added after the window closed is still called once if the event has not been raised yet; a handler
    /// added after the event was raised is not called. A handler that throws is logged (event 3013,
    /// <c>WindowClosedHandlerFailed</c>) and does not stop the other handlers. An installed browser's window is noticed
    /// within a fraction of a second, as <see cref="WaitForCloseAsync"/> notices it. On macOS and with the GTK 4 host the
    /// process main thread must run <see cref="DesktopEventLoop.Run(DesktopHostOptions, Func{DesktopHost, Task{int}})"/>.
    /// </para>
    /// </remarks>
    public event EventHandler? Closed
    {
        add
        {
            if (value is null) return;
            lock (_closedGate) _closedHandlers += value;
            if (Interlocked.Exchange(ref _closedMonitor, 1) == 0)
            {
                _ = Task.Run(MonitorCloseAsync);
            }
        }
        remove
        {
            lock (_closedGate) _closedHandlers -= value;
        }
    }

    private static readonly TimeSpan ClosePollInterval = TimeSpan.FromMilliseconds(100);

    private async Task MonitorCloseAsync()
    {
        // The embedded host reports its close at once; a browser presentation is polled like WaitForCloseAsync polls it.
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnPresentationClosed(object? sender, EventArgs args) => signal.TrySetResult();
        _engine.PresentationClosed += OnPresentationClosed;
        try
        {
            while (IsOpen && !signal.Task.IsCompleted && !_closed.Task.IsCompleted)
            {
                // The poll's timer stops when either task completes first (CA2027); the wait never throws.
                await ((Task)Task.WhenAny(signal.Task, _closed.Task)).WaitAsync(ClosePollInterval)
                    .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        finally
        {
            _engine.PresentationClosed -= OnPresentationClosed;
        }
        // The native release that follows may need the thread that owns the window; WaitForCloseAsync joins it.
        ReportClosedActivity();
        RaiseClosed();
    }

    private void RaiseClosed()
    {
        if (Interlocked.Exchange(ref _closedRaised, 1) != 0) return;
        EventHandler? handlers;
        lock (_closedGate) handlers = _closedHandlers;
        if (handlers is null) return;
        foreach (EventHandler handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (_engine.Logger is { } logger)
                    Internal.DesktopLog.WindowClosedHandlerFailed(logger, error, Internal.DesktopLog.ErrorType(error));
                else
                    System.Diagnostics.Trace.TraceError($"A DesktopWindow.Closed handler failed with {error.GetType().FullName}.");
            }
        }
    }

    /// <summary>Waits until this presentation closes while servicing platform window events.</summary>
    /// <param name="cancellationToken">Stops this caller's wait; it does not close the window.</param>
    /// <returns>A task that completes when the window has closed and its native resources have been released.</returns>
    /// <remarks>
    /// <para>
    /// On macOS and with the GTK 4 host the process main thread must run <see cref="DesktopEventLoop.Run(DesktopHostOptions, Func{DesktopHost, Task{int}})"/>,
    /// which services native window events while the application awaits this method.
    /// </para>
    /// <para>
    /// A window with a close drain (<see cref="DesktopWindowOptions.CloseDrainAsync"/>) stays open while it drains, so
    /// this returns once the drain ended and the window closed. An installed browser cannot stay open: there the drain
    /// runs once its window is gone, and this returns after it.
    /// </para>
    /// </remarks>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public async ValueTask WaitForCloseAsync(CancellationToken cancellationToken = default)
    {
        while ((Volatile.Read(ref _disposed) != 0 && !_closed.Task.IsCompleted)
            || IsOpen)
        {
            ServiceNativeEvents();
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }

        // A window that could not stay open drains once it is gone (DesktopWindowOptions.CloseDrainAsync, sdk#900).
        if (HasCloseDrain && !DrainsVisibly)
            await DrainAsync(_surface.IsShuttingDown ? DesktopCloseReason.Shutdown : DesktopCloseReason.User)
                .WaitAsync(cancellationToken).ConfigureAwait(false);

        // Native destruction can precede asynchronously queued native release work.
        // Join that cleanup while the process main thread can still service it.
        var close = CloseAsync(CancellationToken.None).AsTask();
        while (!close.IsCompleted)
        {
            ServiceNativeEvents();
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }
        await close.ConfigureAwait(false);
    }

    // Both calls are no-ops away from the thread that owns the native event loop.
    private void ServiceNativeEvents()
    {
        if (OperatingSystem.IsMacOS())
        {
            Internal.MacOsWkWebViewHost.ProcessPendingMainThreadWork();
        }
        _engine.ProcessEmbeddedHostEvents();
    }

    /// <summary>Requests closing, awaiting the same confirmation as the native close button.</summary>
    /// <remarks>
    /// Cancelling the caller stops its wait, without cancelling another caller's shared decision. A window with a close
    /// drain (<see cref="DesktopWindowOptions.CloseDrainAsync"/>) returns <see langword="true"/> as soon as the close was
    /// approved, while it stays open and drains; a request during the drain also returns <see langword="true"/> and
    /// changes nothing. <see cref="WaitForCloseAsync"/> waits for the window itself.
    /// </remarks>
    public ValueTask<bool> RequestCloseAsync(CancellationToken cancellationToken = default)
        => IsOpen ? _surface.RequestCloseWindowAsync(this, DesktopCloseReason.Request, cancellationToken) : ValueTask.FromResult(true);

    /// <summary>Forcibly closes this window without awaiting confirmation. Use RequestCloseAsync for user actions.</summary>
    /// <param name="cancellationToken">Stops this caller's wait. The close itself always proceeds and is shared by every caller.</param>
    /// <returns>A task that completes when the window has closed.</returns>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled before the close completed.</exception>
    public ValueTask CloseAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            // A forced close ends a visible drain (DesktopWindowOptions.CloseDrainAsync); the window closes at once.
            if (DrainsVisibly) EndDrain();
            _ = CloseCoreAsync();
        }
        return new ValueTask(_closed.Task.WaitAsync(cancellationToken));
    }

    private async Task CloseCoreAsync()
    {
        try
        {
            await _surface.CloseWindowAsync(this).ConfigureAwait(false);
            CloseSidePanelWithWindow();
            _engine.EmbeddedWindowStateChanged -= OnEngineStateChanged;
            _engine.EmbeddedWindowActivityChanged -= OnEngineActivityChanged;
            _engine.PresentationClosed -= OnEnginePresentationClosed;
            ReportClosedActivity();
            _closed.TrySetResult();
        }
        catch (Exception exception)
        {
            _closed.TrySetException(exception);
        }
    }

    /// <summary>Forcibly closes the window, like <see cref="CloseAsync(CancellationToken)"/>.</summary>
    public async ValueTask DisposeAsync()
    {
        await CloseAsync(CancellationToken.None).ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    private ValueTask RequireAndResize(uint width, uint height, CancellationToken cancellationToken)
    {
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.Resize,
            () => _engine.ResizePresentationAsync(width, height, cancellationToken), cancellationToken);
    }

    private ValueTask RequireAndMove(int x, int y, CancellationToken cancellationToken)
    {
        return _surface.RunWindowOperationAsync(this, DesktopWindowCapabilities.Move,
            () => _engine.MovePresentationAsync(x, y, cancellationToken), cancellationToken);
    }

    // The monitors of the window's host, for its platform services.
    internal RunicArtifex.Platform.IDesktopMonitors Monitors => _surface.Monitors;

    internal void RequireCapability(DesktopWindowCapabilities capability)
    {
        // None: an operation that any open window accepts, and that does nothing where it does not apply.
        if (capability != DesktopWindowCapabilities.None && (Capabilities & capability) != capability)
        {
            var missing = capability & ~Capabilities;
            throw new DesktopException(
                DesktopErrorCategory.Unavailable,
                "window-capability-unavailable",
                $"The window lacks DesktopWindowCapabilities.{missing}. {_engine.CapabilityRefusal(missing)}");
        }
    }
}
