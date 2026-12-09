using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using RunicArtifex.Application.Views;
using RunicArtifex.Navigation;
using RunicArtifex.Platform;

namespace RunicArtifex.Application.Testing;

/// <summary>
/// A recording <see cref="IRaxWindowPresentation"/> for ViewModel tests: it records every request, behaves like a
/// window that obeys them, and lets the test set the activity, for example to check that a ViewModel pauses polling
/// while its Window is inactive.
/// </summary>
/// <remarks>
/// <para>
/// Register it for the window's scope with <see cref="RaxTestWindowPresentationServiceCollectionExtensions.AddRaxTestWindowPresentation"/>.
/// The scope's <see cref="IRaxWindowPresentation"/> is then the same per-Window presentation an application gets,
/// with this fake as its host: changes reach the ViewModel in a turn of the window's model context after the request
/// that caused them completed, a handler that throws is logged (event 1130) without stopping the others, and once the
/// scope is disposed requests report <see cref="PlatformUnavailableReason.OwnerClosed"/>.
/// <see cref="RaxWindowTestHost{TViewModel}.Presentation"/> returns the fake,
/// <see cref="RaxWindowTestHost{TViewModel}.SetWindowActivityAsync"/> changes its activity and waits until the
/// ViewModel received it, and <see cref="RaxWindowTestHost{TViewModel}.FlushWindowPresentationAsync"/> waits for the
/// changes a command's requests caused:
/// <code>
/// await using var services = new ServiceCollection().AddRaxViews().AddScoped&lt;InboxViewModel&gt;()
///     .AddRaxTestWindowPresentation().BuildServiceProvider();
/// await using var scope = services.CreateAsyncScope();
/// using var host = RaxWindowTestHost.Create&lt;InboxViewModel&gt;(scope.ServiceProvider);
/// (await host.Root.ExecuteAsync(vm =&gt; vm.HideToTrayCommand)).ThrowIfFailed();
/// Assert.False(host.Presentation!.IsVisible);
/// await host.SetWindowActivityAsync(RaxWindowActivity.Assumed);
/// </code>
/// </para>
/// <para>
/// It behaves as a desktop window does: a successful <see cref="PresentAsync"/> shows, restores and activates it,
/// <see cref="MinimizeAsync"/> minimizes it, <see cref="SetVisibleAsync"/> with <see langword="false"/> hides it, and
/// with <see langword="true"/> shows it again without restoring it, so a minimized window stays minimized, as Win32's
/// <c>SW_SHOW</c> leaves it. A request whose feature is not in <see cref="Features"/> reports
/// <see cref="PlatformUnavailableReason.BackendUnavailable"/> without changing anything; <see cref="Respond"/> chooses
/// another result.
/// </para>
/// <para>
/// Used directly, as a ViewModel built by hand takes it or as <c>AddRaxTestWindowPresentation(immediate: true)</c>
/// registers it, the fake raises its changes on the calling thread at once, inside the request, and keeps answering
/// after the scope ends. A change that a handler causes is raised after that handler returns, not inside it.
/// </para>
/// <para>
/// It also decides a side panel (<see cref="OpenSidePanelAsync"/>) as a Runic Artifex
/// Desktop window on Windows does: an 860-wide window at <see cref="WindowX"/> 530 on a 1920-wide work area that grows
/// on the panel's edge and shrinks back when it closes. <see cref="IsMaximized"/>, <see cref="IsSnapped"/>, the
/// activity, <see cref="IsFullScreen"/> and the room produce the refusals; <see cref="SetSidePanelRefusal"/> chooses
/// one, and <see cref="CloseSidePanel"/> closes the panel as its page or a crash would.
/// </para>
/// <para>
/// It keeps a placement as a desktop window does (<see cref="Placement"/>, at 100, 100 with 800 by 600 at first):
/// <see cref="MaximizeAsync"/> maximizes it and <see cref="RestoreAsync"/> returns it to normal, both leaving full screen
/// and restoring a minimized window; <see cref="SetPlacementAsync"/> takes the placement's bounds and state as a
/// desktop that fits them on its monitors would, here unchanged; and <see cref="SetPlacement"/> moves the window as its
/// user would, without recording a request.
/// </para>
/// </remarks>
public sealed class RaxTestWindowPresentation : IRaxWindowPresentation
{
    /// <summary>Every feature a desktop window can have.</summary>
    public const RaxWindowPresentationFeatures AllFeatures = RaxWindowPresentationFeatures.Present |
        RaxWindowPresentationFeatures.Minimize | RaxWindowPresentationFeatures.Visibility |
        RaxWindowPresentationFeatures.FullScreen | RaxWindowPresentationFeatures.DocumentEdited |
        RaxWindowPresentationFeatures.ColorScheme | RaxWindowPresentationFeatures.PerWindowColorScheme |
        RaxWindowPresentationFeatures.Activity | RaxWindowPresentationFeatures.OwnedWindows |
        RaxWindowPresentationFeatures.SidePanel | RaxWindowPresentationFeatures.Maximize | RaxWindowPresentationFeatures.Placement;

