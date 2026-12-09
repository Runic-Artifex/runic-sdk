using System.Collections.Immutable;
using RunicArtifex.Platform;

namespace RunicArtifex.Desktop;

/// <summary>Creates an embedded platform WebView host for a Runic Artifex Desktop window.</summary>
internal interface IWebUiEmbeddedHostFactory
{
    /// <summary>Gets whether the required platform WebView runtime is available.</summary>
    bool IsSupported { get; }

    /// <summary>Creates a new, initially hidden embedded host.</summary>
    IWebUiEmbeddedHost Create();
}

/// <summary>Hosts one Desktop page in a platform-native embedded WebView window.</summary>
internal interface IWebUiEmbeddedHost : IAsyncDisposable
{
    /// <summary>Whether user close requests invoke the configured CloseRequested callback instead of closing.</summary>
    bool SupportsCloseConfirmation => false;
    DesktopWindowCapabilities Capabilities => DesktopWindowCapabilities.NativeHandle | DesktopWindowCapabilities.Focus |
        DesktopWindowCapabilities.Minimize | DesktopWindowCapabilities.Maximize |
        DesktopWindowCapabilities.Resize | DesktopWindowCapabilities.Move;

    /// <summary>Whether the host runs <see cref="WebUiEmbeddedHostOptions.DocumentStartScript"/> in every document.</summary>
    bool SupportsDocumentStartScript => false;

    /// <summary>Whether the host routes attached region frames' drops, permission requests and menu keys
    /// (<see cref="WebUiEmbeddedHostOptions.RegionFrames"/>).</summary>
    bool SupportsRegionFrames => false;

    bool SupportsNativeDispatch => false;
    bool CheckNativeAccess() => false;
    ValueTask InvokeNativeAsync(Action action, CancellationToken cancellationToken) =>
        ValueTask.FromException(new NotSupportedException("This host does not expose native dispatch."));

    /// <summary>Occurs after the platform window has closed.</summary>
    event EventHandler? Closed;

    /// <summary>The commands of the window's menu items: the window's target, then the application's (MenuCommandChain).</summary>
    IDesktopMenuCommandTarget? MenuCommands
    {
        get => null;
        set { }
    }

    /// <summary>Where the window shows its menu bar now.</summary>
    DesktopMenuBarPlacement MenuBarPlacement => DesktopMenuBarPlacement.None;

    /// <summary>Occurs after <see cref="MenuBarPlacement"/> has changed, possibly on the window's owning thread.</summary>
    event EventHandler? MenuBarPlacementChanged
    {
        add { }
        remove { }
    }

    /// <summary>Replaces the window's menus; called after the window opens and after every DesktopHost.SetMenuBar.</summary>
    ValueTask SetMenuBarAsync(IReadOnlyList<DesktopMenu> menus, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <summary>Starts a native drag of checked data while the button is held; requires <see cref="DesktopWindowCapabilities.FileDrag"/>.</summary>
    ValueTask<DesktopDragEffects> StartDragAsync(DesktopDragData data, CancellationToken cancellationToken = default) =>
        ValueTask.FromException<DesktopDragEffects>(new NotSupportedException("This host starts no drags."));

    /// <summary>Shows a checked context menu; requires <see cref="DesktopWindowCapabilities.ContextMenu"/>.</summary>
    ValueTask<DesktopMenuItem?> ShowContextMenuAsync(ImmutableArray<DesktopMenuEntry> items, DesktopContextMenuOptions options,
        CancellationToken cancellationToken = default) =>
        ValueTask.FromException<DesktopMenuItem?>(new NotSupportedException("This host shows no context menus."));

    /// <summary>Gets the last reported bounds and state, kept after the window closes; null when the host reports none.</summary>
    DesktopWindowState? State => null;

    /// <summary>Occurs once for each drop of files onto the window, on any thread; requires <see cref="DesktopWindowCapabilities.FileDrop"/>.</summary>
    event EventHandler<DesktopFileDropEventArgs>? FilesDropped
    {
        add { }
        remove { }
    }

    /// <summary>Occurs after <see cref="State"/> has changed, possibly on the window's owning thread.</summary>
    event EventHandler? StateChanged
    {
        add { }
        remove { }
    }

    /// <summary>Gets whether the window is active, minimized and visible; null when the host reports none.</summary>
    DesktopWindowActivity? Activity => null;

    /// <summary>Occurs after <see cref="Activity"/> has changed, possibly on the window's owning thread; requires <see cref="DesktopWindowCapabilities.Activity"/>.</summary>
    event EventHandler? ActivityChanged
    {
        add { }
        remove { }
    }

    /// <summary>Changes the open window's light or dark appearance; requires <see cref="DesktopWindowCapabilities.ColorScheme"/>.</summary>
    ValueTask SetColorSchemeAsync(DesktopColorScheme colorScheme, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new NotSupportedException("This host cannot change its color scheme."));

    /// <summary>Changes the direction of the open window's native parts; requires <see cref="DesktopWindowCapabilities.LayoutDirection"/>.</summary>
    ValueTask SetLayoutDirectionAsync(DesktopLayoutDirection layoutDirection, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new NotSupportedException("This host cannot change its layout direction."));

    /// <summary>Gets whether the platform window is open.</summary>
    bool IsOpen { get; }

    /// <summary>Gets the platform-native top-level window handle, or zero when unavailable.</summary>
    nint NativeHandle { get; }

    /// <summary>Creates the platform window and navigates its WebView.</summary>
    ValueTask ShowAsync(Uri url, WebUiEmbeddedHostOptions options, CancellationToken cancellationToken = default);

    /// <summary>Navigates the existing WebView.</summary>
    ValueTask NavigateAsync(Uri url, CancellationToken cancellationToken = default);

    /// <summary>Closes the platform window.</summary>
    ValueTask CloseAsync(CancellationToken cancellationToken = default);

    /// <summary>Activates the platform window.</summary>
    ValueTask FocusAsync(CancellationToken cancellationToken = default);

    /// <summary>Minimizes the platform window.</summary>
    ValueTask MinimizeAsync(CancellationToken cancellationToken = default);

    /// <summary>Toggles maximized and restored state.</summary>
    ValueTask MaximizeAsync(CancellationToken cancellationToken = default);

    /// <summary>Changes the outer platform-window dimensions.</summary>
    ValueTask SetSizeAsync(uint width, uint height, CancellationToken cancellationToken = default);

    /// <summary>Changes the platform-window position.</summary>
    ValueTask SetPositionAsync(int x, int y, CancellationToken cancellationToken = default);

    /// <summary>Shows or hides the platform window without destroying it.</summary>
    ValueTask SetVisibleAsync(bool visible, CancellationToken cancellationToken = default);

    /// <summary>Starts a native move operation for a frameless window.</summary>
    ValueTask BeginMoveAsync(CancellationToken cancellationToken = default);

    /// <summary>Asks the screen reader to announce a message; requires <see cref="DesktopWindowCapabilities.Announcements"/>.</summary>
    ValueTask AnnounceAsync(string message, DesktopAnnouncementPriority priority, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new NotSupportedException("This host cannot make announcements."));

    /// <summary>Enters or leaves full screen; requires <see cref="DesktopWindowCapabilities.FullScreen"/>.</summary>
    ValueTask SetFullScreenAsync(bool fullScreen, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new NotSupportedException("This host cannot enter full screen."));

    /// <summary>Moves the window onto a monitor; requires <see cref="DesktopWindowCapabilities.MonitorPlacement"/>.</summary>
    ValueTask MoveToMonitorAsync(string monitorId, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new NotSupportedException("This host cannot place its window on a monitor."));

    /// <summary>Moves and resizes in one native operation, in the units of DesktopWindowState.Bounds; requires <see cref="DesktopWindowCapabilities.Bounds"/>.</summary>
    ValueTask SetBoundsAsync(DesktopWindowBounds bounds, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new NotSupportedException("This host cannot set its bounds in one operation."));

    /// <summary>Changes the minimum size while open, zero for none; requires <see cref="DesktopWindowCapabilities.MinimumSize"/>.</summary>
    ValueTask SetMinimumSizeAsync(int width, int height, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new NotSupportedException("This host cannot change its minimum size."));

    /// <summary>Maximizes the window, idempotently (DesktopWindow.MaximizeAsync); requires <see cref="DesktopWindowCapabilities.Placement"/>.</summary>
    ValueTask ShowMaximizedAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new NotSupportedException("This host cannot maximize its window on request."));