    private static readonly PlatformResult<PlatformUnit> Done = new PlatformResult<PlatformUnit>.Success(new PlatformUnit());
    private static readonly PlatformResult<PlatformUnit> Unsupported = new PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.BackendUnavailable);

    private readonly object _gate = new();
    private readonly List<RaxWindowPresentationRequest> _requests = [];
    private readonly Queue<Action> _raises = new();
    private bool _raising;
    private RaxWindowActivity _activity;
    // The window's own state, from which the activity follows: hidden and minimized are independent, as on the desktop.
    private bool _hidden;
    private bool _minimized;
    private bool _maximized;
    // The bounds the window restores to, without its state.
    private RaxWindowPlacement _restored = new() { X = 100, Y = 100, Width = 800, Height = 600 };
    private DesktopColorScheme _colorScheme;

    /// <summary>Creates a window that is active and visible, with every feature.</summary>
    public RaxTestWindowPresentation() : this(AllFeatures, RaxWindowActivity.Assumed)
    {
    }

    /// <summary>Creates a window with <paramref name="features"/> and <paramref name="activity"/>.</summary>
    /// <param name="features">What the window can do, such as <see cref="RaxWindowPresentationFeatures.Present"/> alone for a CS-WebUI window.</param>
    /// <param name="activity">The activity it starts with.</param>
    public RaxTestWindowPresentation(RaxWindowPresentationFeatures features, RaxWindowActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        Features = features;
        _activity = activity;
        _minimized = activity.IsMinimized;
        _hidden = !activity.IsVisible && !activity.IsMinimized;
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public event EventHandler<RaxWindowActivityChangedEventArgs>? ActivityChanged;

    /// <summary>Gets or sets what the window can do; the default is <see cref="AllFeatures"/>.</summary>
    public RaxWindowPresentationFeatures Features { get; set; }

    /// <summary>
    /// Gets or sets the result of each request whose feature is in <see cref="Features"/>, or <see langword="null"/> for
    /// success. A request that does not succeed changes nothing.
    /// </summary>
    /// <remarks>For example, a desktop that keeps another application in front:
    /// <c>request =&gt; request.Kind == RaxWindowPresentationRequestKind.Present ? new PlatformResult&lt;PlatformUnit&gt;.Failed(PlatformFailureCode.PermissionDenied) : null</c>.</remarks>
    public Func<RaxWindowPresentationRequest, PlatformResult<PlatformUnit>?>? Respond { get; set; }

    /// <summary>Gets every request in the order it arrived, including those that did not succeed.</summary>
    public IReadOnlyList<RaxWindowPresentationRequest> Requests
    {
        get { lock (_gate) return [.. _requests]; }
    }

    /// <summary>Gets how many times the window was asked to present itself.</summary>
    public int PresentCount
    {
        get { lock (_gate) return _requests.Count(static request => request.Kind == RaxWindowPresentationRequestKind.Present); }
    }

    /// <summary>Gets whether the window is full-screen after the requests so far.</summary>
    public bool IsFullScreen
    {
        get;
        private set
        {
            if (field == value) return;
            field = value;
            PlacementChanged();
        }
    }

    /// <inheritdoc />
    /// <remarks><see langword="null"/> without <see cref="RaxWindowPresentationFeatures.Placement"/> in <see cref="Features"/>.</remarks>
    public RaxWindowPlacement? Placement
    {
        get
        {
            if ((Features & RaxWindowPresentationFeatures.Placement) == 0) return null;
            lock (_gate) return _restored with { Maximized = _maximized, FullScreen = IsFullScreen };
        }
    }

    /// <summary>
    /// Moves, resizes, maximizes or restores the window as its user would, and raises <see cref="PropertyChanged"/> for
    /// <see cref="Placement"/> on the calling thread when it changed. Not recorded as a request.
    /// </summary>
    /// <param name="placement">
    /// The window's new placement; <see langword="null"/> <see cref="RaxWindowPlacement.X"/> and
    /// <see cref="RaxWindowPlacement.Y"/> keep its position, and a width or height of zero or less keeps that dimension.
    /// </param>
    public void SetPlacement(RaxWindowPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(placement);
        Place(placement);
    }

    private void Place(RaxWindowPlacement placement)
    {
        lock (_gate)
        {
            _restored = new RaxWindowPlacement
            {
                X = placement.X ?? _restored.X,
                Y = placement.Y ?? _restored.Y,
                Width = placement.Width > 0 ? placement.Width : _restored.Width,
                Height = placement.Height > 0 ? placement.Height : _restored.Height,
            };
            _maximized = placement.Maximized;
        }
        IsFullScreen = placement.FullScreen;
        PlacementChanged();
    }

    // Raised for every change of the bounds or state; the per-Window presentation reports only actual changes.
    private void PlacementChanged()
    {
        if ((Features & RaxWindowPresentationFeatures.Placement) != 0) RaiseInOrder(() => Raise(nameof(Placement)));
    }

    /// <summary>Gets whether the window's document is marked edited after the requests so far.</summary>
    public bool IsDocumentEdited { get; private set; }

    /// <inheritdoc />
    public RaxWindowActivity Activity => Volatile.Read(ref _activity);

    /// <inheritdoc />
    public bool IsActive => Activity.IsActive;

    /// <inheritdoc />
    public bool IsMinimized => Activity.IsMinimized;

    /// <inheritdoc />
    public bool IsVisible => Activity.IsVisible;

    /// <inheritdoc />
    public DesktopColorScheme ColorScheme => _colorScheme;

    /// <summary>
    /// Changes the activity as the desktop would, and raises <see cref="ActivityChanged"/> and
    /// <see cref="PropertyChanged"/> on the calling thread when it changed.
    /// </summary>
    /// <param name="activity">The new activity.</param>
    public void SetActivity(RaxWindowActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        lock (_gate)
        {
            _minimized = activity.IsMinimized;
            _hidden = !activity.IsVisible && !activity.IsMinimized;
        }
        Change(activity);
    }

    private void Change(RaxWindowActivity activity)
    {
        RaxWindowActivity previous;
        lock (_gate)
        {
            previous = _activity;
            if (Equals(previous, activity)) return;
            Volatile.Write(ref _activity, activity);
        }
        RaiseInOrder(() =>
        {
            if (previous.IsActive != activity.IsActive) Raise(nameof(IsActive));
            if (previous.IsMinimized != activity.IsMinimized) Raise(nameof(IsMinimized));
            if (previous.IsVisible != activity.IsVisible) Raise(nameof(IsVisible));
            Raise(nameof(Activity));
            ActivityChanged?.Invoke(this, new RaxWindowActivityChangedEventArgs(previous, activity));
        });
    }

    /// <summary>Makes the window active and visible, or inactive and still visible, as switching to another window does.</summary>
    /// <param name="active">Whether the window has the keyboard focus.</param>
    public void SetActive(bool active) => SetActivity(active
        ? new RaxWindowActivity(IsActive: true, IsMinimized: false, IsVisible: true)
        : Activity with { IsActive = false });

    /// <summary>Clears <see cref="Requests"/>.</summary>
    public void ClearRequests()
    {
        lock (_gate) _requests.Clear();
    }

    /// <inheritdoc />
    public ValueTask<PlatformResult<PlatformUnit>> PresentAsync(DesktopActivationContext? activation = null, CancellationToken cancellationToken = default) =>
        Request(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.Present) { Activation = activation },
            RaxWindowPresentationFeatures.Present, () => Apply(hidden: false, minimized: false, active: true), cancellationToken);

    /// <inheritdoc />
    public ValueTask<PlatformResult<PlatformUnit>> MinimizeAsync(CancellationToken cancellationToken = default) =>
        Request(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.Minimize), RaxWindowPresentationFeatures.Minimize,
            () => Apply(_hidden, minimized: true, active: false), cancellationToken);

    /// <inheritdoc />
    public ValueTask<PlatformResult<PlatformUnit>> SetVisibleAsync(bool visible, CancellationToken cancellationToken = default) =>
        Request(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.SetVisible) { Value = visible },
            RaxWindowPresentationFeatures.Visibility,
            // Showing neither restores nor activates the window.
            () =>
            {
                Apply(hidden: !visible, _minimized, active: visible && Activity.IsActive);
                VisibilitySet?.Invoke(visible);
            }, cancellationToken);

    /// <inheritdoc />
    public ValueTask<PlatformResult<PlatformUnit>> SetFullScreenAsync(bool fullScreen, CancellationToken cancellationToken = default) =>
        Request(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.SetFullScreen) { Value = fullScreen },
            RaxWindowPresentationFeatures.FullScreen, () => IsFullScreen = fullScreen, cancellationToken);

    /// <inheritdoc />
    public ValueTask<PlatformResult<PlatformUnit>> SetDocumentEditedAsync(bool edited, CancellationToken cancellationToken = default) =>
        Request(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.SetDocumentEdited) { Value = edited },
            RaxWindowPresentationFeatures.DocumentEdited, () => IsDocumentEdited = edited, cancellationToken);

    /// <inheritdoc />
    public ValueTask<PlatformResult<PlatformUnit>> SetColorSchemeAsync(DesktopColorScheme colorScheme, CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(colorScheme)) throw new ArgumentOutOfRangeException(nameof(colorScheme));
        return Request(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.SetColorScheme) { ColorScheme = colorScheme },
            RaxWindowPresentationFeatures.ColorScheme, () =>
            {
                if (_colorScheme == colorScheme) return;
                _colorScheme = colorScheme;
                RaiseInOrder(() => Raise(nameof(ColorScheme)));
            }, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Recorded as <see cref="RaxWindowPresentationRequestKind.Maximize"/>. It leaves full screen and restores a minimized
    /// window maximized, which activates it, as on Windows; a hidden window stays hidden.
    /// </remarks>
    public ValueTask<PlatformResult<PlatformUnit>> MaximizeAsync(CancellationToken cancellationToken = default) =>
        Request(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.Maximize), RaxWindowPresentationFeatures.Maximize,
            () => ShowState(maximized: true), cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// Recorded as <see cref="RaxWindowPresentationRequestKind.Restore"/>. It leaves full screen and maximized and
    /// restores a minimized window to normal, which activates it, as on Windows; a hidden window stays hidden.
    /// </remarks>
    public ValueTask<PlatformResult<PlatformUnit>> RestoreAsync(CancellationToken cancellationToken = default) =>
        Request(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.Restore), RaxWindowPresentationFeatures.Maximize,
            () => ShowState(maximized: false), cancellationToken);

    /// <inheritdoc />
    /// <remarks>
    /// Recorded as <see cref="RaxWindowPresentationRequestKind.SetPlacement"/> with the placement as passed. The window
    /// takes its bounds and state; a minimized or hidden window stays so.
    /// </remarks>
    public ValueTask<PlatformResult<PlatformUnit>> SetPlacementAsync(RaxWindowPlacement placement, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(placement);
        if (placement.X is null != placement.Y is null)
            throw new ArgumentException("Set both X and Y of the placement, or neither to keep the Window's position.", nameof(placement));
        return Request(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.SetPlacement) { Placement = placement },
            RaxWindowPresentationFeatures.Placement, () => Place(placement), cancellationToken);
    }

    private void ShowState(bool maximized)
    {
        bool wasMinimized;
        lock (_gate)
        {
            wasMinimized = _minimized;
            _maximized = maximized;
        }
        IsFullScreen = false;
        PlacementChanged();
        if (wasMinimized) Apply(_hidden, minimized: false, active: true);
    }

    // Raised after SetVisibleAsync hid or showed the window: the test host hides and shows its owned Windows with it.
    internal event Action<bool>? VisibilitySet;

    // The test host hides or shows an owned Window with its owner, as Runic Artifex Desktop does, without recording a request.
    internal void SetVisibleWithOwner(bool visible) =>
        Apply(hidden: !visible, _minimized, active: visible && Activity.IsActive);

    private void Apply(bool hidden, bool minimized, bool active)
    {
        lock (_gate) (_hidden, _minimized) = (hidden, minimized);
        Change(new RaxWindowActivity(IsActive: active && !hidden && !minimized, IsMinimized: minimized, IsVisible: !hidden && !minimized));
    }

    private ValueTask<PlatformResult<PlatformUnit>> Request(RaxWindowPresentationRequest request, RaxWindowPresentationFeatures feature,
        Action apply, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate) _requests.Add(request);
        var result = (Features & feature) == 0 ? Unsupported : Respond?.Invoke(request) ?? Done;
        if (result is PlatformResult<PlatformUnit>.Success) apply();
        return ValueTask.FromResult(result);
    }

    // A change that a handler causes is raised once the handlers of the current one returned.
    private void RaiseInOrder(Action raise)
    {
        lock (_raises)
        {
            _raises.Enqueue(raise);
            if (_raising) return;
            _raising = true;
        }
        while (true)
        {
            Action next;
            lock (_raises)
            {
                if (!_raises.TryDequeue(out next!))
                {
                    _raising = false;
                    return;
                }
            }
            next();
        }
    }

    private void Raise(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    // sdk#864, P5: the side panel, decided as a Desktop window on Windows decides it (side-panel/DESIGN.md §3.2).
    private TestSidePanel? _sidePanel;
    private RaxSidePanelRefusal? _sidePanelRefusal;

    /// <summary>Gets or sets the left edge of the window's frame on the work area, panel included; 530 by default, centred.</summary>
    public int WindowX { get; set; } = 530;

    /// <summary>Gets or sets the width of the window's frame, panel included; 860 by default. An open panel adds its width, closing it subtracts it.</summary>
    public int WindowWidth { get; set; } = 860;

    /// <summary>Gets or sets the width of the monitor's work area; 1920 by default.</summary>
    public int WorkAreaWidth { get; set; } = 1920;

    /// <summary>Gets or sets whether the window is maximized, which refuses a side panel with <see cref="RaxSidePanelRefusal.Maximized"/>.</summary>
    /// <remarks>
    /// <see cref="MaximizeAsync"/>, <see cref="RestoreAsync"/> and <see cref="SetPlacementAsync"/> change it too, and
    /// <see cref="Placement"/> reports it.
    /// </remarks>
    public bool IsMaximized
    {
        get { lock (_gate) return _maximized; }
        set
        {
            lock (_gate) _maximized = value;
        }
    }

    /// <summary>Gets or sets whether the desktop arranged the window, which refuses a side panel with <see cref="RaxSidePanelRefusal.Snapped"/>.</summary>
    public bool IsSnapped { get; set; }

    /// <summary>Gets or sets whether the window lays out right to left, so <see cref="RaxSidePanelEdge.End"/> is its left edge.</summary>
    public bool IsRightToLeft { get; set; }

    /// <summary>
    /// Makes every side panel request refuse with <paramref name="reason"/>, after <see cref="RaxSidePanelRefusal.Unsupported"/>
    /// and <see cref="RaxSidePanelRefusal.AlreadyOpen"/>, until it is set to <see langword="null"/>: for example
    /// <see cref="RaxSidePanelRefusal.PositionUnavailable"/> as on Wayland, or <see cref="RaxSidePanelRefusal.LoadFailed"/>.
    /// </summary>
    /// <param name="reason">The refusal, or <see langword="null"/> to decide from the window's state and room again.</param>
    /// <remarks>
    /// Without it the window refuses as a desktop window does: <see cref="RaxSidePanelRefusal.Unsupported"/> without
    /// <see cref="RaxWindowPresentationFeatures.SidePanel"/> in <see cref="Features"/>, then
    /// <see cref="RaxSidePanelRefusal.AlreadyOpen"/>, <see cref="RaxSidePanelRefusal.Minimized"/> (also hidden),
    /// <see cref="RaxSidePanelRefusal.FullScreen"/>, <see cref="RaxSidePanelRefusal.Maximized"/>,
    /// <see cref="RaxSidePanelRefusal.Snapped"/> and <see cref="RaxSidePanelRefusal.NoRoom"/>: the window, grown by
    /// the panel on its edge, would leave the work area, or the panel is wider than half of it.
    /// </remarks>
    public void SetSidePanelRefusal(RaxSidePanelRefusal? reason)
    {
        lock (_gate) _sidePanelRefusal = reason;
    }

    /// <inheritdoc />
    public IRaxSidePanel? SidePanel => Volatile.Read(ref _sidePanel);

    /// <inheritdoc />
    /// <remarks>The request is recorded; an open panel grows <see cref="WindowWidth"/>, and on the left edge moves <see cref="WindowX"/>.</remarks>
    public ValueTask<RaxSidePanelResult> OpenSidePanelAsync(RaxSidePanelOptions options, CancellationToken cancellationToken = default)
    {
        RaxSidePanelOptions.Validate(options);
        cancellationToken.ThrowIfCancellationRequested();
        TestSidePanel panel;
        lock (_gate)
        {
            _requests.Add(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.OpenSidePanel)
            {
                SidePanel = options, Edge = options.Edge, Width = options.Width,
            });
            var left = IsLeft(options.Edge);
            if ((Features & RaxWindowPresentationFeatures.SidePanel) == 0) return Refused(RaxSidePanelRefusal.Unsupported);
            if (_sidePanel is not null) return Refused(RaxSidePanelRefusal.AlreadyOpen);
            if (CheckSidePanel(left ? WindowX - options.Width : WindowX, WindowWidth + options.Width, options.Width) is { } refusal)
                return Refused(refusal);
            if (left) WindowX -= options.Width;
            WindowWidth += options.Width;
            panel = new TestSidePanel(this, left, options.Width);
            Volatile.Write(ref _sidePanel, panel);
        }
        RaiseInOrder(() => Raise(nameof(SidePanel)));
        return ValueTask.FromResult<RaxSidePanelResult>(new RaxSidePanelResult.Opened(panel));

        static ValueTask<RaxSidePanelResult> Refused(RaxSidePanelRefusal reason) =>
            ValueTask.FromResult<RaxSidePanelResult>(new RaxSidePanelResult.Refused(reason));
    }

    /// <summary>
    /// Closes the open side panel as its page or the desktop would: <see cref="RaxSidePanelCloseReason.Closed"/> for
    /// <c>window.close()</c> in the panel's page, <see cref="RaxSidePanelCloseReason.Crashed"/> for a crashed page, or
    /// <see cref="RaxSidePanelCloseReason.WindowClosed"/>. Does nothing without one. Not recorded as a request.
    /// </summary>
    /// <param name="reason">Why the panel closed.</param>
    public void CloseSidePanel(RaxSidePanelCloseReason reason) => Volatile.Read(ref _sidePanel)?.Close(reason);

    private bool IsLeft(RaxSidePanelEdge edge) => edge switch
    {
        RaxSidePanelEdge.Left => true,
        RaxSidePanelEdge.Right => false,
        RaxSidePanelEdge.Start => !IsRightToLeft,
        _ => IsRightToLeft,
    };

    // The refusal of a window whose frame would be x and width with a panel of panelWidth. Called under _gate.
    private RaxSidePanelRefusal? CheckSidePanel(int x, int width, int panelWidth)
    {
        if (_sidePanelRefusal is { } refusal) return refusal;
        if (_minimized || _hidden) return RaxSidePanelRefusal.Minimized;
        if (IsFullScreen) return RaxSidePanelRefusal.FullScreen;
        if (_maximized) return RaxSidePanelRefusal.Maximized;
        if (IsSnapped) return RaxSidePanelRefusal.Snapped;
        if (x < 0 || x + width > WorkAreaWidth || panelWidth * 2 > WorkAreaWidth) return RaxSidePanelRefusal.NoRoom;
        return null;
    }

    private void Record(RaxWindowPresentationRequest request)
    {
        lock (_gate) _requests.Add(request);
    }

    // The fake's panel: it changes the window's frame as Desktop does, and raises Closed once.
    private sealed class TestSidePanel(RaxTestWindowPresentation window, bool left, int width) : IRaxSidePanel
    {
        private readonly object _gate = new();
        private EventHandler<RaxSidePanelClosedEventArgs>? _closedHandlers;
        private bool _left = left;
        private int _width = width;
        private bool _open = true;

        public RaxSidePanelEdge Edge
        {
            get { lock (window._gate) return _left ? RaxSidePanelEdge.Left : RaxSidePanelEdge.Right; }
        }

        public int Width
        {
            get { lock (window._gate) return _width; }
        }

        public bool IsOpen
        {
            get { lock (window._gate) return _open; }
        }

        public event EventHandler<RaxSidePanelClosedEventArgs>? Closed
        {
            add { lock (_gate) if (IsOpen) _closedHandlers += value; }
            remove { lock (_gate) _closedHandlers -= value; }
        }

        public ValueTask<RaxSidePanelRefusal?> MoveToEdgeAsync(RaxSidePanelEdge edge, CancellationToken cancellationToken = default)
        {
            RaxSidePanelOptions.ValidateEdge(edge);
            cancellationToken.ThrowIfCancellationRequested();
            window.Record(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.MoveSidePanel) { Edge = edge });
            lock (window._gate)
            {
                if (!_open) return Result(RaxSidePanelRefusal.Closed);
                var toLeft = window.IsLeft(edge);
                if (toLeft == _left) return Result(null);
                var x = toLeft ? window.WindowX - _width : window.WindowX + _width;
                if (window.CheckSidePanel(x, window.WindowWidth, _width) is { } refusal) return Result(refusal);
                window.WindowX = x;
                _left = toLeft;
                return Result(null);
            }
        }

        public ValueTask<RaxSidePanelRefusal?> SetWidthAsync(int width, CancellationToken cancellationToken = default)
        {
            RaxSidePanelOptions.ValidateWidth(width);
            cancellationToken.ThrowIfCancellationRequested();
            window.Record(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.SetSidePanelWidth) { Width = width });
            lock (window._gate)
            {
                if (!_open) return Result(RaxSidePanelRefusal.Closed);
                var change = width - _width;
                if (change == 0) return Result(null);
                var x = _left ? window.WindowX - change : window.WindowX;
                if (window.CheckSidePanel(x, window.WindowWidth + change, width) is { } refusal) return Result(refusal);
                window.WindowX = x;
                window.WindowWidth += change;
                _width = width;
                return Result(null);
            }
        }

        public ValueTask FocusAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            window.Record(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.FocusSidePanel));
            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(CancellationToken cancellationToken = default)
        {
            if (!IsOpen) return ValueTask.CompletedTask;
            window.Record(new RaxWindowPresentationRequest(RaxWindowPresentationRequestKind.CloseSidePanel));
            Close(RaxSidePanelCloseReason.Closed);
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync() => CloseAsync(CancellationToken.None);

        // The window shrinks back on the panel's edge, then SidePanel and Closed are raised.
        internal void Close(RaxSidePanelCloseReason reason)
        {
            lock (window._gate)
            {
                if (!_open) return;
                _open = false;
                if (_left) window.WindowX += _width;
                window.WindowWidth -= _width;
                if (ReferenceEquals(window._sidePanel, this)) Volatile.Write(ref window._sidePanel, null);
            }
            EventHandler<RaxSidePanelClosedEventArgs>? handlers;
            lock (_gate)
            {
                handlers = _closedHandlers;
                _closedHandlers = null;
            }
            window.RaiseInOrder(() =>
            {
                window.Raise(nameof(SidePanel));
                handlers?.Invoke(this, new RaxSidePanelClosedEventArgs(reason));
            });
        }

        private static ValueTask<RaxSidePanelRefusal?> Result(RaxSidePanelRefusal? refusal) => ValueTask.FromResult(refusal);
    }
}

/// <summary>A request to a <see cref="RaxTestWindowPresentation"/>, as <see cref="RaxTestWindowPresentation.Requests"/> records it.</summary>
/// <param name="Kind">Which request it was.</param>
public sealed record RaxWindowPresentationRequest(RaxWindowPresentationRequestKind Kind)
{
    /// <summary>Gets the value of <see cref="RaxWindowPresentationRequestKind.SetVisible"/>, <see cref="RaxWindowPresentationRequestKind.SetFullScreen"/> and <see cref="RaxWindowPresentationRequestKind.SetDocumentEdited"/>.</summary>
    public bool? Value { get; init; }

    /// <summary>Gets the scheme of <see cref="RaxWindowPresentationRequestKind.SetColorScheme"/>.</summary>
    public DesktopColorScheme? ColorScheme { get; init; }

    /// <summary>Gets the activation context of <see cref="RaxWindowPresentationRequestKind.Present"/>.</summary>
    public DesktopActivationContext? Activation { get; init; }

    /// <summary>Gets the placement of <see cref="RaxWindowPresentationRequestKind.SetPlacement"/>, as requested.</summary>
    public RaxWindowPlacement? Placement { get; init; }

    /// <summary>Gets the options of <see cref="RaxWindowPresentationRequestKind.OpenSidePanel"/>.</summary>
    public RaxSidePanelOptions? SidePanel { get; init; }