    /// <summary>Returns the window to its normal bounds (DesktopWindow.RestoreAsync); requires <see cref="DesktopWindowCapabilities.Placement"/>.</summary>
    ValueTask ShowNormalAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new NotSupportedException("This host cannot restore its window on request."));

    /// <summary>Gives the open window a placement in the units of DesktopWindowState.Placement; requires <see cref="DesktopWindowCapabilities.Placement"/>.</summary>
    ValueTask SetPlacementAsync(DesktopWindowPlacement placement, CancellationToken cancellationToken = default) =>
        ValueTask.FromException(new NotSupportedException("This host cannot take a placement while it is open."));

    /// <summary>Whether the host shows a side panel (sdk#864): a second view of the window's surface beside its page.</summary>
    bool SupportsSidePanel => false;

    /// <summary>Whether <see cref="OpenSidePanelAsync"/> would open a panel now, from the last reported state; null when it would.</summary>
    DesktopSidePanelRefusal? CheckSidePanel(bool left, int width) => DesktopSidePanelRefusal.Unsupported;

    /// <summary>Opens a side panel and grows the window by it; requires <see cref="SupportsSidePanel"/>.</summary>
    ValueTask<Internal.WebUiSidePanelOpening> OpenSidePanelAsync(Internal.WebUiSidePanelRequest request, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(Internal.WebUiSidePanelOpening.Refused(DesktopSidePanelRefusal.Unsupported));

    /// <summary>
    /// Opens the page's developer tools in a window of their own (DesktopWindow.OpenDevToolsAsync); false where the
    /// developer tools are off or the host cannot open them on request.
    /// </summary>
    ValueTask<bool> OpenDevToolsAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

    /// <summary>
    /// Whether <see cref="OpenDevToolsAsync"/> would open the developer tools now, from the window's web content policy;
    /// the menu item of DesktopMenuItem.OpenDevToolsCommandId is enabled by it (MenuCommandChain).
    /// </summary>
    bool CanOpenDevTools => false;

    /// <summary>Applies DesktopHost.SetSpellCheckingLanguagesAsync; a host whose checker has no languages ignores it.</summary>
    ValueTask SetSpellCheckingLanguagesAsync(IReadOnlyList<string> languages, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
}

/// <summary>Describes the initial state of an embedded platform WebView window.</summary>
internal sealed record WebUiEmbeddedHostOptions
{
    /// <summary>When set, suppress user close requests and invoke this callback. CloseAsync must bypass it.</summary>
    public Action? CloseRequested { get; init; }

    public uint Width { get; init; } = 800;

    public uint Height { get; init; } = 600;

    public uint? MinimumWidth { get; init; }

    public uint? MinimumHeight { get; init; }

    public int? X { get; init; }

    public int? Y { get; init; }

    public bool Centered { get; init; }

    /// <summary>The saved placement to fit to the current monitors and restore; X, Y, Width and Height hold its values.</summary>
    public DesktopWindowPlacement? Placement { get; init; }

    public bool Resizable { get; init; } = true;

    public bool Frameless { get; init; }

    public bool Transparent { get; init; }

    public bool Hidden { get; init; }

    public bool Kiosk { get; init; }

    public bool HighContrast { get; init; }

    // HighContrast came from the system setting, not the window's option, so the window follows a change of it.
    internal bool HighContrastFollowsSystem { get; init; }

    public string? IconFile { get; init; }

    public string? ProfilePath { get; init; }

    public string? BrowserArguments { get; init; }

    // The unpacked DevTools extensions a WebView2 window installs when its DevTools are enabled, resolved for the process
    // (DevToolsExtensionFolders): empty outside Development, for hosted windows and on other platforms.
    public IReadOnlyList<string> DevToolsExtensions { get; init; } = [];

    public DesktopPermissionGrant AllowedPermissions { get; init; }

    // The window's attached region frames, whose drops, permission requests and menu keys go to their guests; null for a
    // window that shows no regions' frames (WebUiWindow.RegionFrames).
    public Internal.RegionFrames? RegionFrames { get; init; }

    /// <summary>The window's web content policy, with the Development default resolved.</summary>
    public DesktopWebContentPolicy WebContent { get; init; } = DesktopWebContentPolicy.Default with { DevTools = false };

    /// <summary>The surface's origin and additional origins, which are the application's own besides the presented URL's.</summary>
    public IReadOnlyList<Uri> AdditionalOrigins { get; init; } = [];

    /// <summary>Credential-bearing script run in every frame before page scripts, when the host supports it.</summary>
    public string? DocumentStartScript { get; init; }

    /// <summary>Reports an event of the open window, such as a terminated web process, to the host's sink and logger.</summary>
    public Action<DesktopDiagnostic>? ReportDiagnostic { get; init; }

    /// <summary>
    /// Records what the WebView did before its page connected (the controller's creation, the first navigation's start
    /// and end, a failed process) in the Bridge handshake log, which a connection timeout reports (I-176).
    /// </summary>
    public Action<string>? StartupProgress { get; init; }

    /// <summary>
    /// Reports the first navigation's start and end and other startup steps, which extend the connection deadline
    /// while no request has reached the server (I-176). A host that reports nothing keeps the plain deadline.
    /// </summary>
    public Action<Internal.WebViewStartupSignal>? StartupSignal { get; init; }

    // rax-host/1 hosted windows: the key of the host session's ephemeral data store (Internal.EphemeralDataStores),
    // which the window uses instead of the default one. Null for every other window.
    public string? EphemeralDataStore { get; init; }

    /// <summary>Where the window shows the menu bar (DesktopWindowOptions.MenuBarPresentation).</summary>
    public DesktopMenuBarPresentation MenuBarPresentation { get; init; }

    /// <summary>The window's light or dark appearance (DesktopWindowOptions.ColorScheme).</summary>
    public DesktopColorScheme ColorScheme { get; init; }

    /// <summary>Whether a Native bar may go into the Linux desktop's global menu (LinuxDesktopOptions.GlobalMenu).</summary>
    public bool GlobalMenu { get; init; } = true;

    /// <summary>The monitor to open centered on (DesktopWindowOptions.MonitorId), replacing X, Y and Centered; null otherwise.</summary>
    public string? MonitorId { get; init; }

    /// <summary>The direction of the window's native parts (DesktopWindowOptions.LayoutDirection).</summary>
    public DesktopLayoutDirection LayoutDirection { get; init; }

    /// <summary>The web view's language (DesktopWindowOptions.Language), or null for the platform's.</summary>
    public string? Language { get; init; }

    /// <summary>The macOS title bar (DesktopWindowOptions.MacOS); other hosts ignore it.</summary>
    public MacOSWindowOptions MacOS { get; init; } = new();

    /// <summary>The native handle of the owner window (DesktopWindowOptions.Owner), or zero for a window of its own.</summary>
    public nint OwnerHandle { get; init; }

    /// <summary>Whether the window blocks its owner (DesktopWindowOptions.Modality); None without an owner.</summary>
    public DesktopWindowModality Modality { get; init; }

    /// <summary>Whether the page's fields are spell-checked (DesktopWindowOptions.SpellChecking); off is in <see cref="DocumentStartScript"/>.</summary>
    public bool SpellChecking { get; init; } = true;

    /// <summary>The application's spell-checking languages (DesktopHost.SpellCheckingLanguages); empty for the user's.</summary>
    public IReadOnlyList<string> SpellCheckingLanguages { get; init; } = [];
}