    /// <summary>Gets the edge of <see cref="RaxWindowPresentationRequestKind.OpenSidePanel"/> and <see cref="RaxWindowPresentationRequestKind.MoveSidePanel"/>, as requested.</summary>
    public RaxSidePanelEdge? Edge { get; init; }

    /// <summary>Gets the width of <see cref="RaxWindowPresentationRequestKind.OpenSidePanel"/> and <see cref="RaxWindowPresentationRequestKind.SetSidePanelWidth"/>.</summary>
    public int? Width { get; init; }
}

/// <summary>Which <see cref="IRaxWindowPresentation"/> request a <see cref="RaxWindowPresentationRequest"/> records.</summary>
public enum RaxWindowPresentationRequestKind
{
    /// <summary><see cref="IRaxWindowPresentation.PresentAsync"/>.</summary>
    Present,

    /// <summary><see cref="IRaxWindowPresentation.MinimizeAsync"/>.</summary>
    Minimize,

    /// <summary><see cref="IRaxWindowPresentation.SetVisibleAsync"/>.</summary>
    SetVisible,

    /// <summary><see cref="IRaxWindowPresentation.SetFullScreenAsync"/>.</summary>
    SetFullScreen,

    /// <summary><see cref="IRaxWindowPresentation.SetDocumentEditedAsync"/>.</summary>
    SetDocumentEdited,

    /// <summary><see cref="IRaxWindowPresentation.SetColorSchemeAsync"/>.</summary>
    SetColorScheme,

    /// <summary><see cref="IRaxWindowPresentation.OpenSidePanelAsync"/>.</summary>
    OpenSidePanel,

    /// <summary><see cref="IRaxSidePanel.MoveToEdgeAsync"/>.</summary>
    MoveSidePanel,

    /// <summary><see cref="IRaxSidePanel.SetWidthAsync"/>.</summary>
    SetSidePanelWidth,

    /// <summary><see cref="IRaxSidePanel.FocusAsync"/>.</summary>
    FocusSidePanel,

    /// <summary><see cref="IRaxSidePanel.CloseAsync"/>, also by disposing it.</summary>
    CloseSidePanel,

    /// <summary><see cref="IRaxWindowPresentation.MaximizeAsync"/>.</summary>
    Maximize,

    /// <summary><see cref="IRaxWindowPresentation.RestoreAsync"/>.</summary>
    Restore,

    /// <summary><see cref="IRaxWindowPresentation.SetPlacementAsync"/>.</summary>
    SetPlacement,
}

/// <summary>Registers <see cref="RaxTestWindowPresentation"/> for dependency injection.</summary>
public static class RaxTestWindowPresentationServiceCollectionExtensions
{
    /// <summary>
    /// Registers a <see cref="RaxTestWindowPresentation"/> per scope as the host of the scope's
    /// <see cref="IRaxWindowPresentation"/>, replacing the registration of <c>AddRaxWindowService()</c>, so the
    /// application's own registration method can run unchanged in the test.
    /// </summary>
    /// <param name="services">The test's services.</param>
    /// <param name="immediate">
    /// <see langword="false"/>, the default, delivers the fake's changes as an application's Window does: in a turn of
    /// the scope's model context after the request completed, with handler failures logged, and
    /// <see cref="PlatformUnavailableReason.OwnerClosed"/> once the scope is disposed. <see langword="true"/> makes the
    /// fake itself the scope's presentation, which raises its changes at once on the calling thread.
    /// </param>
    /// <returns><paramref name="services"/>.</returns>
    public static IServiceCollection AddRaxTestWindowPresentation(this IServiceCollection services, bool immediate = false)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.RemoveAll<IRaxWindowPresentation>();
        services.TryAddScoped<RaxTestWindowPresentation>();
        if (immediate)
            services.AddScoped<IRaxWindowPresentation>(static provider => provider.GetRequiredService<RaxTestWindowPresentation>());
        else
            services.AddScoped<IRaxWindowPresentation>(static provider =>
            {
                // Read now: the scope that closes the presentation is disposed by then.
                var context = provider.GetService<IRaxModelContext>();
                var logger = provider.GetService<ILoggerFactory>()?.CreateLogger(RaxViewsTelemetry.LogCategory) ?? TraceFallbackLogger.Instance;
                return RaxWindowPresentation.Wrap(provider.GetRequiredService<RaxTestWindowPresentation>(), () => context, () => logger);
            });
        return services;
    }
}
