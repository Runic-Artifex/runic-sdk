# RunicArtifex.Desktop

`RunicArtifex.Desktop` is the managed .NET implementation of the Runic Artifex Desktop
presentation contract. Its public API models listener ownership with
`DesktopHost`, isolated content and transport namespaces with `DesktopSurface`,
and optional browser or embedded-WebView presentations with `DesktopWindow`.

The host defaults to loopback binding. Each surface defaults to same-origin
browser admission, a cryptographically random 256-bit session credential,
single-client admission, scoped-root content access, redacted failures, and
non-cacheable bootstrap content. Additional origins, multiple clients, missing
browser origins, or non-loopback exposure are explicit immutable options.

Start an application with `DesktopEventLoop.Run(options, async host => ...)`,
called directly from `Main` before any await. It returns the application's exit
code and picks the event loop for the platform and the window host: the
factory's own loop for an `IDesktopEventLoopWindowHostFactory` (GTK 4 through
`WithGtk4()` from `RunicArtifex.Desktop.Gtk4`), the AppKit main-thread loop on macOS,
and a plain wait on Windows and Linux GTK 3. The options are validated before
any loop starts. If the factory cannot run its loop, the reasons go to
`DiagnosticSink` and the logger, and the plain loop runs so a browser fallback
can open. One Desktop event loop runs per process. A RunicArtifex.CommandLine command
that starts the host hands `DesktopEventLoop.Run` back to `Main` with
`CommandExecutionContext.ContinueOnCallingThread`, and `Main` returns
`CommandApp.Run(args)`; see
[From a command line](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Application.Views.Desktop/README.md#from-a-command-line).

Ctrl+C, SIGTERM and closing the Windows console stop the application the same
way as closing its last window. The first signal cancels
`host.ShutdownRequested` and closes every open window without close
confirmation, so `WaitForCloseAsync` returns. The application then releases its
work, for example by disposing the services that own an `AcceptedWorkScope`,
and `DesktopEventLoop.Run` disposes the host before the loop ends. Each window
closes on its own UI thread. An application without a window, such as one
behind a status icon, has nothing to close: it sets
`DesktopHostOptions.HandlesShutdownWithoutWindow` to `true` and ends its work
when `host.ShutdownRequested` is cancelled, for example by completing the loop
that waits for activations. Without that option, a signal that arrives while the
host has no surface (no native or browser window and no page served at a
surface URL) keeps its default action and ends the process without that
cleanup, because nothing would end the application. A second Ctrl+C, a second or later after the first
signal, ends the process at once; the copies that `dotnet run`, `dotnet watch`
and `dotnet rax dev` forward do not. Set
`DesktopHostOptions.HandleShutdownSignals` to `false` to handle these signals
yourself. Hosts created with `DesktopHost.StartAsync` do not handle signals.
Windows with a close drain stay open while their work drains first, for up to
`DesktopHostOptions.ShutdownDrainTimeout`; see
[closing after the work has drained](#closing-after-the-work-has-drained).

On macOS, `DesktopEventLoop.Run` (both overloads) creates the shared
`NSApplication` and sets Runic Artifex's application delegate before the application's
code runs. The process main thread then runs AppKit's own loop (`[NSApp run]`),
which sends `finishLaunching` once, and sleeps while nothing happens. The
application's code runs on the thread pool. Runic Artifex's main-thread work (window
calls, `DesktopWindow.InvokeNativeAsync`, monitors, menus and the
`RunicArtifex.Platform.MacOS` services) goes through the main dispatch queue, which
AppKit runs in every run loop mode, also while a menu is open, a window is
resized live or a modal panel runs. When the application's work completes,
Runic Artifex stops the loop and `Run` returns. Runic Artifex's delegate receives the
open-documents and get-URL Apple events and universal links from the start and
keeps them until the application creates its open requests
(`MacOSPlatformProvider.CreateOpenRequests`), which it may do at any time. Runic Artifex
owns the application delegate: an application that sets `NSApp.delegate`
itself replaces it and loses these events, quitting, reopening and the Dock
menu. Pass an object of your own as `DesktopHostOptions.MacOS.ForwardingApplicationDelegate`
instead: Runic Artifex's delegate forwards every message it does not handle to it.

### Quitting, reopening and the Dock menu on macOS

Every quit on macOS takes one path, also with no window open: Quit in the
application menu (Command and Q) or another sender of `terminate:`
(`DesktopQuitSource.Menu`), Quit in the Dock or a script's quit Apple event
(`Dock`), and logging out, restarting or shutting down (`System`). Runic Artifex asks
`DesktopHostOptions.ConfirmQuitAsync` first, then each window's close guard
(`ConfirmCloseAsync`) in turn; a window whose guard agrees closes. When all
agree, `host.ShutdownRequested` is cancelled and the remaining windows close
without asking, as for Ctrl+C, and the application ends when its code returns:
`DesktopEventLoop.Run` returns its result, and only then does the Dock, the
script or the logout learn that it quit. A refusal keeps the application
running and cancels a logout or restart.

```csharp
var options = new DesktopHostOptions
{
    // Ask about unsaved documents before any window closes.
    ConfirmQuitAsync = async (request, cancellationToken) =>
        !documents.HasUnsavedChanges || await documents.SaveAllOrAskAsync(request.Source, cancellationToken),
    // An application that keeps running without a window ends on ShutdownRequested.
    HandlesShutdownWithoutWindow = true,
    MacOS = new MacOSDesktopOptions
    {
        DockMenu = [new DesktopMenuItem("New Window", "window.new")],
    },
};
return DesktopEventLoop.Run(options, async host =>
{
    host.MenuCommands = commands;   // runs window.new from the Dock menu
    host.ReopenRequested += (_, e) => { if (!e.HasVisibleWindows) commands.OpenMainWindow(); };
    await commands.RunUntilAsync(host.ShutdownRequested);
    return 0;
});
```

As for signals, a quit while the host has no surface and
`HandlesShutdownWithoutWindow` is `false` cannot end the application in order:
after `ConfirmQuitAsync` agreed and `ShutdownRequested` was cancelled, AppKit
terminates the process. With `HandleShutdownSignals`, Ctrl+C, SIGTERM and SIGHUP
ask `ConfirmQuitAsync` too (`DesktopQuitSource.Signal`) on every platform, but
not the close guards.

`DesktopHost.ReopenRequested` occurs when the user clicks the Dock icon or opens
the running application again; `HasVisibleWindows` tells whether a window is
visible. `MacOSDesktopOptions.DockMenu` adds items, separators and submenus to
the Dock menu; their commands run through `host.MenuCommands` and are enabled
from its `CanExecute` each time the menu opens.

### Document apps on macOS

A document app on macOS shows which file a window edits and whether it has
unsaved changes, and lists the documents it opened in Open Recent and the Dock.
RunicArtifex.Platform's [Document apps](../RunicArtifex.Platform/README.md#document-apps)
section covers opening, saving and bookmarking the files; these calls add the
macOS conventions on top:

| Call | macOS | Windows, Linux |
| --- | --- | --- |
| `window.SetRepresentedFileAsync(path)` | The title bar's proxy icon and the path menu of Command-click on the title (`NSWindow.representedURL`); `null` removes them | Nothing |
| `window.SetDocumentEditedAsync(edited)` | The dot in the close button (`NSWindow.documentEdited`) | Nothing |
| `host.AddRecentDocumentAsync(path)` | Adds the document to Open Recent and the Dock menu's recent documents (`NSDocumentController.noteNewRecentDocumentURL:`) | Windows: Recent items and the Jump List (`SHAddToRecentDocs`). Linux: `recently-used.xbel`, which GTK and KDE file choosers list |
| `host.ClearRecentDocumentsAsync()` | Empties them, as Clear Menu does | Windows: the application's Jump List destinations. Linux: this application's entries |
| `MacOSDesktopOptions.OpenRecentMenu` | Adds Open Recent at the top of the standard File menu | Ignored |

The recent documents are also `IDesktopRecentDocuments` of RunicArtifex.Platform,
which reports each outcome as a `PlatformResult`; Runic Artifex Windows get it from
`AddRaxPlatformServices` (`DesktopPlatformServices.CreateRecentDocuments`),
so a ViewModel can note the document it opened. The host's two methods ignore
a failure on Windows and Linux.

```csharp
var options = new DesktopHostOptions
{
    MenuBar = [new DesktopMenu("File", [new DesktopMenuItem("Open…", "file.open") { Shortcut = DesktopShortcut.Parse("Primary+O") }])
        { Role = DesktopMenuRole.File }],
    MacOS = new MacOSDesktopOptions { OpenRecentMenu = true },
};
return DesktopEventLoop.Run(options, async host =>
{
    // Open Recent, the Dock's recent documents and the Finder deliver the documents' paths the same way.
    await using var opens = MacOSPlatformProvider.CreateOpenRequests(new DesktopOpenOptions([]) { IncludeFiles = true });
    opens.Opened += (_, request) => editor.OpenAll(request.Items);
    // After the user opened a document, or saved it with Save As:
    await window.SetRepresentedFileAsync(document.LocalPath);
    await host.AddRecentDocumentAsync(document.LocalPath);
    // On each edit and each save:
    await window.SetDocumentEditedAsync(editor.HasUnsavedChanges);
    ...
});
```

The window's title stays the page's `document.title`; set it to the document's
name. `SetDocumentEditedAsync` only marks the window: the close guard
(`ConfirmCloseAsync`) and `ConfirmQuitAsync` still decide about unsaved changes.
Runic Artifex builds Open Recent itself with public AppKit API: each time it opens, it
lists the recent documents, most recent first, with their display names and
file icons (and the folder's name when two have the same name), then Clear
Menu, which is disabled while the list is empty. Choosing a document delivers
its path as an open request of RunicArtifex.Platform.MacOS, kept until the open
requests are created, so the application handles it as a document opened in
the Finder or chosen in the Dock's recent documents. Open Recent and its Clear
Menu item take their titles from `DesktopStandardMenuTitles.OpenRecent` and
`ClearMenu`, and Runic Artifex adds it to the main menu that it completes, not to a main
menu of the application's own. The recent documents are the system's list,
which the user's System Settings limit.

In the App Sandbox the system does not grant access to a document chosen in
Runic Artifex's Open Recent: a sandboxed application keeps its own recent documents as
A1 bookmarks and reopens them itself. Store `CreateBookmarkAsync`'s bytes with
the document's `LocalPath` after open and Save As, and note that path with
`AddRecentDocumentAsync` for the menu and the Dock, while the lease is open
(AppKit's own bookmark of the noted file needs its access). When an open request
arrives, look up the bookmark stored for its path and reopen the document with
`IDesktopFileBookmarks.OpenDocumentAsync`:

```csharp
opens.Opened += async (_, request) =>
{
    foreach (var item in request.Items.Where(static item => item.IsFile))
    {
        // Open Recent and the Dock deliver the noted path; the bookmark holds the access.
        if (recent.TryGetBookmark(item.LocalPath, out var bookmark)
            && await bookmarks.OpenDocumentAsync(bookmark) is PlatformResult<IDocumentFileLease>.Success(var document))
            editor.Open(document);
    }
};
```

Set the represented file from the open lease's `LocalPath` too. The calls run
on the main thread, which `DesktopEventLoop.Run` serves. A custom window host or
an installed browser has no window of Runic Artifex's to mark, so the window calls do
nothing there.

### Native work without a window on macOS

AppKit must be called on the process main thread, which `DesktopEventLoop.Run`
owns on macOS. A window's own native work uses `DesktopWindow.InvokeNativeAsync`;
other AppKit calls, as from an application that runs behind a status icon, use
`DesktopEventLoop.InvokeOnMainThreadAsync`:

```csharp
DesktopEventLoop.Run(async () =>
{
    var name = await DesktopEventLoop.InvokeOnMainThreadAsync(() => ReadFrontmostApplicationName());
    await DesktopEventLoop.InvokeOnMainThreadAsync(() => { SetDockBadge(name); }, cancellationToken);
});
```

The work runs through the main dispatch queue, in order with Runic Artifex's own
main-thread work, also while a menu is open, a window is resized live or a modal
panel runs; on the main thread it runs at once. From another thread it needs a
running `DesktopEventLoop.Run` (either overload, with or without a window):
before that it throws `InvalidOperationException`, and work still queued when
the loop ends fails with it. An exception the work throws faults the returned
task. Cancelling the token before the work starts keeps it from running; work
that started runs to completion. As with `Task.Run`, an expression lambda with a
value calls the `Func<T>` overload; use a statement body for an action. Both
overloads are marked `[SupportedOSPlatform("macos")]`, so CA1416 warns about
calls that are not guarded for macOS; elsewhere they throw
`PlatformNotSupportedException`.

`DesktopSurfaceOptions.Content` takes one `DesktopContent` case:

| Case | Serves |
| --- | --- |
| `new DesktopContent.Directory(root, entry)` | The files under `root`. The presentation opens `entry`, such as `"index.html"`; without it, a directory request opens its `index.html`. The default is the current directory. |
| `new DesktopContent.Html(document)` | One HTML document at the surface root. |
| `new DesktopContent.ExternalUrl(url)` | An external `http` or `https` URL. |
| `new DesktopContent.Handler(handler)` | Whatever the `ContentHandler` returns; `null` is 404. Wrap `assets.ToDesktopContentHandler()` from `RunicArtifex.Assets.Desktop` to serve a packed asset archive. |

Only `Directory` serves local files. The cases validate when constructed: an
entry must stay inside its root, and an external URL must be absolute `http`
or `https`. An entry names a file, not a URL: one with a `?query` or `#hash`
throws `DesktopConfigurationException` with the diagnostic code
`content-entry-invalid`; pass startup state through the ViewModel or route
inside the frontend instead. A missing root fails `CreateSurfaceAsync` with
`DirectoryNotFoundException`. A missing entry file fails it with
`DesktopConfigurationException` and the code `content-entry-not-found`, which
names the entry and the HTML pages the root has, instead of a window that times
out: add the page to the frontend build inputs (for Vite,
`build.rolldownOptions.input`) so the build emits it.

`DesktopSurfaceOptions.Resources` adds a `ContentHandler` for what `Content`
does not serve, such as application files outside the frontend build: icons
from a cache, or images the backend renders. The surface asks it only for a
`GET` or `HEAD` request that `Content` has no file or response for, before it
responds 404, so a file of `Content` always wins. The resources share the
surface's address, so a page shown in an embedded window and the same page
served to a browser load them alike. The request path is decoded and can
contain `..` segments; map it to known files, never to the file system
unchecked.

Content handlers receive request-scoped services and may return fixed or
request-owned streaming responses. Stream writes are awaited for backpressure;
requester disconnect, surface close, and host shutdown propagate cancellation
and release the body exactly once. Multiple surfaces share one listener by
default, while `UseIsolatedListener` gives a surface its own listener and
origin. Use it for a surface that shows less-trusted content when the app may
run in an installed browser (see [Security notes](#security-notes)).

Installed browsers and the built-in WebView2, WKWebView, and WebKitGTK adapters
remain replaceable through `IDesktopWindowHostFactory` (see
[Custom window hosts](#custom-window-hosts)). A host reporting
`SupportsDocumentStartScript` must run `DesktopWindowHostOptions.DocumentStartScript`
in every frame before page scripts; the surface then withholds session
credentials from its fetchable bootstrap scripts. The internal
`webui-compat/52f9e75` implementation is retained only as protocol and
differential evidence; no public `WebUi*` identity is exported.

`DesktopWindowOptions.Browser` defaults to `BrowserKind.Embedded`, the platform
WebView; installed browsers are an explicit choice or an explicit
`EmbeddedThenBrowser` fallback.

Since 0.15, `DesktopWindowOptions.Fallbacks` lists the presentations a window
tries, in order, when the first one cannot open: for example the embedded WebView,
then an installed Chromium-based browser, then Firefox:

```csharp
var window = await surface.OpenWindowAsync(new DesktopWindowOptions
{
    Browser = BrowserKind.Embedded,
    Fallbacks = [BrowserKind.ChromiumBased, BrowserKind.Firefox],
});
```

`EmbeddedThenBrowser` is the shorthand for `Browser = BrowserKind.Embedded` with
the selected browser as the one fallback; a non-empty `Fallbacks` replaces that
browser (`Browser` must then be `Embedded`). Each failed presentation is reported
as a warning (`embedded-presentation-fallback`, or `presentation-fallback` for a
browser) and the next one is tried. When none opens, `OpenWindowAsync` throws a
`DesktopPresentationException`: its `Attempts` list each presentation with the
`DesktopException` it failed with, and its `Code` is the last attempt's. A
presentation that opened but whose page never connected ends the chain with
`presentation-connection-timeout`. An installed browser after the first
presentation opens without `AllowedPermissions` and `ConfirmCloseAsync`, as the
`EmbeddedThenBrowser` fallback does. `window.IsFallback` and `window.Browser`
tell which presentation opened, and `GetPresentationPreflight(...).Fallbacks`
reports the availability of each fallback without opening anything.

Call `DesktopHost.Validate(windowOptions)` at startup to check a window request
before anything opens. It evaluates the requested host and only the explicit
fallback policy without creating a browser or WebView, and returns one
`DesktopDiagnostic` per problem, each with a stable `Code`, the `Option` it
concerns, a `Remediation`, and a `Severity`. Errors make the request fail when it
opens; warnings mean the presentation ignores or narrows an option. Since 0.25,
an option that the first presentation applies and only a declared fallback
(`EmbeddedThenBrowser`, `Fallbacks`) ignores, such as `Frameless` with a browser
fallback, is reported with `Severity` `Information` and logged at Debug (event
3044): nothing is misconfigured while the embedded window opens. When a fallback
does open, the window logs one warning (event 3045) that names it and the options
that do not apply there, for example `The window opened in Edge instead of the
embedded WebView; MinimumWidth, Centered, Resizable, Frameless and IconFile do
not apply.` An option that the requested presentation itself ignores, such as
`Frameless` with `Browser = BrowserKind.Edge` and `RequestedOnly`, stays a warning.
`ThrowIfInvalid()` throws a `DesktopConfigurationException` listing every error,
and each diagnostic is logged through `DesktopHostOptions.LoggerFactory`.
`GetPresentationPreflight` returns the same checks as `Diagnostics` and
`OptionDiagnostics` for applications that present them themselves. An unavailable presentation reports every missing prerequisite at
once: a GTK4 selection without its provider, for example, lists
`gtk4-provider-missing`, `gtk4-runtime-missing`, `webkitgtk6-runtime-missing` and
`graphical-session-missing` together. A custom `IDesktopWindowHostFactory` can do
the same by overriding `GetAvailabilityDiagnostics()`.

To check a configuration before a host exists, for example before
`DesktopEventLoop.Run` chooses its loop, pass the options you will start with to
`DesktopPlatform.GetAvailability(options)`. It reads `BrowserFolder`, `Linux` and
`WindowHostFactory`, so `WithGtk4()` or a WPF `RaxWebView` factory reports its own
window host, and it returns the same presentations the preflight uses:

```csharp
var options = new DesktopHostOptions().WithGtk4();
var availability = DesktopPlatform.GetAvailability(options);
if (!availability.Embedded.IsAvailable)
{
    foreach (var diagnostic in availability.Embedded.Diagnostics)
        Console.Error.WriteLine($"{diagnostic.Code}: {diagnostic.Remediation}");
}
var browser = availability.GetPresentation(BrowserKind.Any); // the browser a fallback would open
```

`Presentations` lists the discoverable browsers and the embedded WebView; match
entries by `Browser`, since the list can grow. `GetPresentation` resolves `Any`
and `ChromiumBased` as a window would. On Linux, `LinuxBackends` says which
toolkit's libraries are installed. The call is synchronous; on Linux its first
call reads the loader cache, which can take up to a second. The embedded entry's
`Capabilities` leave out what the toolkit decides only once loaded; an open
window's `Capabilities` are authoritative, and opening it is the final check.
The set of codes can grow: treat an unknown code on an unavailable presentation
as unavailable.

| Code | Severity | Reported when |
| --- | --- | --- |
| `linux-embedded-backend-not-selected`, `gtk4-provider-missing`, `gtk4-runtime-missing`, `webkitgtk6-runtime-missing`, `webkitgtk-runtime-missing`, `webview2-runtime-missing`, `browser-not-found`, … | Error | The presentation or a native prerequisite is unavailable (`DesktopPlatform.GetAvailability(options)` lists them). |
| `browser-unsupported` | Error | `Browser` is Safari or Opera. These values are detection-only: Desktop neither discovers nor launches them. |
| `window-option-invalid` | Error | An option has an undefined value, a size that is not a positive number of pixels, or `Fallbacks` repeats a presentation. |
| `close-confirmation-unavailable` | Error or Warning | `ConfirmCloseAsync` is set for an explicitly selected browser (Error; opening throws a `DesktopException` with this code), or a browser fallback (`EmbeddedThenBrowser`, `Fallbacks`) opens without close confirmation (Warning). |
| `window-option-unsupported` | Error, Warning or Information | The window host rejects an option (Error, such as GTK4 placement), the presentation ignores it (Warning, such as `Frameless` in a browser), or only a declared fallback ignores it (Information). |
| `window-option-incomplete` | Warning | Only one of `X`/`Y` or `MinimumWidth`/`MinimumHeight` is set. |
| `permission-grant-unsupported` | Warning | An installed browser does not apply `MediaCapture` and asks the user instead (Firefox and, since 0.11.0, Chromium-based browsers). |
| `permission-grant-withheld` | Warning | A browser fallback (`EmbeddedThenBrowser`, `Fallbacks`) opens without the grant. |

Sensitive permissions remain denied unless the window opts into a typed grant.
WebView2, WKWebView, WebKitGTK and GTK4 windows grant `MediaCapture` only to the
presented origin: the requesting frame and the top-level document must both have
it. Without the grant they deny camera and microphone; on macOS the system still
asks the user once for the application's own access, which a packaged bundle
gets only with `RaxMacCameraUsageDescription` or
`RaxMacMicrophoneUsageDescription`
([packaging guide](../../../docs/packaging.md#camera-and-microphone)). WebKitGTK does not say
which frame asks, so while the page contains a frame of another origin, the
window denies every camera and microphone request, and WebKit then refuses the
page's later requests until it reloads. Frames of another origin can ask only
when the page delegates capture to them (`<iframe allow="camera; microphone">`);
ask for capture before you show such a frame. A hosted region's frame is decided
by its guest's grant instead (`region/1`, from 0.18.0); on WebKitGTK, which
does not say which frame asks, the window denies it as any frame of another
origin. A browser cannot limit a grant to
one origin, so a browser fallback opens without it and reports
`permission-grant-withheld` to the diagnostic sink and the logger; an explicitly
selected browser asks the user, naming the requesting origin, and reports
`permission-grant-unsupported`. A custom `IDesktopWindowHostFactory` reports the options it
rejects or ignores through `ValidateOptions`. Direct legacy capability failures retain a redacted, correlated
host diagnostic; the TypeScript transport maps its own frontend failures to
typed correlation-bearing errors.

Linux embedded hosting requires an explicit selection before opening a window:

```csharp
var options = new DesktopHostOptions
{
    Linux = new() { EmbeddedBackend = LinuxEmbeddedBackend.Gtk3WebKit41 },
};
await using var host = await DesktopHost.StartAsync(options);
```

GTK4 also requires the main-thread entry point in
[RunicArtifex.Desktop.Gtk4](../RunicArtifex.Desktop.Gtk4/README.md), along with
`Gtk4WebKit6` and `Gtk4WindowHostFactory`. Follow that provider's complete
startup example before introducing a top-level `await`.

Runic Artifex Windows and Views pass the same `DesktopHostOptions` to `RaxDesktopHost.Run`
from `RunicArtifex.Application.Views.Desktop`, which starts the host.
No Linux toolkit is selected by default. Browser-only applications need no GTK
selection. `DesktopPlatform.GetAvailability().LinuxBackends` inspects both library sets
without loading either toolkit; `host.GetPresentationPreflight(...)` evaluates the
configured provider. A process cannot change GTK versions after claiming a backend.
`EmbeddedThenBrowser` remains an explicit browser fallback, never a GTK3/GTK4 retry.
It falls back when the embedded presentation cannot start, not when it opens but its
page never connects: that fails with `presentation-connection-timeout`, and the inner
`TimeoutException` says how far the page got.
`ConnectionTimeout` counts from the launch until the page's first request reaches
the server, and from that request once it has: a browser or WebView that starts
slowly and requests its page just before the deadline still gets the whole timeout
to finish the Bridge handshake, so one launch waits at most twice the timeout.
Only the page's requests count: those with the window's client cookie, which the
page's first response sets, or with the launch code of the browser the window
started. A development tool or security scanner that probes the listener gets its
usual answer but neither moves the deadline nor prevents a stalled browser's relaunch.
An embedded WebView that has requested nothing yet but is still loading the page
extends the timeout: it does not run out while the WebView's first navigation is in
progress, nor within a whole timeout of the last startup step the WebView reported,
up to four times `ConnectionTimeout` (60 seconds with the default). A fresh WebView2
profile can take many seconds to start while Windows services the disk, and the
Windows WebView2 windows report this progress; the other embedded windows and
browsers keep the plain timeout. Each extension logs event 3021, and a timeout at the
limit says how long the WebView was still loading.
For an embedded WebView the launch is its first navigation. Creating the WebView2
environment and controller comes before it, under no deadline. The first WebView2
start after a runtime or Windows update can spend tens of seconds there with a cold
disk: 13 to 78 seconds on new `windows-2025` runners with WebView2 156, where later
starts with fresh profiles took under a second and the page connected within 2
seconds of the window appearing. So the window does not wait for WebView2 longer than
1.5 seconds: it then appears with a loading surface, which has the window's
placement, size, maximized or full-screen state, title
(`DesktopPlatformTexts.LoadingTitle`, `Loading…` by default, until the page sets
one; it is also the surface's accessible name) and icon, the background of its `ColorScheme` (or of the Windows app
theme, or the high-contrast colors) and an indeterminate progress bar, and the
WebView takes its place once it exists. A start within 1.5 seconds shows the window
once WebView2 is ready, as before; a `Hidden` window stays hidden, and a
`Transparent` one waits for WebView2 as before. Closing the window during loading
closes it without asking `ConfirmCloseAsync`, as nothing has loaded:
`OpenWindowAsync` returns it closed, and no fallback presentation opens.
A browser that is still running but has requested nothing after `ConnectionTimeout`
is stopped and launched again, with a fresh profile unless the window sets one.
Each relaunch reports `browser-launch-stalled` as a warning and logs event 3004.
`DesktopHostOptions.BrowserLaunchAttempts` (default 2, at most 5; 1 disables it)
bounds the launches, and each one waits the whole `ConnectionTimeout`. Stopping a stalled
browser can take up to about 16 seconds more (close, kill, output and profile cleanup),
so with the defaults a window that never connects fails after at most about 46 seconds
instead of 15. A page that was requested, a browser that exited and embedded WebViews
are not relaunched.
A browser can restart itself at launch: the process Runic Artifex started exits and a new copy
opens the window. Edge does this when its environment carries a Windows compatibility
layer (`__COMPAT_LAYER`, which Explorer sets for some starts) and to drop elevation. On
Windows, Runic Artifex removes `__COMPAT_LAYER` from the browser's environment (not from the
application's) and passes Edge `--edge-skip-compat-layer-relaunch`, also beside the
application's own `BrowserArguments`. When the started process still exits before the
page's first request, the window keeps waiting for the copy until `ConnectionTimeout`;
the launch code stays single-use and is withdrawn at the deadline. A copy that never
connects fails with `presentation-browser-handed-off`, which, like a connection timeout,
opens no fallback. Runic Artifex does not own the copy's process: `ProcessId` is 0, and the
window counts as closed once its page has been disconnected for 5 seconds, not when a
process exits. Closing such a window from the application ends its page's connection
but cannot close the browser's window.
The page's Bridge sends its token check as soon as its WebSocket opens. A WebSocket
that sends none is closed after 10 seconds, or after 2 seconds when a newer WebSocket
needs the only connection, and the page's Bridge reconnects. Each close logs event
3005. A WebSocket whose token does not match gets `false` and is closed at once, so
it does not hold the connection, and it is never authenticated. A WebSocket whose
token matched is never closed by the handshake deadline. The timeout message lists
what the server saw of the handshake, with times since launch. On Windows, the
WebView2 window (and a WPF `RaxWebView`) adds what WebView2 did before its page
connected: `WebView2 controller created` (with the runtime's version), `WebView2
navigation started`, the first navigation's end (`completed`, or `failed:` with
WebView2's error status) and any failed process. A timeout that lists `WebView2 navigation started` but no request
was spent inside WebView2, after it had started loading the page. The first document
request's own start and end are listed too, as WebView2's network stack reports them
through the DevTools protocol while that request is pending (`WebView2 network events
on` once they are reported): `WebView2 document request started`, then `WebView2 document response: HTTP <status>` or `WebView2 document request
failed: <error>`. A stall before `document request started` is spent before WebView2
sends the request; one after it, in WebView2's network stack. When no request reached
the server, the last entry says whether the server still accepted a loopback connection
at the timeout and how long a small write-through to the profile's folder (or the
temporary folder) took, which tells a WebView that waited from a machine that stalled.
GTK4 stays optional; existing first-party applications explicitly retain GTK3.

The optional native dispatcher interface lets application platform services use the
same owner/lifetime checks with custom hosts. Window capabilities are forwarded from
the provider, including operations unavailable under GTK4/Wayland. For native file
pickers and clipboard, register the matching GTK platform provider and the
[portal service](../RunicArtifex.Platform.Linux.Portal/README.md). RunicArtifex.Application.Views.Desktop
selects the provider for the running backend from `services.AddRaxPlatformServices()`.

## Showing, hiding, closing and the native handle

`DesktopWindowOptions.Hidden` opens an embedded window without showing it, and
an installed browser headless. `DesktopWindow.SetVisibleAsync(false)`, or
`HideAsync`, hides an open embedded window and `SetVisibleAsync(true)`, or
`ShowAsync`, shows it again; `FocusAsync` shows it and gives it focus. Every embedded window reports
`DesktopWindowCapabilities.Visibility`; an installed browser cannot be hidden.
A hidden window stays open: its page keeps running, its Bridge stays connected,
`IsOpen` stays `true` and `WaitForCloseAsync` keeps waiting. Only the
application can show it again, so keep a way to reach it, such as a status icon.
Whether showing also activates the window is up to the platform and window
manager; `FocusAsync` always does.

`DesktopWindow.Closed` is raised once after the window has closed, whatever
closed it: the user, `RequestCloseAsync`, `CloseAsync`, disposing the surface or
host, or the user closing an installed browser. It is the event counterpart of
`WaitForCloseAsync`, like `Window.Closed` in WPF and Avalonia. It runs on the
thread pool; `IsOpen` is then `false` and `State` holds the last state. A
handler that throws is logged as event 3013, `WindowClosedHandlerFailed`.
Watching starts when the first handler is added. `WaitForCloseAsync` also waits
for the native window's resources to be released.

```csharp
var window = await surface.OpenWindowAsync(new DesktopWindowOptions());
window.Closed += (_, _) => settings.Save(window.State?.Placement);
await window.HideAsync();             // to the status icon
await window.ShowAsync();             // back
```

### Closing after the work has drained

`DesktopWindowOptions.CloseDrainAsync` keeps a window open and visible after its
close was approved until the application's work has ended, then closes it
without asking again. Runic Artifex Windows set it from `RaxWindowOptions.CloseDrain`
(`RaxDesktopHostOptions.CloseDrain` for every Window); a window the application
opens itself, such as one with `DesktopPlatformServices.AttachWindowServices`,
sets it directly:

```csharp
var work = new AcceptedWorkScope();   // the application's durable work
var window = await surface.OpenWindowAsync(new DesktopWindowOptions
{
    ConfirmCloseAsync = AskToSaveAsync,                                // decides first
    CloseDrainAsync = (_, ct) => new(work.WaitForAcceptedAsync(ct)),   // then the window waits
});
```

- **When it runs.** Once per window, on the thread pool, after the user's close
  (close button, Alt+F4, Command and W, the window manager),
  `DesktopWindow.RequestCloseAsync` or a quit's close guard was approved, and when
  the host shuts down. `DesktopCloseDrainContext.Reason` says which
  (`DesktopCloseReason`, an open set). A refusal of `ConfirmCloseAsync` changes
  nothing, so admission of new work stays open until every guard agreed.
- **While it runs.** The window moves, minimizes and repaints, and its page stays
  connected. A second close by the user is ignored, and `RequestCloseAsync`
  returns `true` at once: it returns at the decision, not when the window has
  gone, so a "Save and close" command that is itself the work being waited for
  does not wait for itself. `WaitForCloseAsync` waits for the window.
- **How it ends.** The window closes when the callback returns, also when it
  throws (event 3022, `WindowCloseDrainFailed`). Its token is cancelled by a
  forced close (`CloseAsync`, disposal), the shutdown's limit and the host's
  disposal; the window then closes even if the callback has not returned.
  Cancellation ends the visible phase only: Runic Artifex cancels none of the
  application's work.
- **Every built-in host.** WebView2, WKWebView, WebKitGTK with GTK 3 and
  `RunicArtifex.Desktop.Gtk4` refuse the native close through their close confirmation
  (`DesktopWindowCapabilities.CloseConfirmation`), which the drain uses even
  without `ConfirmCloseAsync`. An installed browser, or a custom window host
  without close confirmation, cannot keep its window open: the window closes at
  once, the drain runs after it, `WaitForCloseAsync` returns after the drain, and
  the window opens with the warning `close-drain-unavailable`.

A **shutdown** (the first Ctrl+C, SIGTERM, SIGHUP or closed Windows console, and
a quit once `ConfirmQuitAsync` and the windows' guards agreed) drains in this
order:

1. `DesktopHost.ShutdownStarting` is cancelled.
2. The windows without a drain close at once. The others drain in parallel
   (`DesktopCloseReason.Shutdown`); a window already draining after a user close
   keeps its drain. Event 3023, `DesktopShutdownDraining`, is logged.
3. When every drain returned, or `DesktopHostOptions.ShutdownDrainTimeout` (30
   seconds by default, `Timeout.InfiniteTimeSpan` for no limit) has passed,
   `DesktopHost.ShutdownRequested` is cancelled and the remaining windows close.
4. The application returns as usual; work it still owns ends on its own.

Without a window that drains, both tokens are cancelled together, as before 0.19.
Observe `ShutdownStarting` for work that should stop early, such as polling, and
leave the work the drains wait for alone. The operating system can end the
process earlier, whatever the application does, so keep its limits above
`ShutdownDrainTimeout`:

| Limit | Default |
| --- | --- |
| Closing a Windows console | about 5 seconds |
| Windows logoff and shutdown | Windows' own |
| systemd `TimeoutStopSec` | 90 seconds |
| `docker stop` (`-t`) | 10 seconds |
| A hosting application's `RaxHostedApplicationOptions.StopTimeout` | 10 seconds |
| A second Ctrl+C | at once |

On macOS a quit's reply to the system waits until the application returned, so a
logout waits for the drain too. The close drain is stable since 0.22; it was
experimental under `RAXDESK105` in 0.19 to 0.21.

`DesktopWindow.NativeHandle` is the top-level window of an open embedded window,
or zero for an installed browser or a closed window. Its kind depends on the
window host:

| Window host | `NativeHandle` |
| --- | --- |
| Windows, WebView2 | `HWND` |
| macOS, WKWebView | `NSWindow*` |
| Linux, GTK 3 and WebKitGTK 4.1 | GTK 3 `GtkWindow*` |
| Linux, GTK 4 (`RunicArtifex.Desktop.Gtk4`) | GTK 4 `GtkWindow*` |
| [Custom window host](#custom-window-hosts) | What its `IDesktopWindowHost.NativeHandle` reports |

Read on another thread, the value is for identity only, such as comparing
windows: AppKit and GTK objects may be used only on their UI thread. Pass any
call on the handle to `InvokeNativeAsync`, which runs it there with the handle.

`DesktopPlatform.IsHighContrast` reads the current high-contrast setting once:
a Windows contrast theme, macOS "Increase contrast", or a GTK high-contrast
theme. A window without `DesktopWindowOptions.HighContrast` follows the setting
while it is open: the page's `webui.isHighContrast()` reads it at each call, and
the Windows loading surface repaints in the contrast theme's colours when one is
turned on or off. The web views follow the desktop themselves (see
[contrast, forced colours and reduced motion](#contrast-forced-colors-and-reduced-motion)).
To follow the three-state contrast preference (`DesktopAppearance.Contrast`:
none, more contrast, forced colours) and the forced palette in .NET, observe
`IDesktopSettings` from RunicArtifex.Platform.

### Light and dark windows

`DesktopWindowOptions.ColorScheme` forces a window light or dark;
`DesktopColorScheme.NoPreference`, the default, follows the system. The page's
`prefers-color-scheme` follows it, and so does the window itself:

```csharp
await surface.OpenWindowAsync(new DesktopWindowOptions { ColorScheme = DesktopColorScheme.Dark });
```

| Window host | What `Light` and `Dark` set |
| --- | --- |
| Windows, WebView2 | The WebView2 profile's preferred color scheme and the title bar's dark mode |
| macOS, WKWebView | `NSWindow.appearance` (Aqua or Dark Aqua), which the web view inherits |
| WPF `RaxWebView` | The child WebView2's preferred color scheme; the WPF window keeps its own chrome |
| Linux, GTK 3 and GTK 4 | Nothing: WebKitGTK follows the GTK theme for every window |
| Installed browsers | Nothing |

WebView2 keeps the preferred color scheme per profile, so windows that share a
`ProfilePath` show the scheme of the last one opened with a scheme; each
window has its own profile unless `ProfilePath` is set. Without the option, a
Windows title bar follows the system's app mode (Settings > Personalization >
Colors, "Choose your app mode"), also when the user switches it while the
window is open, and a contrast theme keeps its own title bar colours; the page's
`prefers-color-scheme` follows the system as before. Where the option has no effect,
`DesktopHost.Validate` warns with `color-scheme-unsupported` and the window
follows the system. A [custom window host](#custom-window-hosts) receives the
option in `DesktopWindowHostOptions.ColorScheme`, and reports
`color-scheme-unsupported` from `ValidateOptions` if it cannot apply it.

#### Switching while the application runs

`DesktopHost.SetColorSchemeAsync` switches the whole application, for example
when the user picks a theme in the settings; `DesktopWindow.SetColorSchemeAsync`
switches one open window. Both need `DesktopWindowCapabilities.ColorScheme`,
which every built-in embedded window reports:

```csharp
await host.SetColorSchemeAsync(DesktopColorScheme.Dark);   // every window without its own scheme
await window.SetColorSchemeAsync(DesktopColorScheme.Light); // this window, until it returns to NoPreference
```

A window shows its own scheme (`DesktopWindowOptions.ColorScheme`, or its last
`SetColorSchemeAsync`) when that is `Light` or `Dark`; with `NoPreference` it
shows the application's (`DesktopHost.ColorScheme`), and that, by default, the
system's. Windows that open later follow the application's scheme too. The
page's `prefers-color-scheme` and form controls change at once, without a
reload. `DesktopWindow.ColorScheme` reports the scheme the window shows now,
and changes only once the window applied it: a switch that fails leaves it.

| Window host | What a switch sets |
| --- | --- |
| Windows, WebView2 | The profile's preferred color scheme and the title bar's dark mode (`DWMWA_USE_IMMERSIVE_DARK_MODE`, attribute 19 on Windows 10 1809 to 1909). `NoPreference` returns the profile to the system's scheme and the title bar to the system's app mode, which it follows from then on (`WM_SETTINGCHANGE` "ImmersiveColorSet") |
| macOS, WKWebView | `NSWindow.appearance`; the application's scheme also sets `NSApp.appearance`, which menus, alerts and panels follow |
| Linux, GTK 3 | GTK's `gtk-application-prefer-dark-theme` setting, which WebKitGTK's `prefers-color-scheme` follows |
| Linux, GTK 4 | GTK's `gtk-interface-color-scheme` (GTK 4.20 or later) and `gtk-application-prefer-dark-theme`; the libadwaita style manager instead when the application has initialized libadwaita |
| WPF `RaxWebView` | The child WebView2's preferred color scheme |
| Installed browsers | Nothing: `DesktopWindow.SetColorSchemeAsync` throws `DesktopException` (`window-capability-unavailable`), and the application's scheme skips them |

Some schemes are not a window's own. A window reports
`DesktopWindowCapabilities.PerWindowColorScheme` when its scheme is; without
it, the scheme is shared:

- **Linux.** GTK's settings, and the libadwaita style manager, belong to the
  process, so every GTK window shares one scheme.
- **Windows, a configured `ProfilePath`.** WebView2 keeps the preferred color
  scheme per profile, so the windows that share a `DesktopWindowOptions.ProfilePath`
  share it. A window without one gets a profile of its own and keeps its own scheme.

`DesktopWindow.SetColorSchemeAsync` on a shared scheme changes every window
that shares it, and `ColorScheme` of each reports the change.
`DesktopHost.SetColorSchemeAsync` first switches the windows whose scheme is
their own, then applies the application's scheme to every shared one, so the
application's scheme wins whatever order the windows are in. On Linux
`NoPreference` resets GTK's settings (`gtk_settings_reset_property`, GTK 3.20
and GTK 4), so they follow the desktop again, also when the user changes it
later. A GTK theme without a dark variant keeps its own colors in the window's
frame, though the page still follows. A custom window host switches by
implementing `IDesktopColorSchemeWindowHost`, and reports
`PerWindowColorScheme` when the scheme is the window's alone; Runic Artifex treats the
windows of a configured `ProfilePath` as sharing it.

Runic Artifex Windows reach the same switch host-neutrally through
`IRaxWindowPresentation.SetColorSchemeAsync` (RunicArtifex.Application.Views).

### Contrast, forced colors and reduced motion

Unlike the color scheme, a window's contrast and motion are the desktop's:
Runic Artifex sets none of them, and each web view reads the desktop's settings
itself. A page reads them with CSS media queries (`prefers-contrast`,
`forced-colors`, `prefers-reduced-motion`). In .NET, `IDesktopSettings`
reports the same preferences as `DesktopAppearance.Contrast`, `SystemColors`
and `ReducedMotion`. What each engine reports (checked by the native smokes,
`RunicArtifex.Desktop.WebViewSmoke --appearance` and `RunicArtifex.Desktop.Gtk4.Smoke --appearance`):

| Engine | `prefers-contrast` | `forced-colors` | `prefers-reduced-motion` | While the window is open |
| --- | --- | --- | --- | --- |
| Windows, WebView2 | Chromium's value for the contrast theme while one is on, otherwise `no-preference` | `active` while a contrast theme is on, with the theme's colours | `reduce` when "Animation effects" (client area animations) is off | A window reads them when it opens. An open page may not follow a change: in CI it did not follow "Animation effects" |
| macOS, WKWebView | `more` with "Increase contrast" | Always `none`: macOS does not force colours | `reduce` with "Reduce motion" | Not checked live: the smoke cannot switch these settings while it runs; CI checks the page with "Increase contrast" off and on, set before the process starts |
| Linux, WebKitGTK 4.1 (GTK 3) | `more` with GTK's `HighContrast` or `HighContrastInverse` theme, which GNOME's settings daemon selects for "High Contrast" | Always `none` | `reduce` when GTK's `gtk-enable-animations` is off | Follows |
| Linux, WebKitGTK 6.0 (GTK 4) | `more` with GTK 4.20's `gtk-interface-contrast`; an older GTK 4 has no such setting | Always `none` | `reduce` with GTK 4.20's `gtk-interface-reduced-motion` | Reads them when the process's first web view starts, and does not follow a later change (WebKitGTK 2.54) |
| Installed browsers | The browser's own | The browser's own | The browser's own | The browser's |

`IDesktopSettings.WatchAsync` reports a change whether or not the page follows it. The
Windows smoke checks that a watch reports the switched animations and contrast theme
from the desktop's change notifications alone, with the contrast theme's palette, and
the macOS smoke that `IDesktopSettings` agrees with NSWorkspace, with "Increase
contrast" off and on.

A Runic Artifex Views page also gets the desktop's values from the host
(`appearance/1`, see the
[Views README](../RunicArtifex.Application.Views/README.md#appearance)): the text
scale, the accent colour and the forced-colours palette, which no engine
exposes to script, and the contrast and motion preferences, so its appearance
store follows a change where the engine does not, as in WebKitGTK 6.0, and
reports the engine's and the host's values separately. The page's CSS still
sees only the engine's media queries.

### Owned and window-modal windows

`DesktopWindowOptions.Owner` makes a window belong to another, and
`Modality = DesktopWindowModality.Window` makes the owner take no input until the
window closed (since 0.16):

```csharp
var dialog = await dialogSurface.OpenWindowAsync(new DesktopWindowOptions
{
    Owner = DesktopWindowOwner.FromWindow(mainWindow),
    Modality = DesktopWindowModality.Window,
});
```

- On Windows the owner's `HWND` is the window's owner: it stays above the owner
  and has no taskbar button. A window-modal window disables the owner
  (`EnableWindow`) while it is shown and enables it again before it is destroyed,
  so Windows activates the owner rather than another application.
- On macOS the window is a child window of the owner's `NSWindow`, which keeps it
  above the owner and moves it with it; a window-modal one is the owner's sheet,
  which ignores the window's position. A sheet has no title-bar close button and
  Esc does not close it, so its page needs a Cancel button. AppKit shows one
  sheet of an owner at a time: a second window modal to the same owner is queued,
  invisible, until the first ends, and `FocusAsync` focuses the visible one.
- On Linux the window is `transient_for` the owner's GTK window (GTK 3 and GTK 4).
  A window-modal one makes the owner insensitive while it is shown.
  `gtk_window_set_modal` is not used: GTK makes such a window modal to every
  window of the application. A blocked owner ignores the window manager's close,
  as a disabled Win32 window and a macOS window with a sheet do.
- A window-modal window opened `Hidden` blocks its owner from its first show, and
  hiding it lets the owner take input again. Several windows can be modal to one
  owner, and a modal window can have its own; an owner takes input again when the
  last one that blocks it closed or was hidden.

With a `DesktopWindow` owner, the windows it owns are in `owner.OwnedWindows`,
`SetVisibleAsync(false)` on the owner hides them first and showing it shows them
again, and `FocusAsync` on a blocked owner focuses its modal window after it. A
close the owner's `ConfirmCloseAsync` decides (the user's, or
`RequestCloseAsync`) and a quit first ask the `ConfirmCloseAsync` of the windows
it owns, innermost first and the last opened first: one that refuses keeps the
owner open, and a window-modal one that agrees closes before the owner is asked.
`CloseAsync`, `DisposeAsync` and the close of an owner without a confirmation
close the owned windows without asking. `DesktopWindowOwner.FromNativeHandle(handle)`
takes a window of another framework, such as WPF
(`WpfPlatformServices.ForDesktopWindowOwner`), whose life Runic Artifex does not follow.

An installed browser ignores `Owner`, and `DesktopHost.Validate` reports
`window-option-unsupported`. An owner that is not an open embedded window when
the window opens is ignored and reported as `window-owner-unavailable`, and the
window opens on its own. `Modality` without `Owner` is invalid. Custom window
hosts receive the owner in `DesktopWindowHostOptions.OwnerHandle` and `Modality`
when they report `DesktopWindowCapabilities.Ownership`; every built-in host does.

## Drag regions in a frameless window

An embedded window opened with `DesktopWindowOptions.Frameless` has no title
bar, so the page marks the parts that move the window with the custom property
`--webui-app-region`:

```css
header { --webui-app-region: drag; }
header button, header input { --webui-app-region: no-drag; }
```

The nearest of an element and its ancestors that declares the property decides:
`drag` makes the element a drag region, `no-drag` takes it and its descendants
out of one, and other values do not count as a declaration. A primary-button
press in a drag region followed by a move with the button held moves the window
as its title bar would; releasing the button ends the move. A click alone, such
as one on a control, does not move the window. The window moves only while the
page's Bridge is connected. Being a custom property, the declaration works in any stylesheet and is inherited, so mark the
controls inside a drag region `no-drag`.

This applies to every embedded window host: WebView2, WKWebView, WebKitGTK,
`RunicArtifex.Desktop.Gtk4` and [custom window hosts](#custom-window-hosts), which move
the window in `IDesktopWindowHost.BeginMoveAsync`. A window in an installed
browser ignores `Frameless`. On macOS, the CSS `app-region` declarations of
the [next section](#title-bar-and-drag-regions-on-macos) also apply.

The page script that finds the regions and asks for the move is
[`Internal/WebUiBridge.js`](Internal/WebUiBridge.js) (`resolveDragRegion` and
`installCustomWindowDrag`); [`WebUiWindow.cs`](WebUiWindow.cs) turns it on for an
embedded frameless window (`GetBootstrapScript`), and
[`Internal/WebUiSession.cs`](Internal/WebUiSession.cs) passes the request to the
host (`BeginEmbeddedWindowMoveAsync`). The rules for a host other than Runic Artifex
Desktop are in [Desktop page services](../../../specs/desktop/page-services.md#window-drag-regions).

## Title bar and drag regions on macOS

`DesktopWindowOptions.MacOS.TitleBar` gives the macOS window the custom header
most Mac apps have. `MacOSTitleBarStyle.Hidden` lays the title bar transparent
over the page, which then fills the whole window, hides the title and keeps the
close, minimize and zoom buttons (the traffic lights); `Transparent` does the
same but keeps showing the title. `TrafficLightPosition` moves the buttons, in
points from the window's top-left corner to the close button's, so they line up
with the page's header, as Electron's `trafficLightPosition` does:

```csharp
var window = await surface.OpenWindowAsync(new DesktopWindowOptions
{
    MacOS = new() { TitleBar = MacOSTitleBarStyle.Hidden, TrafficLightPosition = new(16, 18) },
});
```

The page draws its own header and leaves room for the buttons, about 80 points
at the left with AppKit's position. The window still takes the page's `<title>`,
which VoiceOver and the Window menu use. Windows, Linux, installed browsers and
custom window hosts ignore these options; `Validate` reports the options a
frameless or kiosk window ignores, since it has no title bar.

A window with a `Hidden` or `Transparent` title bar, and a `Frameless` window,
moves when the user drags a part of the page marked with the CSS that Electron
uses:

```css
header { app-region: drag; }           /* or -webkit-app-region: drag */
header button, header input { app-region: no-drag; }
```

The last region over a point in document order decides, so controls in a drag
region need `no-drag` to keep their clicks. A double click in a drag region
zooms or minimizes as System Settings › Desktop & Dock › "Double-click a
window's title bar to" says, and the first click into an inactive window drags
it, as a title bar does. The hit test runs in the application's process when the
mouse button goes down: a script Runic Artifex adds to the page reports the regions
whenever the layout changes, without a Bridge call. WebKit drops `app-region`
declarations when it parses CSS, so the script reads them from the source of
`<style>` elements, style attributes and `<link rel="stylesheet">` sheets of the
page's own origin; a sheet of another origin, or a rule added through the CSSOM,
needs the custom property `--app-region: drag` (or `no-drag`) instead, which
WebKit keeps. Regions apply in the top-level page, not in frames, and not while
the page is pinch-magnified.

Every macOS window can become the key window, so a frameless or kiosk window,
also one that cannot be resized, takes keyboard input once it is focused.

## Links, new windows, downloads and developer tools

Since 0.10.0 an embedded window keeps its page on the application.
`DesktopWindowOptions.WebContent` (`DesktopWebContentPolicy`) controls it; the
defaults are:

- **External links open in the default browser.** A top-level navigation stays in
  the window only for the application's origins: the surface's origin and its
  `DesktopSecurityPolicy.AdditionalOrigins`. A link the user clicks to another
  `http`, `https` or `mailto` URL is cancelled and opened with the system's
  handler (a `mailto` URL that names an attachment is refused). Navigations a
  script starts without a click, and other schemes, are cancelled. Iframes are
  not affected.
- **No second WebView window.** A `target="_blank"` link or `window.open` for
  another origin follows the same rule; one for the application's own origin is
  cancelled. Open further windows from .NET.
- **Downloads are refused.**
- **Developer tools only in Development.** F12 and Inspect Element (WebView2),
  the WebKitGTK inspector and Safari's Web Inspector (WKWebView, macOS 13.3 and
  later) are available only when `DOTNET_ENVIRONMENT`, or else
  `ASPNETCORE_ENVIRONMENT`, is `Development`, as under `dotnet rax dev`. Before
  0.10.0 WebView2 always had them, including in Release builds, which let anyone
  at the keyboard script the page and its Bridge. WebKit's remote inspector does
  not follow the WebKitGTK setting, so outside Development the GTK 3 and GTK 4
  hosts also remove `WEBKIT_INSPECTOR_SERVER` and `WEBKIT_INSPECTOR_HTTP_SERVER`
  from the process's environment before their first web view, also when
  `DevTools` is `true`. WebView2 opens a DevTools Protocol endpoint for
  `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS` (`--remote-debugging-port`) in any
  process, so outside Development the Windows host removes that variable before
  it creates its WebView2 environment, too.

```csharp
await surface.OpenWindowAsync(new DesktopWindowOptions
{
    WebContent = new DesktopWebContentPolicy
    {
        ExternalNavigation = DesktopExternalNavigation.Block, // or AllowInWindow, as before 0.10.0
        AllowDownloads = true,
        DevTools = true, // or false; null follows the environment
    },
});
```

`AllowInWindow` loads other origins in the window, as before 0.10.0, and loads
an external new-window request there too. With `AllowDownloads`, WebView2 shows
its download dialog and WebKitGTK saves `<a download>` links and
`Content-Disposition: attachment` responses to the download folder. The macOS
window (WKDownload) saves `<a download>` links, including a page's `blob:`
export, attachments and responses WKWebView cannot show to the user's
Downloads folder under the suggested name; it never replaces a file but saves
`report (1).csv` next to `report.csv`, and it marks the file with the
quarantine of web downloads, so Gatekeeper checks it when it is opened. A
sandboxed application needs `com.apple.security.files.downloads.read-write` for
that folder ([packaging](../../../docs/packaging.md#app-sandbox-and-the-mac-app-store)).
WebView2 and WebKitGTK
tell a click from a script's `click()` on a link; WKWebView does not, so on
macOS a page script can still open an external `http`, `https` or `mailto` URL
in the browser. WebKitGTK cannot tell which frame a navigation is for until the
response arrives, so an external page that a top-level navigation asks for is
requested and then cancelled. Installed browsers do not apply
the policy. A [custom window host](#custom-window-hosts) receives it, with the
Development default resolved, in `DesktopWindowHostOptions.WebContent`, and the
application's origins besides the presented URL's in
`DesktopWindowHostOptions.AdditionalOrigins`; `RaxWebView` applies it as the
built-in hosts do.

### The WebView2 DevTools window and DevTools extensions

Since 0.21 a WebView2 window whose developer tools are on (in Development, by
default) has an **Open DevTools** item in its system menu (Alt+Space, or a
right click on the title bar), and `DesktopWindow.OpenDevToolsAsync` opens the
same Edge DevTools window from code. Since 0.23 it shows WebKit's Web Inspector
in a WebKitGTK window (GTK 3 and GTK 4). It returns `false` when the window's
developer tools are off, as in production, and on WKWebView, an installed
browser or a custom window host.

The menu bar has a standard command for it (since 0.23):
`DesktopMenuItem.OpenDevToolsCommandId` (`rax.devtools.open`), the one id
with the reserved `rax.` prefix that a menu bar item may name. Runic Artifex runs it
for the key window before the window's and the application's command targets,
which never see it, and the item is enabled only in Development, in a window
whose developer tools are on, on WebView2 and WebKitGTK. It is disabled on
macOS, in an installed browser, on CS-WebUI and in a custom window host, and
context menus and status icon menus refuse it. The `rax-app` template
declares it as View ▸ Developer Tools in Development, except on macOS:

```csharp
MenuBar = developing && !OperatingSystem.IsMacOS()
    ? [new DesktopMenu("View", [new DesktopMenuItem("Developer Tools", DesktopMenuItem.OpenDevToolsCommandId)])]
    : [],
``` A DevTools window that WebView2
fails to open from the system menu is reported to `DiagnosticSink` as
`devtools-window-failed`.

`DesktopHostOptions.DevToolsExtensions` lists unpacked browser extensions, such
as React Developer Tools or Vue.js devtools, that WebView2 windows load in
Development, so their panels appear in the DevTools window. The
`RAX_DESKTOP_DEVTOOLS_EXTENSIONS` variable adds folders for one session,
separated by `;`, for example with `dotnet rax dev -e`. `dotnet rax dev`
also appends the Runic Artifex DevTools extension that it ships (a **Runic Artifex** panel with
the page's Views and Bridge calls) to that variable in Development, unless you
pass `--no-devtools-extension`; see the
[RunicArtifex.Tool README](../../../tools/RunicArtifex.Tool/README.md#the-runic-artifex-devtools-extension).

```csharp
await using var host = await DesktopHost.StartAsync(new DesktopHostOptions
{
    DevToolsExtensions = [@"C:\Tools\react-devtools-extension"],
});
await window.OpenDevToolsAsync();
```

Only in Development does the WebView2 environment enable extensions; outside it
the list is ignored and the environment keeps them off. Extensions belong to the
WebView2 profile: a window installs them before its first page loads, once per
profile and process, and every window of the profile then runs them. WebView2
keeps an installed extension until its files change; in Development Runic Artifex
removes the ones it installed whose folders are no longer listed, recorded in
`RunicArtifex.DevToolsExtensions.json` in the user data folder, and never another
extension. A folder it rejects is
reported to `DiagnosticSink` as `devtools-extension-failed`. Hosted windows load
none. See the [debugging guide](../../../docs/debugging.md#the-browsers-developer-tools-per-engine).

### An installed browser's DevTools Protocol endpoint

Since 0.22, in Development, a window shown in an installed Chromium browser
(Chrome, Edge and the others; CS-WebUI) opens that browser's Chrome DevTools
Protocol endpoint on 127.0.0.1 when `RAX_WEBUI_REMOTE_DEBUGGING_PORT` asks for
it: `0` for a free port, or a fixed one. `dotnet rax dev --debug-endpoint` and
the template's CS-WebUI script-debugging profile set it, and an IDE's JavaScript
debugger attaches to the port (Visual Studio's Attach to Process). Any local
process can attach to it too. A fixed port is held until the browser starts,
and is reported only after `/json/version` answers on 127.0.0.1 and, on Linux,
no other user listens there. A taken one becomes a free port, with a warning
(event 3043); one that cannot be confirmed is not reported (event 3042).
Outside Development, with `DevTools = false` in the window's `WebContent`
policy, or when the window's `BrowserArguments` name `--remote-debugging-port`
themselves, Runic Artifex adds no port. The Development port goes beside Runic Artifex's Chromium
defaults, which other custom arguments replace. See the
[debugging guide](../../../docs/debugging.md#cs-webui-pages-in-a-javascript-debugger).

### Printing

Runic Artifex has no printing API: the page prints itself with `window.print()`, and an
`@media print` stylesheet chooses what goes on paper. WebView2, also in WPF's
`RaxViewHost`, shows its print preview, WebKitGTK the GTK print dialog, and an
installed browser or a CS-WebUI window the browser's. WKWebView leaves
`window.print()` to its host, and the macOS window does not handle it, so on
macOS nothing happens. To print there, or to print a document rather than the
page, write it to a PDF or HTML file in .NET and open it with
`IDesktopFileLauncher.LaunchAsync` from RunicArtifex.Platform; the user prints it from
the default application, such as Preview. CI does not check printing.

## Window activity

An embedded window whose `Capabilities` include `DesktopWindowCapabilities.Activity`
reports in `DesktopWindow.Activity` whether it is active (has the desktop's
keyboard focus), minimized and visible, and raises
`DesktopWindow.ActivityChanged` after each change, so an application can pause
polling or animations nobody sees, or decide whether to notify:

```csharp
window.ActivityChanged += (_, e) => poller.Interval = e.Activity.IsActive ? fast : slow;
```

Every built-in embedded window reports it from its own events: `WM_ACTIVATE`
and `WM_WINDOWPOSCHANGED` on Windows, the key-window, miniaturize and occlusion
notifications on macOS, `notify::is-active`, `notify::visible` and the
iconified state on Linux (GTK 3 and GTK 4). The event runs on the thread pool,
never concurrently, and changes that arrive while a handler runs are combined;
a handler that throws is logged as event 3040, `WindowActivityHandlerFailed`.
A minimized or hidden window is neither active nor visible, and a closed one
reports itself inactive and hidden in a last event. Wayland compositors do not
report that a window was minimized: the GTK 4 window (GTK 4.12 and later)
reports a window the compositor stopped showing as not visible, and the GTK 3
window on Wayland only reports that it lost the focus. An installed browser, and
a custom window host without `IDesktopActivityWindowHost`, report `null`.

`DesktopWindow.FocusAsync` restores a minimized window on Windows before it
activates it, as it already did on macOS and Linux.

## Window state and restore

An embedded window whose `Capabilities` include `DesktopWindowCapabilities.State`
reports its bounds, maximized and full-screen state in `DesktopWindow.State`,
and raises `DesktopWindow.StateChanged` after every move, resize, maximize,
restore and full-screen change. The event runs on the thread pool, never
concurrently; changes that arrive while a handler runs, as during a drag, are
combined into the latest state. A handler that throws is logged as event 3011,
`WindowStateHandlerFailed`. A minimized window keeps the state it had.

`State` stays readable after the window has closed, as the last state before
closing, so an application saves the placement once the window is closed and
restores it on the next start:

```csharp
var window = await surface.OpenWindowAsync(new DesktopWindowOptions
{
    Placement = settings.MainWindowPlacement, // null on the first start
});
await window.WaitForCloseAsync();
settings.MainWindowPlacement = window.State?.Placement;
```

`DesktopWindowState.Placement` holds the window's bounds when it was last
neither maximized nor full-screen, and whether it is maximized or full-screen. It is a plain
record that `System.Text.Json` serializes as is. `DesktopWindowOptions.Placement`
replaces `Width`, `Height`, `X`, `Y` and `Centered`, keeps the window on a
monitor that exists now, and opens it maximized when the placement was. When the
saved bounds are not inside one monitor's work area (the screen without the
taskbar, Dock or panels), for example because they were saved on an external
monitor that is no longer connected, the window moves to the work area it
overlaps most, or else to the nearest one, and shrinks to fit it. A window that
spanned two monitors moves onto the one that held most of it. A placement
without a position keeps the platform's position and is only shrunk. A damaged
placement never fails the open: a size of zero or less keeps `Width` and
`Height`, a lone coordinate is ignored and a size above 65535 is reduced.

A window closed full-screen opens full-screen again: `Placement.FullScreen` is
set while it is full-screen, and the window opens with the saved bounds, fitted
as above, then enters full screen on that monitor and leaves it to those bounds.
A placement saved by Runic Artifex 0.10 has no such value and opens as before. A `Kiosk`
window opens full-screen anyway and does not record it. Windows without
`DesktopWindowCapabilities.FullScreen` ignore it, and `Validate` reports it for
an installed browser.

### Coordinates

Every built-in window host measures positions right and down from the top-left
corner of the primary monitor, as Electron and Tauri do: `MoveAsync`, `X` and `Y`
of `DesktopWindowOptions`, `DesktopWindowState` and its `Placement`, and
`DesktopMonitor.Bounds` and `WorkArea`. A monitor above or left of the primary
one has negative coordinates. The units differ: physical pixels on Windows,
points on macOS and logical pixels on Linux (see the table under
[Monitors and full screen](#monitors-and-full-screen)). On macOS the primary
screen is the one with the menu bar; its work area starts below the menu bar, so
`MoveAsync(workArea.X, workArea.Y)` puts the title bar right below it.
`ResizeAsync` keeps the window's top-left corner in place there too.

Before Runic Artifex 0.12 macOS used AppKit's coordinates instead: the frame's
bottom-left corner, measured up from the bottom of the primary screen. Runic Artifex
0.12 converts placements saved that way once: `DesktopWindowPlacement.Origin` is
`DesktopCoordinateOrigin.TopLeft` in every placement a built-in host reports,
and a placement without it (`null`, as saved by 0.11) or with `BottomLeft` opens
at the same place on a Mac; the placement the window then reports is top-left.
Windows and Linux ignore `Origin`. Code that computed macOS positions itself,
for example from `NSScreen` frames, has to flip them:
`top = primaryScreenHeight - (bottom + frameHeight)`.

### Monitors and full screen

`DesktopHost.Monitors` lists the desktop's monitors and follows changes; a
ViewModel takes `IDesktopMonitors`, or `IWindowPlatformServices.Monitors`, from
`AddRaxPlatformServices`. Each `DesktopMonitor` has an opaque `Id` that stays
the same across restarts where the operating system has one (the display's
device path on Windows, its display UUID on macOS), a `DisplayName`, its
`Bounds` and `WorkArea` in the units of the table below, so a work area can be
passed to `MoveAsync` as it is, its `Scale` and whether it `IsPrimary`. The
primary monitor comes first.

```csharp
await foreach (var result in host.Monitors.WatchAsync(cancellationToken))
{
    if (result is PlatformResult<ImmutableArray<DesktopMonitor>>.Success { Value: var monitors })
        ShowMonitorPicker(monitors); // the whole list, first now and again after each change
}
```

`DesktopWindowOptions.MonitorId` opens a window centered on a monitor's work
area; a placement with a position decides instead, so a restored window opens
where it was. `DesktopWindow.MoveToMonitorAsync` moves an open window there,
and `DesktopWindowState.MonitorId` reports the monitor that holds most of it.
`DesktopWindow.SetFullScreenAsync` enters and leaves full screen; a `Kiosk`
window stays full-screen. These need `DesktopWindowCapabilities.MonitorPlacement`
and `DesktopWindowCapabilities.FullScreen`:

| Presentation | Monitors | `MonitorPlacement` | `FullScreen` |
| --- | --- | --- | --- |
| Windows WebView2 | Yes, without a window too (WPF) | Yes | Yes: the frame goes and the window covers its monitor |
| macOS WKWebView | Yes, while `DesktopEventLoop` runs | Yes; a full-screen window moves when it leaves full screen | Yes: its own full-screen space |
| Linux GTK 3 and GTK 4 (X11) | Yes; the identifier is the connector, such as `HDMI-1` | Yes | Yes, with a window manager |
| Linux GTK 3 and GTK 4 (Wayland) | Yes, without work areas or a primary monitor | No; a full-screen placement still opens on `MonitorId` | Yes |
| Installed browser | Yes (the host's) | No | No |
| Custom `IDesktopWindowHostFactory` | `IDesktopWindowHostFactory.Monitors` | When its host implements `IDesktopPlacementWindowHost` | Same |

The values use the units `MoveAsync` and `ResizeAsync` take on each platform,
so a placement belongs to the machine and operating system that saved it.
Restoring it elsewhere still opens a visible window, but not necessarily at the
same place or size.

| Presentation | Bounds | Maximized | Full-screen | Restore fitted to |
| --- | --- | --- | --- | --- |
| Windows WebView2 | Position in physical virtual-screen pixels, outer frame size in device-independent pixels at the window's monitor scale | Yes | Yes | The monitor work areas, at the target monitor's scale |
| macOS WKWebView | Points: the frame's top-left corner, title bar included, measured down from the primary screen's top, and the content size | Yes (zoomed) | Yes | The screens' visible frames (without the menu bar and Dock), title bar included |
| Linux GTK 3 (X11) | Logical pixels: the frame's top-left corner and the content size | Yes | Yes | The GDK monitor work areas |
| Linux GTK 3 (Wayland) | Content size only; the position is `null` | Yes | Yes | The largest monitor's work area, size only |
| Linux GTK 4 (X11) | Logical pixels: the visible frame's top-left corner and the content size | Yes | Yes | The monitor work areas; see [RunicArtifex.Desktop.Gtk4](../RunicArtifex.Desktop.Gtk4/README.md) |
| Linux GTK 4 (Wayland) | Content size only; the position is `null` | Yes | Yes | The largest monitor, size only |
| Installed browser | None (`State` is `null`) | No | No | Not fitted: the saved size and position open as `Width`, `Height`, `X` and `Y`; `Validate` reports the ignored maximized and full-screen state |
| Custom `IDesktopWindowHostFactory` | When its host implements `IDesktopWindowStateHost` | Host-defined | Host-defined | Host-defined, from `DesktopWindowHostOptions.Placement` |

Without a window manager, as under Xvfb, X11 has nobody to maximize a window
or to keep it inside a work area; the GTK hosts still report what GDK reports.

### Exact bounds, visible frame and minimum size

On Windows the values above mix units: the position is in physical pixels and
the size in rounded device-independent pixels, so at 150 % a window 1001 pixels
wide reports 667 and `ResizeAsync(667)` makes it 1000. They stay as they are,
and so do saved placements. For exact work, `DesktopWindowState.Bounds` reports
the frame in one native unit that round-trips, and `DesktopWindow.SetBoundsAsync`
takes it back, moving and resizing in **one** native operation, so the window is
never shown moved but not yet resized:

```csharp
DesktopWindowBounds before = window.State!.Bounds!;
// Grow by 372 device-independent pixels on the left edge; the right edge stays.
await window.SetBoundsAsync(before.Expand(DesktopWindowEdge.Left, 372));
// ... and back to exactly the same frame.
await window.SetBoundsAsync(window.State!.Bounds!.Expand(DesktopWindowEdge.Left, -372));
```

`Expand` converts a length with `Bounds.Scale` and rounds once, half away from
zero, so growing and shrinking by the same length always returns the bounds it
started from (1001 + 558 = 1559 pixels at 150 %, then 1001 again).
`DesktopWindowEdge.Start` and `End` follow a layout direction.

| Presentation | `Bounds` | One operation | `VisibleBounds` | `IsSnapped` |
| --- | --- | --- | --- | --- |
| Windows WebView2 | Physical pixels, `GetWindowRect`; `Scale` is DPI / 96 | `SetWindowPos` | `DWMWA_EXTENDED_FRAME_BOUNDS`, without the invisible resize borders | `IsWindowArranged`; where user32 lacks it, the window rectangle differs from its restored one (best effort) |
| macOS WKWebView | Points: the frame, title bar included, top-left | `setFrame:display:` | The frame | The frame fills a half or a quarter of its screen's visible frame, allowing for tiling margins (best effort: macOS has no API) |
| Linux GTK 3 (X11) | Logical pixels: frame position and content size | `gtk_window_move` and `gtk_window_resize` in one main-loop turn: one configure request | `gdk_window_get_frame_extents` (`_NET_FRAME_EXTENTS`) | `GDK_WINDOW_STATE_TILED`, or the visible frame fills a half or a quarter of its monitor's work area (best effort) |
| Linux GTK 4 (X11) | Logical pixels: visible frame position and content size | One `XMoveResizeWindow` | Position and content with `_NET_FRAME_EXTENTS` | `GDK_TOPLEVEL_STATE_TILED`, or the work-area geometry (best effort) |
| Linux GTK 3 and GTK 4 (Wayland) | Content size; no position | Size only; a position fails with `window-position-unavailable` | `null` | GDK's tiled state |
| Installed browser, WPF `RaxWebView` | `null` | Refused: `window-capability-unavailable` | `null` | `false` |
| Custom `IDesktopWindowHostFactory` | When its host implements `IDesktopBoundsWindowHost` | Host-defined | Host-defined | Host-defined |

A serve-only application has no `DesktopWindow`, and a hosted application's
guest (`rax-host/1`) asks its host to move or resize its window but cannot set
bounds; the host application's `DesktopWindow` of a hosted window can.
`SetBoundsAsync` refuses a maximized, full-screen or minimized window with
`InvalidOperationException`, and `IsSnapped` is never set for a maximized or
full-screen window. Place a window flush against another with `VisibleBounds`:

```csharp
var anchor = first.State!.VisibleBounds!;
var state = second.State!;
await second.SetBoundsAsync(state.Bounds! with
{
    X = anchor.X + anchor.Width + (state.Bounds!.X - state.VisibleBounds!.X),
    Y = anchor.Y + (state.Bounds.Y - state.VisibleBounds.Y),
});
```

`DesktopWindow.SetMinimumSizeAsync(width, height)` changes the minimum size of
an open window, in the units of `DesktopWindowOptions.MinimumWidth` and
`MinimumHeight` (device-independent pixels of the outer frame on Windows, the
content size elsewhere); zero removes it. The user cannot make the window
smaller from then on (`WM_GETMINMAXINFO`, `contentMinSize`, GTK's size request),
and a smaller window grows to it. It needs
`DesktopWindowCapabilities.MinimumSize`, as `SetBoundsAsync` and the bounds need
`DesktopWindowCapabilities.Bounds`; without them the call fails with
`window-capability-unavailable`, whose message names the capability and why the
presentation lacks it.

### Maximize, restore and placement of an open window

`DesktopWindow.MaximizeAsync` and `RestoreAsync` ask for a state and do nothing
when the window is in it already, unlike `ToggleMaximizedAsync`, whose result
depends on the state when the call reaches the window. `MaximizeAsync` leaves
full screen first and brings a minimized window back maximized. `RestoreAsync`
leaves full screen, un-maximizes and un-minimizes the window, and a window
minimized while it was maximized comes back at its normal bounds, not
maximized; `FocusAsync` keeps the platform's "back to maximized". A hidden
window stays hidden and shows in the state asked for.

`DesktopWindow.SetPlacementAsync` gives an open window a placement, as
`DesktopWindowOptions.Placement` gives a window that opens. It takes a
`DesktopWindowPlacement` in the units `State.Placement` reports, so a placement
saved there, or reported by another window, passes back as it is:

```csharp
// Show this window where the user left the other one, maximized if it was.
await window.SetPlacementAsync(other.State!.Placement);
await window.ShowAsync();
```

It sets the bounds the window restores to also while the window is maximized,
minimized, full-screen or hidden, where `SetBoundsAsync` refuses: a maximized
window stays maximized with new restored bounds (unless `Maximized` is
`false`), a minimized window stays minimized and a hidden one hidden, and each
takes the placement's state when it is next restored or shown. `X` and `Y`
`null` keep the position, and a `Width` or `Height` of zero or less keeps that
dimension. The placement is fitted to the monitors that exist now as at open,
and `State.Placement` then reports it back after that fit: `X` and `Y` exactly,
the size within one unit on Windows, where it converts with the scale of the
monitor it lands on. With a [side panel](#side-panel) open the placement is the
page's, as `State.Placement` reports it, and the window grows by the panel on
its edge. `MaximizeAsync` keeps the panel.

The calls complete when the window has been asked: macOS animates and a window
manager decides on Linux, so `StateChanged` reports the result. They need
`DesktopWindowCapabilities.Placement`; a `Kiosk` window refuses
`MaximizeAsync`, `RestoreAsync` and a placement that is not full-screen with
`InvalidOperationException`.

| Presentation | `MaximizeAsync` | `RestoreAsync` | `SetPlacementAsync` |
| --- | --- | --- | --- |
| Windows WebView2 | `SW_MAXIMIZE`, which activates the window, as the user's maximize does | `SW_SHOWNOACTIVATE` for a visible maximized window, which stays inactive; a minimized one comes back normal through `SetWindowPlacement` and is activated | One `SetWindowPlacement` with the restored rectangle; activates a window it maximizes or brings back from minimized |
| macOS WKWebView | `zoom:`; a miniaturized window is deminiaturized first | Unzooms, also a miniaturized window, which is deminiaturized | One `setFrame:display:`, then `zoom:` for a maximized placement, so a later restore returns to the frame. A sheet takes none (`window-capability-unavailable`) |
| Linux GTK 3 | `gtk_window_maximize` | Unmaximizes, and on X11 deiconifies | Unmaximize, move and resize, maximize in one main-loop turn |
| Linux GTK 4 | `gtk_window_maximize` | Unmaximizes; a minimized window comes back by presenting it | Default size, `XMoveResizeWindow` on X11, then the state |
| Wayland (GTK 3 and GTK 4) | Yes | Yes; Wayland reports no minimized window, so `FocusAsync` brings one back | Size and state; a placement with `X` and `Y` fails as a whole with `window-position-unavailable` and changes nothing |
| Installed browser, WPF `RaxWebView` | Refused: `window-capability-unavailable` | Same | Same |
| Custom `IDesktopWindowHostFactory` | When its host implements `IDesktopShowStateWindowHost` | Same | Same |

### Side panel

`DesktopWindow.OpenSidePanelAsync` shows a page of the window's surface beside
the window's page, in a strip on one edge by which the window grows. The page
keeps its size and its place on the screen: its viewport, media queries and
`position: fixed` elements do not change. It shows on Windows (WebView2), macOS
(WKWebView) and Linux (WebKitGTK, GTK 3 and GTK 4). New in 0.19 and stable since
0.22; it was experimental under `RAXDESK104` in 0.19 to 0.21.

```csharp
var result = await window.OpenSidePanelAsync(new DesktopSidePanelOptions
{
    Edge = DesktopWindowEdge.End, // the right edge of a left-to-right window
    Width = 372,                  // device-independent pixels, at least 120
    Path = "side-panel",          // relative to the page's address; "#/side-panel" for a hash router
});
if (result is DesktopSidePanelResult.Refused { Reason: var reason })
{
    // Show the content in an overlay of the page instead.
}
```

- **One step, exact bounds.** The window loads the panel's page in a hidden view
  first, then grows in one native operation (`SetWindowPos`, `setFrame:display:`,
  or one configure request on X11): on the right edge by widening, on the left
  edge by moving left and widening. The width converts once into native
  units (`DesktopWindowBounds.Expand`), so closing the panel restores exactly the
  bounds the window had, unless the user moved or resized it meanwhile; then only
  the docked edge moves back. `DesktopSidePanel.MoveToEdgeAsync` moves the window
  by the panel's width and swaps the views, and `SetWidthAsync` moves the docked
  edge, so an application can offer its own control for the width; there is no
  splitter.
- **One ViewModel tree.** The panel's page is a second connection of the window
  with a credential of its own (`IRaxConnections` lists it), so it binds
  to the same ViewModel tree as the page. It is not granted `navigation-path/1`:
  its address and history are its own. It may show hosted regions. Files dropped
  on it reach `FilesDropped` as the page's do, with `InSidePanel` set ([File
  drops](#file-drops)), `window.close()` in it closes the panel, and its title is
  not the window's. A panel page that crashes reloads once; a second crash closes
  it with `DesktopSidePanelCloseReason.Crashed`.
- **While it is open**, `State.Bounds` and `VisibleBounds` include the panel and
  `State.Placement` does not, so a restored window opens at its page's size. The
  minimum width grows by the panel's. When the user resizes, maximizes or makes the
  window full-screen, the panel keeps its width and the page takes the rest;
  closing the panel then leaves the window's frame and shrinks the bounds it
  restores to. Tab past the page's last element focuses the panel's first, and
  Shift+Tab hands focus back; UI Automation, the macOS accessibility API and
  AT-SPI list the panel before the page on the left edge and after it on the
  right. On macOS a left panel lies under the traffic lights of a custom title
  bar; its page reports its own drag regions and should leave room for the
  buttons. Give the panel's page a `<title>` and a `complementary` landmark.
- **Refusals** (`DesktopSidePanelResult.Refused`, the window unchanged):
  `Minimized` (also hidden), `FullScreen` (also kiosk), `Maximized`, `Snapped`,
  `NoRoom` (the grown visible frame would leave the monitor's work area, or the
  panel is wider than half of it; the window is never moved to make room),
  `PositionUnavailable` (the left edge on Wayland), `AlreadyOpen`, `LoadFailed`
  (the page did not load within `LoadTimeout`), `Closed` (the window, or the
  panel asked to change, closed while the request ran; one closed before the
  call throws `ObjectDisposedException`) and `Unsupported`: an installed
  browser, a custom window host or WPF's `RaxWebView`, a hosted application's
  window or region, a surface that admits several clients, and a host that
  lacks what the panel needs (a transparent GTK 3 window, for one). `DesktopWindow.CheckSidePanel(edge, width)`
  answers the same from the last reported state, synchronously, for enabling a
  command. `MoveToEdgeAsync` and `SetWidthAsync` refuse for the same reasons.

| Platform | Side panel |
| --- | --- |
| Windows (WebView2) | A second WebView2 controller from the page's environment in a child window; `WM_NCCALCSIZE` keeps the page's pixels in place when the left edge moves |
| macOS (WKWebView) | A second `WKWebView` with the page's website data store in the window's content view; one `setFrame:display:` with both views laid out in the same turn; the views are each other's next key view |
| Linux (WebKitGTK, GTK 3; GTK 4 with `RunicArtifex.Desktop.Gtk4`) | A related view of the page (same web context and web process, a user content manager of its own) beside it in an overlay. The layout changes at the first allocation with the new width, so the page keeps its width; on the left edge the window manager may show the moved frame one frame before the page follows. The window manager must grant the new bounds; one that does not gets the change after a second, and the page takes what remains. Wayland gives no positions: the right edge only, the left edge refuses with `PositionUnavailable`. The panel's page is in the page's web process, so a crash of one usually takes both: the page reloads as before, and the panel reloads once. The panel's page shares `localStorage` with the page but not `sessionStorage`, and asks for no permission (camera, microphone). Drops from outside are refused: on GTK 3 from outside the panel's view, on GTK 4 also drags inside its page. A transparent GTK 3 window refuses the panel (`Unsupported`) |
| Installed browser, custom window host, WPF `RaxWebView`, hosted window | `Unsupported`; `RunicArtifex.Desktop.Gtk4`'s window host is the exception |

The [side panel guide](../../../docs/side-panel.md) covers the panel's page, the
fallback where the window cannot grow, accessibility and each platform's known
limits; the [side panel example](../../../examples/side-panel/README.md) opens a
panel from a ViewModel.

## Menu bar and keyboard shortcuts

On macOS Desktop gives the application the menus Cocoa applications are
expected to have: the application menu (About, Hide, Quit), File with Close
(⌘W, which asks the window's close guard), Edit (Undo, Redo, Cut, Copy, Paste,
Select All), View with the page zoom items, and Window (Minimize, Zoom, Bring
All to Front). `DesktopHostOptions.MenuBar` adds the application's own menus,
whose items run commands by id. The menu types come from
[RunicArtifex.Platform](../RunicArtifex.Platform/README.md#menus), which status icon menus
use too:

```csharp
using RunicArtifex.Platform;

IReadOnlyList<DesktopMenu> MenuBar(AppText text, bool wordWrap) =>
[
    new(text.Messages.menu_settings, [new DesktopMenuItem(text.Messages.menu_settings_item, "app.settings")
        { Shortcut = DesktopShortcut.Parse("Primary+,") }]) { Role = DesktopMenuRole.Application },
    new(text.Messages.menu_file,
    [
        new DesktopMenuItem(text.Messages.menu_file_new, "file.new") { Shortcut = DesktopShortcut.Parse("Primary+N") },
        new DesktopMenuItem(text.Messages.menu_file_save, "file.save") { Shortcut = DesktopShortcut.Parse("Primary+S") },
    ]) { Role = DesktopMenuRole.File },
    new(text.Messages.menu_tools,
    [
        new DesktopMenuItem(text.Messages.menu_tools_run, "tools.run"),
        new DesktopMenuSeparator(),
        new DesktopMenuItem(text.Messages.menu_tools_wrap, "tools.wrap") { IsChecked = wordWrap },
    ]),
];

var options = new DesktopHostOptions { MenuBar = MenuBar(text) };
// Titles are user-visible: build the bar again in the new language.
manager.LocaleChanged += (_, _) => host.SetMenuBar(MenuBar(text, wordWrap));
```

`text` and `manager` are the application's Runic Artifex Translations catalog and
manager (`AppText`, `ITranslationManager`). `DesktopHost.SetMenuBar` replaces
the application's menus at run time, so the bar follows a language change
without a restart. The standard macOS menus take their titles from
`DesktopHostOptions.StandardMenuTitles` (see [Keyboard and zoom in embedded
windows](#keyboard-and-zoom-in-embedded-windows)) when the first window opens, and
from `DesktopHost.SetStandardMenuTitles` after a language change. A menu's `Role` places it: `Application` adds its items after About,
`File` fills the File menu before Close and gives it its title, `Help` goes
last, and others go between View and Window. Titles are literal text of at
most 128 characters, and command ids have 1 to 64 ASCII letters, digits, dots,
underscores or hyphens; ids starting with `rax.` are reserved. Building the
host and `SetMenuBar` throw `ArgumentException` for anything else, naming the
id and the rule.

An item runs its command on the key window's `DesktopWindow.MenuCommands`, an
`IDesktopMenuCommandTarget`, or else on `DesktopHost.MenuCommands`, also when
no window is open. The target receives the `DesktopMenuItem` and reads its
`CommandId` and `CommandParameter`, so one command can serve several items,
such as one per recent file or zoom level. AppKit asks `CanExecute` whenever it
shows a menu or matches a key, on its main thread, so keep it cheap; an item
that no target can run is disabled. An item or menu declared with
`IsEnabled = false` is disabled without asking, a disabled menu disables its
items too. An item declared with `IsChecked` is a check item whose mark
follows the target's `IsChecked(item)`, asked where `CanExecute` is: as a menu
opens (macOS, Win32, GTK 3 and 4, a desktop's global menu) and when an in-page
bar's state is built. The key window's target is asked first and the
application's next; the first non-null answer decides, also one equal to the
declaration, and the default `null` leaves the item to the declaration. Marks
therefore follow the front window without `SetMenuBar`. Items with the same `RadioGroup` in
one menu are radio items, of which one is checked (`DesktopHost.Validate`
reports `menu-radio-checked` for more); macOS shows them with the check mark.
`AccessKey` is a letter or digit that Windows and Linux underline and open with
Alt; Runic Artifex places the marker, so titles stay literal text. A target that throws
is logged as event 3014, `MenuCommandFailed`, and the item counts as not
runnable. Runic Artifex Windows bind these to ViewModel commands; see
[Menu bar commands](../RunicArtifex.Application.Views/README.md#menu-bar-commands).

`DesktopShortcut` writes shortcuts once for every platform: `Primary` is ⌘ on
macOS and Ctrl elsewhere, `Alt` is ⌥, and `Control` is ⌃ on macOS and Ctrl
elsewhere. `ToDisplayString()` shows `⇧⌘S` on macOS and `Ctrl+Shift+S`
elsewhere. An item's shortcut is its macOS key equivalent, with two rules:

- The standard menus keep their shortcuts: ⌘Z, ⇧⌘Z, ⌘X, ⌘C, ⌘V, ⌘A, ⌘Q, ⌘H,
  ⌥⌘H, ⌘W and ⌘M. An item declaring one is shown without it, and
  `DesktopHost.Validate` reports `menu-shortcut-reserved`; a second item with
  the same shortcut reports `menu-shortcut-duplicate`. Windows and Linux keep
  Ctrl+Z, Ctrl+Y, Ctrl+Shift+Z, Ctrl+X, Ctrl+C, Ctrl+V, Ctrl+A, Alt+F4 and F10
  the same way.
- The focused page sees a key first. Only when the page does not call
  `preventDefault()` on it does the menu bar answer it, as the zoom keys do.

### Where the bar is shown

`DesktopWindowOptions.MenuBarPresentation` chooses it per window:

| Presentation | Bar | Shortcuts |
| --- | --- | --- |
| `Native`, the default | macOS: the application menu bar. A window host with `DesktopWindowCapabilities.MenuBar`: natively, in the window or a global menu | Matched by the host |
| `Page` | No native bar: the page renders `DesktopHost.MenuBar` and runs items with `DesktopWindow.TryExecuteMenuItemAsync` | Matched by the host |
| `None` | No bar anywhere | Matched by the host |

`DesktopMenuBarPresentation` is closed. `DesktopWindow.MenuBarPlacement` says
where the bar is now (`None`, `Window`, `Global` or `Page`; the set is open),
and `MenuBarPlacementChanged` is raised on the thread pool when it moves, for
example when a desktop's global menu appears; a handler that throws is logged
as event 3017, `MenuBarPlacementHandlerFailed`. A page renders a bar only while
the placement is `Page`. The macOS application menu bar is shared by every
window, so there the declared menus stay for `Page` and `None` too, the
placement is `Global`, and `DesktopHost.Validate` reports
`menu-bar-page-native` as a warning. `LinuxDesktopOptions.GlobalMenu`, `true` by
default, lets a Linux window put its bar into the desktop's global menu, such
as KDE Plasma's; `false` keeps it in the window.

`TryExecuteMenuItemAsync(item)` is the bar's own command path: the item's
`IsEnabled`, the window's target, then the application's, each asked
`CanExecute` before `Execute`, on the window's UI thread where it has one. It
returns `false` when nothing ran, and works for installed browsers too, so an
application without Runic Artifex Windows can render `DesktopHost.MenuBar` in its page,
follow `DesktopHost.MenuBarChanged`, and run the chosen items. Runic Artifex Windows
(`RunicArtifex.Application.Views.Desktop`) do this for their pages: the page renders the
bar with `createMenuBarController` from `@runic-artifex/views` and its own
menubar component, and may take over the shortcut matching with
`shortcuts: "app"` while the bar is in the page
([specs/desktop/menu-bar-page.md](../../../specs/desktop/menu-bar-page.md)).

This release shows the native bar on macOS, in the Windows window, and in the
GTK 3 and GTK 4 windows or the Linux desktop's global menu (below). The macOS
window shows the declared menus in the application menu bar. The Windows (WebView2) window shows them in the
window: the menus in Windows order (File first, Help last, an `Application`
menu as a plain menu with its title), each `AccessKey` underlined, shortcuts
after the title (`Ctrl+Shift+S`, with the modifier names of the keyboard layout,
such as `Strg+Umschalt+S`, which follow a layout switch, or of `DesktopPlatformTexts`), check and radio items with their marks, and
disabled items grayed. A menu asks its items' commands whenever it opens. With
`Native` its placement is `Window`; a frameless or kiosk window has no frame for
a bar, does not report `DesktopWindowCapabilities.MenuBar` and reports `None`,
and a `Page` window reports `None` until a release brings the in-page bar. The
keyboard follows the Windows conventions after the page has seen each key: a
shortcut the page leaves alone runs its item, also one the browser would take,
such as F5; Alt or F10 alone moves to the bar; Alt and a menu's access key open
that menu. A page that calls `preventDefault()` on a key keeps it. With `Page`
or `None` the shortcuts still run, and Alt alone does not put the window into
system-menu mode. Windows menus stay light when Windows uses dark mode (D036.5).

An installed browser and a window host without
`DesktopWindowCapabilities.MenuBar` make `DesktopHost.Validate` report
`menu-bar-unsupported` for a declared bar with `Native`, and `Page` or `None`
avoid it. Windows and Linux bars have no standard Edit, View or Window menus and
no translated standard titles: the application declares the menus it wants, and
its own Ctrl+Z, Ctrl+C or Alt+F4 items stay the focused control's and the
window's. A window host shows the bar by implementing `IDesktopMenuWindowHost`:
Desktop calls `SetMenuBarAsync` after the window opens and after every
`SetMenuBar`, passes `DesktopWindowHostOptions.MenuBarPresentation`, and sets
`MenuCommands` to the command path above. A failed `SetMenuBarAsync` is
reported as the window's `menu-bar-failed` diagnostic (event 3010).

### Linux: GTK 3 and GTK 4

A GTK 3 or GTK 4 window with the `Native` presentation shows the bar in the
window, above the page: a `GtkMenuBar` (GTK 3) or a `GtkPopoverMenuBar` built
from a `GMenu` (GTK 4), with `MenuBarPlacement` `Window`. Frameless and kiosk
windows show no bar in the window (placement `None`); `Page` reports `Page`.
File comes first and Help last, the other menus, including an `Application`
menu shown with its title, in declaration order. `AccessKey` is underlined,
and Alt with it opens the menu as in other GTK applications; a title without
the letter gets it in parentheses, `Title (K)`, and a literal `_` stays one.
An item shows its shortcut in GTK's own text (`Shift+Ctrl+S`), without
registering it with GTK: the window answers it only after the page has left the
key alone, for every presentation. Check and radio items show the declared
state; a click runs the command, and the bar keeps showing the declaration
until `SetMenuBar` changes it. A radio group with exactly one checked item is a
GTK radio group; one with none or several checked is shown with check items
drawn as radio items. Each menu asks `CanExecute` when it opens. GTK 3 and GTK 4
also show context menus: a `GtkMenu` (GTK 3), opened with the last button or
key press on the page as its trigger event, or a `GtkPopoverMenu` (GTK 4)
pointing at the page point or the last pointer position. `LayoutDirection`
mirrors both.

### Linux: the desktop's global menu

Where the desktop shows a global menu, such as KDE Plasma's Global Menu applet
or the title bar's application menu button, a GTK 3 or GTK 4 window puts its
`Native` bar there, on X11 and on Wayland, as Qt and Chromium applications do,
and `MenuBarPlacement` is `Global`. The window exports the bar on the session bus
as `com.canonical.dbusmenu` (at `/org/runicartifex/MenuBar/<n>`). On X11 it
registers its X11 window with `com.canonical.AppMenu.Registrar` and sets the
`_KDE_NET_WM_APPMENU_SERVICE_NAME` and `_KDE_NET_WM_APPMENU_OBJECT_PATH`
properties on it. On Wayland it gives the menu's bus name and path to the
compositor through KDE's `org_kde_kwin_appmenu` protocol on the window's
surface, again when GTK 3 creates a new surface for a window shown again; GTK
has no API for this, so Runic Artifex binds the protocol on GDK's Wayland connection
itself. The global menu shows the same menus in the same order, with
access keys, shortcut text, check and radio marks, and items that follow
`CanExecute` whenever a menu opens; choosing an item runs it through the
window's command path on its GTK thread. Shortcuts stay with the window, after
the page, as with the in-window bar.

The window watches the registrar: KDE Plasma owns it only while a global menu is
shown, on X11 and on Wayland, so the bar moves into the global menu when one appears and back into the
window when it goes away, and `MenuBarPlacementChanged` reports each move (event
3015, `MenuBarPlacementChanged`, at Information). While the global menu shows the
bar, the in-window bar is hidden. A frameless window has no in-window bar but
still uses the global menu; a kiosk window uses neither. Without a registrar,
for example on GNOME, the bar stays in the window, and without a session bus it
does so silently. A Wayland window also keeps its bar when the compositor does
not offer `org_kde_kwin_appmenu` (only KWin does; GNOME, wlroots compositors
and COSMIC do not), whoever owns the registrar. When the menu cannot be exported or the registrar refuses the
window, the window reports `global-menu-failed` (a warning, logged as event
3016, `GlobalMenuFailed`) once and keeps its bar. `LinuxDesktopOptions.GlobalMenu
= false` always keeps the bar in the window; a custom window host receives it as
`DesktopWindowHostOptions.GlobalMenu`.

A Flatpak made by `dotnet rax package` includes `--talk-name=com.canonical.AppMenu.Registrar`
in its finish arguments. A hand-written manifest needs it too; without it the
registrar looks absent and the bar stays in the window. On KDE Plasma, a Flatpak without a visible registrar reports
`global-menu-permission` once (a warning, logged as event 3015). No `--own-name`
is needed: the global menu calls the application's unique bus name. On Wayland
the compositor's protocol comes through the Wayland socket (`--socket=wayland`),
which needs no further permission; the registrar permission still decides
whether the bar moves. Any program on the session
bus can choose an enabled item of the exported menu, as with status icons: menu
commands are user-level actions, and the calls are answered one at a time with
bounded id lists.

### Context menus

`DesktopWindow.ShowContextMenuAsync(items, options)` shows a native context
menu over a window with `DesktopWindowCapabilities.ContextMenu` and returns the
chosen `DesktopMenuItem`, or `null` when the user dismissed it, a later context
menu of the window replaced it, or the window closed. Cancelling the token
closes the menu. Items follow the menu rules with the status icon's limits
(four nested submenus, 256 entries); command ids may repeat, `Role` is ignored,
and shortcuts are shown as hints without being registered. `options.X` and `Y`
place it in CSS pixels of the page's viewport, the event's `clientX` and
`clientY`; without them it opens at the pointer. The page asks through an
ordinary command, such as `showRowMenu(key, x, y)` from its `contextmenu`
handler, after calling `preventDefault()`; ViewModels use
`IWindowPlatformServices.ShowContextMenuAsync`. The macOS window shows an
AppKit menu over the web view, GTK 3 and GTK 4 the menus above, and the
Windows window a Win32 menu (`TrackPopupMenuEx`), mirrored for a right-to-left
window; the web view keeps its own context menu where the page does not handle
`contextmenu`.

Global shortcuts, which work while another application has the focus, are the
application's `IDesktopGlobalShortcuts` from RunicArtifex.Platform
(`DesktopPlatformServices.CreateGlobalShortcuts()` or `AddRaxPlatformServices()`):
`RegisterHotKey` on Windows, Carbon hot keys on macOS, which run in the Desktop
event loop with or without a window, and the desktop's GlobalShortcuts portal on
Linux, where the user assigns the keys in the desktop's settings. See
[Global shortcuts](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Platform/README.md#global-shortcuts).

## File drops

An embedded window whose `Capabilities` include `DesktopWindowCapabilities.FileDrop`
raises `DesktopWindow.FilesDropped` once for each drop of files onto it, on the
thread pool and in drop order, with the absolute local paths in
`DesktopFileDropEventArgs.Paths`. A handler that throws is logged as event 3012,
`FileDropHandlerFailed`. Runic Artifex Windows receive drops through
`IRaxFileDropTarget` on their root ViewModel (see
[Receiving dropped files](../RunicArtifex.Application.Views/README.md#receiving-dropped-files)).

The paths always come from the native side, never from the page. The page
still receives its own `dragenter`, `dragover` and `drop` events to highlight a
drop target, and dropping a file never navigates the window to it: Runic Artifex's own
script accepts every file drag at the window, before the page's handlers run.
`DesktopFileDropEventArgs.Target` is the `data-rax-drop-target` attribute of
the nearest element under the drop that has one. The page reports it, so treat
it as an untrusted routing label, never as a path and never for an access
decision.

A drop onto the window's side panel (`OpenSidePanelAsync`) raises the same
event under the same rules, with `DesktopFileDropEventArgs.InSidePanel` set and
the panel page's label in `Target`. The window sets `InSidePanel` from the view
that received the drop, so it can be trusted. Drops of the page and the panel
share one queue, in drop order.

`DesktopFileDropEventArgs.Effect` says what the drop performed: `Copy` (the
default), `Move` or `Link`, as the drag source, the user's modifier keys and the
page agreed. A page marks where a drop copies, moves, links or is refused with
`data-rax-drop-effect="copy|move|link|none"` on an element or an ancestor:
Runic Artifex's capture-phase listener sets that `dropEffect` during a file drag, so the
cursor shows it, and `none` refuses the drop there without navigating. Unmarked
pages keep the drag source's own effects, and the page's handlers, which run
after Runic Artifex's, may still change `dropEffect`. On WebView2 the page reports the
effect with its drop, so it is as untrusted as `Target`; macOS and GTK 3 report
the operation WebKit negotiated with the drag source. GTK 4 sees only the actions
the source offers: when it offers several, the page's reported effect picks one of
them, and `Copy` is the fallback.

Files that have no local path, such as a macOS Mail attachment or a Photos
picture (file promises), arrive in `DesktopFileDropEventArgs.PromisedFiles` as
`IReadFileLease`s: Runic Artifex receives each into a private staging directory, and
reading it once or disposing it deletes the copy. `Paths` may then be empty.
Dispose every lease when done; the Views binding disposes the ones a handler did
not open. Dragged text and links stay with the page, which reads them from its
own `drop` event (`DataTransfer.getData`); they raise no event.

Drops into a frame of the presented origin are delivered like drops onto the
top-level document, with the label and effect from inside the frame; a frame of
another origin never delivers a drop, and a drop there navigates nothing. The
one exception is the frame of an attached hosted region (`region/1` of the
[Runic Artifex host protocol](../../../specs/desktop/host-protocol.md#features-in-a-region)):
a drop there goes to the guest whose page the frame shows, as `files-dropped`
under the host's policy, and never to the host's page or the window's
`FileDropped`. WebView2, WKWebView and the built-in GTK 3 window route it; a window
host of the application's own, such as RunicArtifex.Desktop.Gtk4's, delivers none from
such a frame, as from any other frame of another origin.

| Presentation | Paths from | Target label and effect | Promised files | Frames | Verified |
| --- | --- | --- | --- | --- | --- |
| Windows WebView2 | The `File` objects of the page's drop event, whose paths WebView2 hands only to the host (`postMessageWithAdditionalObjects`) | The same message | No | Frames of the presented origin, through `ICoreWebView2Frame2` | CI: OLE drags of shell files with `SendInput`, onto the page and into frames |
| macOS WKWebView | The dragging pasteboard's file URLs, in `performDragOperation:` before WebKit performs the drop | A script message from an isolated content world; the effect from the drag operation | `NSFilePromiseReceiver` | Frames whose `securityOrigin` is the presented origin | CI: the pasteboard and promise paths; the OS drag loop is not automated |
| Linux GTK 3 | The drag's `text/uri-list`, which WebKit fetches while the drag moves | A script message from an isolated script world; the effect from the action WebKit chose for the page (`gdk_drag_context_get_selected_action` at the drop) | No | Frames whose origin, reported by the isolated script in every frame, is the presented origin | CI: XDND drags under Xvfb, onto the page and into frames |
| Linux GTK 4 | The drop's `GdkFileList`, read from WebKit's own drop target through GLib emission hooks, so WebKit keeps the drop | A script message from an isolated script world; the effect from the actions the drop offers (`gdk_drop_get_actions`): the only one, or among several the page's effect (`Copy` when the page reports none of them) | No | As GTK 3 | CI: XDND drags under Xvfb, onto the page and into frames |
| WPF child web View | As WebView2 | As WebView2 | No | As WebView2 | Windows CI builds; drop delivery shares the WebView2 code |
| Installed browser, CS-WebUI | None: the page only has HTML5 `File` objects without paths | | | | |

On WebView2 the page's script runs in the same world as Runic Artifex's, so the actual
guarantee is that page code can only hand over `File` objects the user gave it,
by dropping or choosing them; it cannot name a path. On WebKit the label is
attached only to a drop the native window reported. In a Flatpak sandbox GTK
receives files through the document portal and reports `/run/user/<uid>/doc`
paths, which the application can open; a macOS App Sandbox grants access to
dropped files while the application runs. WebKitGTK reports a file drag as
`text/uri-list` until the drop, so a dragged link is held on the page too
instead of navigating it; its drop reports no paths and raises no event.

### Dragging files out

`DesktopWindow.StartDragAsync(data)` starts a native drag out of a window with
`DesktopWindowCapabilities.FileDrag` and returns the drop's effect, one of
`DesktopDragData.AllowedEffects`, or `None` when the user pressed Escape,
dropped it where nothing accepted it, or no mouse button was held when the call
reached the window. `DesktopDragData` carries existing absolute `Paths` (at most
1024), plain `Text` (at most 1 MiB) and absolute non-`file:` `Uris` (at most
1024); `Move` and `Link` need paths. Every drag source checks the same rules.

Call it while the user holds the primary button. The page cancels its own HTML5
drag and asks through an ordinary command; the application builds the data from
its own state, so the page never names a path:

```js
row.addEventListener("dragstart", event => {
  event.preventDefault();
  client.commands.dragItem(row.dataset.key);
});
```

```csharp
[RelayCommand]
private async Task DragItemAsync(string key) =>
    await _platform.StartDragAsync(new DesktopDragData { Paths = [_files[key].Path] });
```

A `Move` result means the target asked for a move: the files may already be
gone (an optimized move on Windows, a file manager on macOS or Linux), so delete
what remains. To drag content that has no file yet, write it to a file first.
ViewModels use `IWindowPlatformServices.StartDragAsync`, which reports
`platform.drag.out`.

| Presentation | Drag source | Verified |
| --- | --- | --- |
| Windows WebView2 | OLE `SHDoDragDrop` on the window thread with the shell's data object (the shell ID list) plus `CF_HDROP`, `CF_UNICODETEXT`, `UniformResourceLocatorW` and `Preferred DropEffect`; the browser process gives up its mouse capture to the drag loop, and Runic Artifex's drop source reads Escape itself because the keyboard focus stays in the web view | CI: `SendInput` press, page `dragstart`, drop on a window (files and text) and Escape, JIT and NativeAOT; win-arm64 does not run the OLE drag loop (I-077) |
| WPF child web View (`WpfPlatformServices.ForWindow`) | As WebView2, on the window's dispatcher | CI: a drag from the child web view onto a WPF window |
| macOS WKWebView | `beginDraggingSessionWithItems:event:source:` with `public.file-url`, `public.utf8-plain-text` and `public.url` items | CI: the dragging source callbacks; the OS drag loop is a manual check |
| Linux GTK 3 | `gtk_drag_begin_with_coordinates` on the web view with the last primary button press as the trigger event; GTK's URI targets (`text/uri-list`, and the FileTransfer portal's targets, which GTK 3.24.37 and later serialize itself, so a Flatpak application drags files out to the host) and text targets (`UTF8_STRING`, `text/plain;charset=utf-8`); the effect from `drag-end`, `None` after `drag-failed` | CI: XTEST press, page `dragstart`, drop on a GTK window and Escape under Xvfb; Wayland and Flatpak are manual checks |
| Linux GTK 4 | `gdk_drag_begin` on the window's surface with the default seat's pointer, ending the press sequence in the web view's gestures as `GtkDragSource` does, and a content union of a `GdkFileList` (which GDK offers as `text/uri-list` and through the FileTransfer portal) and the text (`text/plain;charset=utf-8`), or `text/uri-list` for URIs without paths; the effect from `dnd-finished`, `None` on `cancel`. On X11, GTK 4 cancels a drag only when it is dropped where nothing accepts it, not on Escape | CI: XTEST press, page `dragstart`, drop on a GTK window, a drop nowhere and a native close afterwards under Xvfb (GTK 4.14); GTK 4.12 to 4.22 under Xvfb locally; Wayland and Flatpak are manual checks |

## Calls, connection events and ordering

A page calls .NET through Runic Artifex Windows and Views (`RunicArtifex.Application.Views.Desktop`),
whose Bridge runs over the surface's internal capability transport. Each browser
connection admits one call or event at a time, but an asynchronous handler holds
that turn only until it first awaits an incomplete task, so a long command or
operation wait leaves Cancel, draft edits and other control calls available. For
one connection:

- The part of a call's handler before its first incomplete await runs one at a
  time, never overlapping another handler's synchronous part or a connection
  event.
- The rest of a handler can run concurrently with other calls and with
  connection events, including `Connected`.
- Connection events (`DesktopSurface.SubscribeConnectionEvents`) run one at a
  time, on the thread pool. Every subscription receives each
  `DesktopConnectionEvent`, in subscription order, and subscribing does not
  change how the page navigates or reloads.
- Admission is not guaranteed to follow arrival order, and replies are sent as
  handlers complete, so they can arrive out of order. The page matches each reply
  to its call.
- `Disconnected` is dispatched after every call the connection accepted has
  completed, and no call or event of that connection follows it.

Separate connections, such as several admitted clients, are independent.

`DesktopSurface.ConnectionCount` is the number of connections between their
`Connected` and `Disconnected` events, and a connection event's handler
already sees it with that event (`DesktopConnectionEvent.Surface.ConnectionCount`).
A connection whose `Connected` event was never dispatched, because it lost its
admission first, is not counted. A served surface can therefore end with its
last browser tab: on a `Disconnected` event that leaves the count at zero, wait
a moment, since a reload can disconnect before the page connects again, and
check the count again. `DesktopConnectionEventKind` is open: ignore a kind you
do not handle.

`DesktopSurface.ExecuteJavaScriptAsync(script, cancellationToken)` runs script in
a connected page and returns the value of its `return` as a string, for example
from an in-process test or to ask the page before a window closes. While several
pages are connected, which one answers is not specified. The result is never
cut: one larger than 16 MiB of UTF-8 fails with `DesktopException`
(`LimitExceeded`, code `script-result-too-large`). Bound the wait with the
token, for example from a `CancellationTokenSource` created with a delay. The
page evaluates the script with the `Function` constructor, so a
`Content-Security-Policy` without `'unsafe-eval'` refuses it and the call fails
with `InvalidOperationException`.

## Calls to unregistered capabilities

A call to a name with no registration is not invoked, replies empty, and reports
a `capability-not-admitted` error to `DiagnosticSink` that names the capability.
A page can call a capability just after its owner released it, for example a
page removed from a navigation region unmounts after the snapshot that removed
it. A name released shortly before is treated as such a late call: nothing is
invoked, no diagnostic is reported, and the reply is
`{"ok":false,"state":null,"error":{"kind":"released","message":"This View was released."}}`,
the envelope CS-WebUI sends for an unbound route.

Each window remembers released names in groups. A group is the names released
in one run with no capability registered in between, such as every route of a
View tree a navigation released, however large. The window keeps the newest 256
groups and forgets whole groups, oldest first, once they hold more than 16 384
names; the newest group is always kept. A call to a name the window has
forgotten is treated as unregistered and reports `capability-not-admitted`.

## Accessibility

The embedded window gives its page to the platform's accessibility API:
WebKitGTK to AT-SPI (Orca), WebView2 to UI Automation (Narrator, NVDA) and
WKWebView to the macOS accessibility API (VoiceOver). The window is named by the
page's `<title>` on every host. CI checks what each host exposes with
`tests/native/RunicArtifex.Desktop.AccessibilityProbe`, which reads and changes a page
through the API from its own process, as a screen reader does
(`RunicArtifex.Desktop.WebViewSmoke --accessibility` on Windows and macOS,
`RunicArtifex.Desktop.Gtk4.Smoke --accessibility gtk3|gtk4` on Linux). A screen
reader runs as well, and the probe checks what it says (`--screen-reader`):
VoiceOver on macOS, NVDA 2026.2 on Windows and Orca 46 on Linux (Ubuntu
24.04). The probe's `Expectations.cs` lists each host's known gaps:

| Page | WebKitGTK (GTK 3 and GTK 4) | WebView2 | WKWebView |
| --- | --- | --- | --- |
| `<input type="range">` | Slider with value, minimum and maximum; set through the Value interface; value-change event; Orca says "Volume horizontal slider 7", then the new value | Slider; `RangeValue`; value-change event; NVDA says "Volume slider 7", then "Volume slider 6" | Slider; `AXIncrement`; VoiceOver says "7 Volume slider", then the new value |
| `<input type="number">` | An entry: its text, no range | Spinner with value, minimum and maximum | Number field: its value; minimum and maximum read 0 |
| ARIA spin button whose value the page changes | Spin button; value-change event; Orca says "Restore points to keep 6 spin button" | Spinner; value-change event; NVDA says "Restore points to keep spin button 6 restore points" (`aria-valuetext`) | Stepper; VoiceOver says `aria-valuetext`, or a percentage of the range without it |
| Increment of an ARIA spin button by the screen reader | AT-SPI has none: Orca sends arrow keys. Setting the value through AT-SPI aborts the web process ([#396](https://github.com/Runic-Artifex/sdk/issues/396)) | `RangeValue.SetValue` is ignored: screen readers send arrow keys; after Arrow Up NVDA says "7 restore points" | `AXIncrement` reaches the page as Arrow Up |
| `<select size>` and ARIA list box (`aria-selected`) | List box; selected item; select through the Selection interface; selection event; Orca says "Fruit List with 3 items", then "Apple" | List; `Selection` patterns; selection event; NVDA says "Fruit list", then "Apple 1 of 3" | List with its selected item; VoiceOver says "Apple selected (1 of 3)" for `<select>`; the page's change of an ARIA list box is not checked |
| Focus moved by the screen reader | Focus event; Orca follows it and says the control | Focus event; NVDA follows it and says the control | VoiceOver follows it and says the control |
| Live region (`aria-live`, `role="status"`) | No event ([#318](https://github.com/Runic-Artifex/sdk/issues/318)); Orca says nothing | `LiveRegionChanged`; NVDA says it | VoiceOver says it |
| `AnnounceAsync`, polite and assertive | `Object:Announcement`; Orca says it | `LiveRegionChanged` from the Bridge's live region while the page or the window itself has the focus, else a notification event (below); NVDA says it | `AXAnnouncementRequested`; VoiceOver says it |
| Native menu bar | None | The declared menus, a Win32 menu bar that Windows exposes to screen readers | Application, Edit, View and Window menus |

Each cell is what a client of the API receives, then what the screen reader
says. Narrator is not run in CI. WebKit on macOS posts the page's notifications
to VoiceOver but not to an observer of the public accessibility API, so there
the probe checks values, selection, focus and live regions through what
VoiceOver says (`eng/ci/macos-voiceover.sh` lets the job control VoiceOver).
NVDA runs as a portable copy with the silence synthesizer and logs what it
speaks (`eng/ci/windows-nvda.ps1`); Orca speaks through a Speech Dispatcher
whose output module writes each utterance to a file. An increment of the ARIA
spin button by the screen reader is checked with VoiceOver and NVDA; Orca sends
arrow keys, which the probe does not.

With NVDA the probe changes the slider and the spin button and selects in the
list box with the keys an NVDA user presses (arrows and Home), not with UI
Automation. When WebView2 carries out a UI Automation action from another
process, such as `Invoke`, `SetFocus`, `RangeValue.SetValue` or
`SelectionItem.Select`, it activates its own window inside the application's
window. Windows deactivates and reactivates the application's window, the
focus is briefly on that window, and NVDA says the page again ("Runic
accessibility fixture document", "main landmark") and can miss the value or
selection change that the action made. Runic Artifex's window does not cause this, and
keyboard input does not do it.

On Linux, the embedded window is WebKitGTK, and a screen reader such as Orca
reads the page through WebKit's accessibility tree. It differs from Chromium,
which CS-WebUI and WebView2 use. The first two differences were seen with Orca
50 and WebKitGTK 4.1 (GTK 3), where GTK 4 was not compared; the others with
Orca 50.2 and WebKitGTK 2.54.1.

**On GTK 4, start the screen reader before the application.** With
webkitgtk-6.0 the page's web process reads which events screen readers listen
for when it starts. A screen reader turned on later reads the page but hears no
value, selection or focus change from it until the web process restarts
([#395](https://github.com/Runic-Artifex/sdk/issues/395)). GTK 3 has no
such limit.

**Lists styled with `list-style: none` are not lists.** WebKit exposes a `ul`
or `ol` without list markers as a panel, a plain group, as Safari does. Only its items
remain list items, so Orca's list navigation (L) reports "No more lists" and
does not count the items. Tailwind's base styles remove the markers from every
list, so a Tailwind page loses all its lists on Desktop. Chromium keeps
them. Give each such list an explicit `role="list"`:

```html
<ul role="list" class="divide-y">
  <li class="py-2">Restore point 12</li>
  <li class="py-2">Restore point 11</li>
</ul>
```

The role is needed wherever a list has no markers, whether Tailwind's base
styles, its `list-none` utility or a stylesheet of your own removed them. It
changes nothing in Chromium. The `rax-app` templates render no lists.

**The page is not announced when the window opens.** Orca announces only the
window title, here the page's `<title>`, and "frame". On CS-WebUI it also says
that the page finished loading, counts its landmarks and headings, and starts
reading. On Desktop the user reaches the content with Orca's browse-mode
keys, such as H for the next heading. Give the page a `<title>` that names it,
a `main` landmark and headings.

**Live regions are silent.** WebKitGTK 2.54.1 sends no AT-SPI event when the
text of a live region changes, and none when an element's accessible name or
description changes. Orca therefore says nothing
for `aria-live` (polite or assertive, with or without `aria-atomic`),
`role="status"`, `role="alert"`, a separate announcer element, or a changed
`aria-label` or `aria-description`. Chromium announces all of them, so a page
that relies on them works on CS-WebUI and WebView2 but is silent on Runic Artifex
Desktop on Linux. Announce it from the backend instead (see below), or report
it through an element whose native semantics Orca follows. A value that the
user changes, such as a count, is a spin button: Orca reads its new value while
it has focus.

```html
<span role="spinbutton" tabindex="0" aria-label="Restore points to keep"
      aria-valuenow="5" aria-valuemin="1" aria-valuemax="50"
      aria-valuetext="5 restore points">5</span>
```

Handle the arrow, Page Up, Page Down, Home and End keys on it as the WAI-ARIA
spin button pattern describes, and keep focus on it when buttons beside it
change the value. Update `aria-valuetext` with `aria-valuenow`: VoiceOver
otherwise reads the value as a percentage of the range ("14.3%" for 8 of 1 to
50). A result that appears after an action, such as an error, can
receive focus itself (`tabindex="-1"` and `focus()`), so that Orca reads it.

**Announce status messages from the backend.** `DesktopWindow.AnnounceAsync(message, priority)`
asks the screen reader to speak a message without moving focus, as a live
region would: "Saved", "3 updates found", or an error. It needs
`DesktopWindowCapabilities.Announcements`, which the embedded window reports on
every platform:

| Host | What the window does | Checked |
| --- | --- | --- |
| GTK 3 | Emits ATK's `notification` signal (ATK 2.50; `announcement`, always polite, on 2.46 to 2.48) on the window's accessible object. The AT-SPI bridge sends it as `Object:Announcement` with the politeness. | `Object:Announcement` with both politeness levels on the accessibility bus (`RunicArtifex.Desktop.Gtk4.Smoke --announcement gtk3`); Orca says both (`RunicArtifex.Desktop.AccessibilityProbe --screen-reader orca`) |
| GTK 4 | Calls `gtk_accessible_announce` (GTK 4.14 or later; an older GTK reports no `Announcements`). | As GTK 3 (`--announcement gtk4`) |
| WebView2 | While the page, or the window itself, has the keyboard focus, the page's Bridge (`webui.js`) adds the message to a visually hidden live region (`aria-live` with the priority) that it adds to the page on first use. Otherwise, or when no Bridge is connected, the window raises a UI Automation notification event from its own provider: UI Automation ignores one raised on a window without a provider. | A UI Automation client receives both (`RunicArtifex.Desktop.AccessibilityProbe`); NVDA says both (`--screen-reader nvda`); not checked with Narrator |
| WKWebView | Posts `NSAccessibilityAnnouncementRequestedNotification` for the window. | VoiceOver says both (`RunicArtifex.Desktop.AccessibilityProbe --screen-reader voiceover`) |

**Why WebView2 announces through the page.** NVDA 2026.2 receives the
window's notification event but speaks a notification only from the
application that has the focus, and while the page has the focus, that is
WebView2's browser process (`msedgewebview2.exe`), not the application. NVDA
does say a live region in the page, from any window inside the foreground
window. The window itself holds the focus after WebView2 activates it to carry
out a UI Automation action from another process, such as a press of a button,
and can keep it while the button stays NVDA's focus; the page announces then
too ([#1181](https://github.com/Runic-Artifex/sdk/issues/1181)). The Bridge's live region needs no change to
the page or its Content-Security-Policy: the host sends the message as data, and
the region is styled through the CSSOM. It is a `div` with
`data-rax-announcer`, appended to `<body>`; a page that replaces its
`<body>` gets a new one with the next message.
The WPF window around a `RaxWebView` announces the same way through
`WpfPlatformServices.ForWindow` ([RunicArtifex.Application.Views.Wpf](../RunicArtifex.Application.Views.Wpf/README.md)).

`DesktopAnnouncementPriority.Polite`, the default, waits for what the screen
reader is saying, and `Assertive` interrupts it, as `aria-live` does. A browser
cannot be asked, so an installed browser, including one opened after a
fallback, reports no `Announcements` and `AnnounceAsync` throws
`window-capability-unavailable`; keep a live region in the page for it. On
WebView2 and WKWebView a live region of the page's own reaches the screen reader too,
so send each message one way, or it is spoken twice. A custom `IDesktopWindowHost` that reports
`Announcements` implements `AnnounceAsync`. Runic Artifex Windows announce with
`DesktopPlatformServices.AnnounceAsync(window, message)` or, from a ViewModel,
`IWindowPlatformServices.AnnounceAsync(message)`
([RunicArtifex.Application.Views.Desktop](../RunicArtifex.Application.Views.Desktop/README.md)).

**A list item with only a button can crash the page.** WebKitGTK 2.54.1, both
webkit2gtk-4.1 (GTK 3) and webkitgtk-6.0 (GTK 4), aborts its web process when
Orca asks for the text attributes of a list item whose only content is a button
whose last node has no box, such as collapsed whitespace or the empty comments
that Svelte and other frameworks insert. Orca asks for them when the user
presses Tab onto such a button, so a navigation list of buttons crashes on its
first use with a screen reader:

```html
<ul role="list">
  <li><button><svg aria-hidden="true">…</svg><span>Changes</span><!----></button></li>
  <li><button> <span>History</span> </button></li>
</ul>
```

Give such list items `display: contents`, so they have no box of their own,
and their position in the list with `aria-setsize` and `aria-posinset`, which
Orca otherwise no longer counts:

```html
<ul role="list">
  <li style="display: contents" aria-setsize="2" aria-posinset="1"><button>…</button></li>
  <li style="display: contents" aria-setsize="2" aria-posinset="2"><button>…</button></li>
</ul>
```

Removing every whitespace and comment node after the button's last rendered
child also avoids the crash, but frameworks that insert comment anchors make it
fragile. A crashed web process is reported and the page reloaded; see
[Web process crashes on Linux](#web-process-crashes-on-linux).

## Right-to-left languages

Desktop sets neither `lang` nor `dir` on the page; the page sets both for
its language, for example with Translations' `localeDirection`. Its
`navigator.language` is the process locale with WebKitGTK (`C` under the C
locale), the Windows display language with WebView2 and the user's preferred
languages with WKWebView. GTK 4 mirrors its header bar for a process locale
whose script is right to left; GTK 3 does so only when its translation for the
locale is installed. An application whose UI language differs from the process
locale can set GTK 4's direction with `Gtk.Widget.SetDefaultDirection` on the
GTK thread, for example through `GLib.Functions.IdleAdd`.

Two window options opt in to more, and change nothing unless set:

- `DesktopWindowOptions.LayoutDirection = DesktopLayoutDirection.RightToLeft`
  sets the GTK window's direction, and its header bar's with GTK 4, without
  `SetDefaultDirection`; it mirrors the Windows frame, its caption buttons and system menu
  (`WS_EX_LAYOUTRTL`, [#389](https://github.com/Runic-Artifex/sdk/issues/389)).
  The WebView2 page is not mirrored: it renders and takes input as in a
  left-to-right window and sets its own `dir`. A status icon's menu mirrors with
  `DesktopStatusIconState.LayoutDirection`. macOS ignores the option: AppKit lays
  windows out for the bundle's localization.
- `DesktopWindowOptions.Language`, a BCP 47 tag such as `ar-EG`, sets WebView2's
  language and WebKitGTK's preferred languages: their built-in text,
  `navigator.language` and `Accept-Language`, also under the C locale;
  WebView2 takes the closest language it ships, such as `ar` for `ar-EG`.
  Windows sharing a `ProfilePath` must use the same language, as for
  `BrowserArguments`. WKWebView ignores it and uses the application's preferred
  languages.

```csharp
var culture = CultureInfo.CurrentUICulture;
var window = await surface.OpenWindowAsync(new DesktopWindowOptions
{
    LayoutDirection = culture.TextInfo.IsRightToLeft ? DesktopLayoutDirection.RightToLeft : DesktopLayoutDirection.LeftToRight,
    Language = culture.Name,
});
```

`DesktopWindow.SetLayoutDirectionAsync` changes the direction of an open window,
for example after a switch to or from a right-to-left language: it applies what
`LayoutDirection` applies at open, and GTK and Win32 menu bars are built again in
the new direction. `Default` returns to the platform's direction, and
`DesktopWindow.LayoutDirection` reports the current one. It requires
`DesktopWindowCapabilities.LayoutDirection`, which WebView2, WebKitGTK 4.1 and
the GTK 4 host report; WKWebView and installed browsers do not. The web view's
`Language` stays as the window opened with it: WebView2 and WebKitGTK read it
when they create the web view.

```csharp
await window.SetLayoutDirectionAsync(culture.TextInfo.IsRightToLeft
    ? DesktopLayoutDirection.RightToLeft : DesktopLayoutDirection.LeftToRight);
```

Views windows (RunicArtifex.Application.Views.Desktop) do this from the window's
locale.

The pages a window serves itself, such as Resource Not Available for a missing
file and the Access Denied pages of browser windows, take their text from
`DesktopPlatformTexts.Current` ([Runic Artifex's own text](../RunicArtifex.Platform/README.md#runic-artifexs-own-text))
and, in a Views window, `lang` and `dir` from the window locale.

`Validate` reports each option a presentation ignores. The
[right-to-left guide](https://docs.runic-artifex.eu/guides/desktop/right-to-left/)
lists every native piece per platform.

## Spell checking

Every embedded window checks spelling in the fields the HTML `spellcheck`
attribute selects: text areas, text inputs and `contenteditable` elements,
unless they or an ancestor have `spellcheck="false"`. WebView2 and WKWebView do
so on their own; on Linux, Runic Artifex turns WebKitGTK's checker on, which checks
nothing until an application does
([#662](https://github.com/Runic-Artifex/sdk/issues/662)). The languages
are the application's, because the checkers of WebKitGTK and macOS belong to the
process, not to a window:

```csharp
var options = new DesktopHostOptions { SpellCheckingLanguages = ["de-CH", "en"] };
// Later, when the open document's language changes:
await host.SetSpellCheckingLanguagesAsync(["fr-CA"]);
```

A word is correct when one of the languages accepts it; the page's `lang`
attribute chooses no dictionary on any platform. Without languages, the
checker uses the user's.

| Window host | Languages | `SpellChecking = false` |
| --- | --- | --- |
| Linux, GTK 3 and GTK 4 (WebKitGTK) | Installed hunspell dictionaries through enchant: `de-CH` selects `de_CH`, or a dictionary for `de` alone, never another region's. `en` selects the region of the user's locale when it is English (`en_GB` under `LANG=en_GB.UTF-8`), else the most common one (`en_US`), else any installed. Without languages, those of `LANGUAGE`, `LC_ALL`, `LC_MESSAGES` and `LANG`. | `spellcheck="false"` on each document's root |
| macOS, WKWebView | `NSSpellChecker`: one language selects it; several, or none, let macOS identify each paragraph's language among the user's spelling languages, because `NSSpellChecker` cannot be limited to a set | `spellcheck="false"` on each document's root |
| Windows, WebView2, and WPF `RaxWebView` | Ignored: WebView2 has no setting for its spelling languages and checks in its own language, which `DesktopWindowOptions.Language` sets; `Validate` warns with `window-option-unsupported` | `spellcheck="false"` on each document's root |
| Installed browsers | Their own settings | Ignored; `Validate` warns |

`DesktopWindowOptions.SpellChecking = false` keeps the native checker off in one
window, for an editor that draws its own spelling marks. No platform can turn
its checker off for one window, so every document in the window starts with
`spellcheck="false"` on `<html>`, which the fields inherit. An element with its
own `spellcheck="true"` is still checked, so leave the attribute off the
editor. A custom window host applies the option by running
`DesktopWindowHostOptions.DocumentStartScript`. With `RaxDesktopHost`
(`RunicArtifex.Application.Views.Desktop`), set it for every Window:

```csharp
var hostOptions = new RaxDesktopHostOptions
{
    WindowOptions = RaxDesktopHost.DefaultWindowOptions with { SpellChecking = false },
};
```

An application that brings its own checker turns the native one off, so that
the two do not both mark words, and checks the text itself in every field it
wants checked: the native checker then checks no field without its own
`spellcheck="true"`. The preview [RunicArtifex.Spelling](../RunicArtifex.Spelling/README.md)
package is such a checker: it checks each text in its own language with Hunspell
dictionaries and names dictionaries for a tag with the same code as this host
([spell checking guide](../../../docs/spelling.md)).

A language without a dictionary is not checked; the window reports
`spell-checking-dictionary-missing` to `DesktopHostOptions.DiagnosticSink` and
the logger once, as a warning. A Linux desktop may have no dictionaries at all:
install them with the distribution's packages, such as `hunspell-de-ch`, or, with
Nix, pass them to `buildRunicArtifexApplication` as `spellingDictionaries`
([Nix](https://github.com/Runic-Artifex/sdk/blob/main/nix/README.md#spell-checking)).

**Editors that rewrite their text.** WebKitGTK checks the text around an edit
as the user types, and keeps a mark on the text node it checked; it does not
check the field again later. A word whose text node the editor replaces after
the check, as ProseMirror does when an inline decoration changes around it, can
lose its mark until the word is edited again. In a test with WebKitGTK 2.54,
words typed into a plain ProseMirror editor were marked as in a text area, and a
word that a decoration wrapped as it was completed lost its mark. Keep such
decorations off the words the native checker marks, or draw the marks yourself
with `SpellChecking = false`.

## Web process crashes on Linux

WebKitGTK renders the page in a separate web process. When it crashes or
exceeds its memory limit, an embedded window on GTK 3 or GTK 4 reloads its page
and reports `web-process-terminated` to `DesktopHostOptions.DiagnosticSink` and
the logger (event 3010, `EmbeddedWindowDiagnostic`), as a warning. The page
connects again as after a reload by the user, so a Runic Artifex View shows its current
state again; what only the page held, such as text being typed, is lost. A page
that crashes it again after three reloads within a minute is not reloaded
again: the diagnostic is then an error, and the window stays blank until it is
reopened. A process the application ended itself is reported without a reload.
Look for the crash of `WebKitWebProcess` in the system journal, for example
with `coredumpctl`. A custom `IDesktopWindowHost` reports such events through
`DesktopWindowHostOptions.DiagnosticSink`.

## Keyboard and zoom in embedded windows

Embedded windows on Linux and macOS behave like a browser window for zoom, and on
Linux also for focus. Desktop checks this on the GTK 3 host and the GTK 4
provider with real key presses on X11 and Wayland, and on macOS with keyboard
events posted to the AppKit event queue. On Windows the engine's own behaviour
applies, and macOS focus is WebKit's own; neither was checked on those systems.
macOS uses Command where Linux and Windows use Ctrl, as browsers do:

| | WebKitGTK (GTK 3 and GTK 4), checked | WebView2 (Windows), expected | WKWebView (macOS) |
| --- | --- | --- | --- |
| Tab after the last control | Focuses the first control | Focuses the first control: Desktop leaves WebView2's focus handling at its default | Expected: focuses the first control, as WebKit focuses the page from its start |
| Shift+Tab before the first control | Focuses the last control | Focuses the last control | Expected: focuses the last control |
| Ctrl and + or =, Ctrl and − (Command on macOS) | Zoom in or out in steps from 30 % to 300 % | WebView2's browser zoom, left enabled | Checked: zoom in or out in the same steps, from the View menu |
| Ctrl and 0 (Command on macOS) | Resets the zoom to 100 % | WebView2's browser zoom | Checked: resets the zoom and a pinch magnification |
| Ctrl and the scroll wheel | Zooms in or out | WebView2's browser zoom | Not on macOS, as in Safari; expected: a trackpad pinch magnifies |

WebKitGTK cannot move focus from the end of a page to its start by itself: it gives
focus to the GTK window, which has nothing else to focus, and the page is left with no
focused element. Screen readers then say nothing. Desktop keeps focus in the
view and focuses the first control after Tab (or the last after Shift+Tab), as a
browser would:

- It follows the sequential focus order of the top document: positive `tabindex`
  values first, then document order. Open shadow roots and their slots are ordered
  in place of their host, with their own positive `tabindex` values first. Disabled,
  hidden and `inert` controls are skipped, a radio group is entered at its checked
  button, and only the controls of an open modal `dialog` take part. Closed shadow
  roots are not seen. When WebKit's own order differs, the wrap can pick a different
  first or last control than the next Tab would.
- A page that moves focus elsewhere when its first or last control gets it, as a focus
  trap does, keeps that. A page without any control keeps the focus of its document.
- Frames are a known limit. When the last control is inside an `iframe`, Tab after it
  leaves the page with no focused element once, as before, and the next Tab starts
  at the first control again. A frame's controls are also never the target of a wrap.
- The page sees its window lose and regain focus (`blur` and `focus` on `window`)
  each time focus wraps: WebKit clears the focus before Desktop can move it.

On Linux the zoom steps are 30, 50, 67, 80, 90, 100, 110, 120, 133, 150, 170, 200,
240 and 300 %. Keyboard layouts on which the 0 key types another character without
Shift, such as French AZERTY or Czech, reset the zoom with Ctrl and that key, as
browsers do. The page receives every key and wheel event first, and only events from
the user act:

- A page that handles Ctrl and +, − or 0 itself calls `preventDefault()` on its
  `keydown` event; the window then does not zoom. A key the page leaves alone zooms,
  also while a text field has focus.
- A page that handles Ctrl and the wheel itself calls `preventDefault()` on its
  `wheel` event, from a listener registered with `{ passive: false }`; the window
  then neither zooms nor scrolls. A wheel the page leaves alone zooms without
  scrolling.
- A page that cancels Tab, such as a dialog that keeps focus inside itself, keeps
  focus where it put it.

There is no option to turn zoom off or to set the initial zoom: a page that must not
zoom cancels these events, which works with WebView2 too. GNOME's large text setting
applies as well.

WKWebView offers page zoom but no zoom keys: Safari zooms from its View menu. When
the first window opens, the macOS host adds Zoom In (Command and + or =), Zoom Out
(Command and −) and Actual Size (Command and 0), in the Linux steps, to the View
menu of the application's main menu, which it finds by its full-screen or sidebar
items and otherwise creates. The web view has keyboard focus when the window opens,
so WKWebView hands each Command key to the page first, and the menu acts only on a
key whose `keydown` the page did not cancel with `preventDefault()`, also while a
text field has focus. A main menu that already has Command and = or + keeps its own
items, and a main menu the application sets later replaces these. A trackpad pinch magnifies the page, as in Safari, and Actual Size
undoes it too. Control and these keys do nothing on macOS.

The macOS host also gives the application the standard menus, unless it supplies
its own main menu (one with key equivalents) before the first window opens. It
completes AppKit's empty default menu instead of adding a second one:

- the application menu: About, Hide (Command and H), Hide Others (Option,
  Command and H), Show All and Quit (Command and Q). Quit takes the one quit path
  of [Quitting, reopening and the Dock menu on macOS](#quitting-reopening-and-the-dock-menu-on-macos):
  `ConfirmQuitAsync`, then each close guard, then `ShutdownRequested`; the
  application ends when its code returns;
- Edit: Undo, Redo, Cut, Copy, Paste and Select All with their usual Command keys.
  They send AppKit's standard actions to the focused web view, so text fields copy
  and paste as in Safari;
- Window: Minimize (Command and M), Zoom and Bring All to Front.

The titles are English unless `DesktopHostOptions.StandardMenuTitles` supplies
them. Take them from the application's own translations, such as its Runic Artifex
Translations catalog, for the user's language when the host starts, or from the
optional [RunicArtifex.Application.Views.Translations](../RunicArtifex.Application.Views.Translations/README.md#standard-macos-menus)
package, which has them in English and German.
`DesktopHost.SetStandardMenuTitles(titles)` replaces them while the application
runs, for example after a language switch, together with `SetMenuBar`; `null`
returns to English.
`{0}` in About, Hide and Quit is the application's name, and a translation can
move or drop it. Every title has 1 to 256 characters; an invalid one fails
building the host, and `Validate` reports it as `menu-title-invalid`:

```csharp
var host = await DesktopHost.StartAsync(new DesktopHostOptions
{
    StandardMenuTitles = new DesktopStandardMenuTitles
    {
        About = text.MenuAbout,       // "Über {0}"
        Quit = text.MenuQuit,         // "{0} beenden"
        Edit = text.MenuEdit,         // "Bearbeiten"
        Copy = text.MenuCopy,         // "Kopieren"
        // … every title the catalog has; the rest stay English.
    },
});
```

```csharp
host.SetStandardMenuTitles(new DesktopStandardMenuTitles { Edit = text.MenuEdit, Quit = text.MenuQuit });
host.SetMenuBar(BuildMenus(text));
```

Menus keep being found by their identifiers and actions, not their titles, so a
declared File menu still takes the place of the standard one, and a later
`SetStandardMenuTitles` retitles the menus Runic Artifex added. An application's own
main menu keeps its titles; only the zoom items Runic Artifex adds to it change. CI checks Command and A, C and V between two text
fields, and Command and Q through a close guard, on the macOS runner. On macOS, Tab reaches
buttons and links only with Keyboard Navigation turned on in the system settings,
as in Safari.

## Custom window hosts

A window host puts a surface's page into a native window. Desktop brings
its own for WebView2, WKWebView and WebKitGTK 4.1. `RunicArtifex.Desktop.Gtk4`
(`Gtk4WindowHostFactory`, selected by `WithGtk4()`) and the WPF control
`RaxWebView` (`CreateWindowHostFactory()`, in
[RunicArtifex.Application.Views.Wpf](../RunicArtifex.Application.Views.Wpf/README.md)) supply
theirs through the same public interface, which you can implement too: set
`DesktopHostOptions.WindowHostFactory` to your `IDesktopWindowHostFactory`. The
host then opens every `BrowserKind.Embedded` window through it. The managed
server, the transport, the session credentials, the capabilities and the window
lifecycle stay with Desktop; the host owns only the native window and its
WebView. The interface is stable since 0.10.0 (it was the experimental
`RAXDESK100` family before).

**The factory.** `IsSupported` says whether the platform runtime the host needs
is present. `Capabilities` lists the window operations its windows will support,
before one opens; an open window's own `IDesktopWindowHost.Capabilities` is
authoritative. `Validate`, `GetPresentationPreflight` and `DesktopEventLoop.Run`
call `IsSupported`, `ValidateOptions` and `GetAvailabilityDiagnostics` before any
window exists, from any thread, so keep them cheap and do not load native
libraries there: report one diagnostic per rejected option (`Error`) or ignored
option (`Warning`) from `ValidateOptions`, and every missing prerequisite from
`GetAvailabilityDiagnostics` while `IsSupported` is `false`, with codes and
remediations of your own. `Create()` returns a new, closed host for each window
that opens.

**Hosted application windows.** A window of a hosted application (the experimental
[Runic Artifex host protocol](../../../specs/desktop/host-protocol.md), `RAXDESK103`) opens with
`DesktopWindowHostOptions.EphemeralDataStore`, a key: the window's cookies, storage and caches must stay in memory,
shared only by windows of the same key. Desktop gives such a window only to a host that implements
`IDesktopEphemeralDataStoreWindowHost`, as `RunicArtifex.Desktop.Gtk4` does with an ephemeral `WebKitNetworkSession`; on any
other the window does not open (`hosted-data-store-unavailable`).

**Threading.** Desktop calls a host's members from any thread, often the
thread pool. Marshal native work to the thread that owns the window, as the GTK 4
host does through its GTK main-loop dispatcher and `RaxWebView` through the WPF
`Dispatcher`, and run it inline when the caller is already on that thread. The
events `Closed`, `StateChanged` and `FilesDropped` may be raised on the owning
thread; Desktop raises `DesktopWindow`'s own events on the thread pool. A toolkit that
must own the process main thread implements `IDesktopEventLoopWindowHostFactory`:
`DesktopEventLoop.Run` calls `PrepareEventLoop()` on the main thread and, when it
reports nothing, `RunEventLoop(application)`, which runs the application while the
toolkit's loop runs and returns its exit code. When `PrepareEventLoop()` reports
reasons, such as a missing display, the plain loop runs instead and the factory
reports `IsSupported` as `false` from then on. The GTK 4 factory works this way.
A host that implements `IDesktopNativeDispatchWindowHost` lets
`DesktopWindow.InvokeNativeAsync` and the Runic Artifex platform services (file
dialogs, clipboard) run on its window's thread: a cancelled token only withdraws
work that has not started.

**Lifetime.** `OpenAsync(url, options)` creates and shows the window, applies the
initial `DesktopWindowHostOptions` and starts navigating to `url`; it completes
when the window exists. A failed or cancelled `OpenAsync` releases what it
created. `Closed` is raised exactly once after the window has closed, whether the
user or `CloseAsync` closed it; `IsOpen` is `false` from then on, and
`NativeHandle` is zero whenever the window is not open. `CloseAsync` closes
without asking `DesktopWindowHostOptions.CloseRequested`. A host whose
`SupportsCloseConfirmation` is `true` calls `CloseRequested`, when it is set,
instead of closing on a user close request. After `Closed`, or after a failed
open, Desktop disposes the host once; `DisposeAsync` closes a window that
is still open and releases every native resource. Report the handle kind of
`NativeHandle`, such as an `HWND` or a `GtkWindow*`, in your own documentation,
or zero when the window is not top-level: `RaxWebView` is a child of a WPF
window, so it reports zero and leaves out `NativeHandle`.

**The credential rule.** Each surface has a session credential that only its own
pages may read. Return `true` from `SupportsDocumentStartScript` and add
`DesktopWindowHostOptions.DocumentStartScript` before the first navigation, so
that it runs in every frame's document before the page's scripts: the GTK 4 host
adds it as an all-frames user script at document start, and `RaxWebView`
through WebView2's `AddScriptToExecuteOnDocumentCreated`. The script checks the
origin itself, and the origins of the documents that contain the frame. The surface then keeps the credential out of the bootstrap
scripts it serves. A host that reports `false` makes the surface write the
credential into those scripts instead, which any client that can fetch them can
read; report `false` only when the WebView cannot run document-start scripts.
The script carries the credential: never log it, store it or expose it to page
content.

**The web content rule.** Apply `DesktopWindowHostOptions.WebContent` when the
WebView lets you intercept them: keep top-level navigations to the presented
URL's origin and `DesktopWindowHostOptions.AdditionalOrigins` in the window,
handle others and new-window requests as
[Links, new windows, downloads and developer tools](#links-new-windows-downloads-and-developer-tools)
describes, cancel downloads unless `AllowDownloads` is set, and enable the
developer tools only when `DevTools` is `true`.

**Capabilities and optional interfaces.** Desktop calls a window operation
(`FocusAsync`, `MinimizeAsync`, `ToggleMaximizedAsync`, `ResizeAsync`,
`MoveAsync`, `AnnounceAsync`) only when the open window's `Capabilities` include
its flag, and otherwise fails it with `window-capability-unavailable`. Report
only the flags you implement, and return a task faulted with
`NotSupportedException` from the others, as `RaxWebView` does for the window
operations WPF owns. Never throw synchronously from `BeginMoveAsync`: Runic Artifex
Desktop ignores its faulted task, but an exception ends the session's receive loop.
The optional interfaces each add one feature:

| Interface | Adds | Report |
| --- | --- | --- |
| `IDesktopNativeDispatchWindowHost` | `DesktopWindow.InvokeNativeAsync` and the platform services' owner thread | `SupportsNativeDispatch` |
| `IDesktopWindowStateHost` | `DesktopWindow.State`, `StateChanged` and restoring `DesktopWindowHostOptions.Placement` ([Window state and restore](#window-state-and-restore)) | `DesktopWindowCapabilities.State` |
| `IDesktopShowStateWindowHost` | `DesktopWindow.MaximizeAsync`, `RestoreAsync` and `SetPlacementAsync` ([Maximize, restore and placement of an open window](#maximize-restore-and-placement-of-an-open-window)) | `DesktopWindowCapabilities.Placement` |
| `IDesktopFileDropWindowHost` | `DesktopWindow.FilesDropped`, with paths from the native drop, never from the page ([File drops](#file-drops)) | `DesktopWindowCapabilities.FileDrop` |
| `IDesktopDragSourceWindowHost` | `DesktopWindow.StartDragAsync`, with data the application checked ([Dragging files out](#dragging-files-out)) | `DesktopWindowCapabilities.FileDrag` |
| `IDesktopSpellCheckingWindowHost` | `DesktopHost.SetSpellCheckingLanguagesAsync` in an open window; apply `DesktopWindowHostOptions.SpellCheckingLanguages` when opening ([Spell checking](#spell-checking)) | — |
| `IDesktopActivityWindowHost` | `DesktopWindow.Activity` and `ActivityChanged` ([Window activity](#window-activity)) | `DesktopWindowCapabilities.Activity` |
| `IDesktopColorSchemeWindowHost` | `DesktopWindow` and `DesktopHost.SetColorSchemeAsync` in an open window ([Light and dark windows](#light-and-dark-windows)) | `DesktopWindowCapabilities.ColorScheme`, and `PerWindowColorScheme` when the scheme is the window's alone |
| `IDesktopLayoutDirectionWindowHost` | `DesktopWindow.SetLayoutDirectionAsync` in an open window; apply `DesktopWindowHostOptions.LayoutDirection` when opening ([Right-to-left languages](#right-to-left-languages)) | `DesktopWindowCapabilities.LayoutDirection` |
| Any host | The owner's native handle in `DesktopWindowHostOptions.OwnerHandle` and `Modality` ([Owned and window-modal windows](#owned-and-window-modal-windows)) | `DesktopWindowCapabilities.Ownership` |
| `IDesktopEventLoopWindowHostFactory` | A toolkit loop on the process main thread | — |
| `ILinuxDesktopWindowHostFactory` | The Linux toolkit the factory loads | `Backend` |

The GTK 4 host implements the first four, `IDesktopSpellCheckingWindowHost`, `IDesktopActivityWindowHost` and
`IDesktopColorSchemeWindowHost`, and its factory the last two; `RaxWebView` implements `IDesktopFileDropWindowHost`
and `IDesktopColorSchemeWindowHost`. A host that reports
`DesktopWindowCapabilities.Announcements` implements `AnnounceAsync`
([Accessibility](#accessibility)). Report events of an open window, such as a
crashed web process, through `DesktopWindowHostOptions.DiagnosticSink`, from any
thread.

**Linux toolkits.** One process can load only one GTK version. A Linux factory
implements `ILinuxDesktopWindowHostFactory`, and `DesktopHostOptions.Linux.EmbeddedBackend`
must equal its `Backend`, or `DesktopHost.StartAsync` throws. Call
`LinuxDesktopRuntime.ClaimBackend(Backend)` before the toolkit initializes; it
throws when another toolkit already has the process. Report `IsSupported` as
`false` while `LinuxDesktopRuntime.CanUse(Backend)` is `false`, and use
`LinuxDesktopRuntime.IsLibraryAvailable` to look for native libraries without
loading them.

The [provider contract of RunicArtifex.Platform.Runtime](../RunicArtifex.Platform.Runtime/README.md#provider-contract)
describes the window owner the platform services receive for a window.

## Window icon

`DesktopWindowOptions.IconFile` sets a window's icon: an `.ico` on Windows, any
image macOS reads, and a file GTK 3 loads; GTK 4 reports it unsupported. Since
0.23 a window without it shows the application's icon on Windows and macOS: on
Windows the executable's icon resource (`ApplicationIcon`, which RunicArtifex.Platform's
build derives from the package icon when the project sets none), read from the
application's assembly when the process is `dotnet app.dll`; on macOS outside a
bundle with an icon, the package icon that the build copies beside the
executable. Inside a bundle macOS shows the bundle's icon, and on Linux GTK takes
the icon from the theme by the application ID, as before. See
[the application icon](../../../docs/packaging.md#the-application-icon).

## MSBuild properties

| Property | Default | Effect |
| --- | --- | --- |
| `RaxDesktopMinimalHost` | `false` | With `RunicArtifex.Desktop.Kestrel`, `true` builds each surface's listener from an empty ASP.NET Core builder with Kestrel core and sockets only, and NativeAOT trims the default builder path; see the [size and tuning guide](https://docs.runic-artifex.eu/guides/desktop/size-and-tuning/). Any value other than `true` or `false` fails the build with [`RAXDESK001`](https://github.com/Runic-Artifex/sdk/blob/main/docs/diagnostics.md#raxdesk001). |
| `RaxDesktopServer` | the referenced server | The presentation server: `Kestrel` (`RunicArtifex.Desktop.Kestrel`), `Native` (`RunicArtifex.Desktop.NativeServer`, the default when both are referenced) or `None` for an executable that opens no window: then a trimmed or NativeAOT build keeps neither server, also when a server package is referenced, and a window fails with `presentation-server-unavailable`. An executable without a server package fails with [`RAXDESK004`](https://github.com/Runic-Artifex/sdk/blob/main/docs/diagnostics.md#raxdesk004); another value fails with [`RAXDESK003`](https://github.com/Runic-Artifex/sdk/blob/main/docs/diagnostics.md#raxdesk003). |

## Experimental APIs

`DesktopWindowHostOptions.EphemeralDataStore` with
`IDesktopEphemeralDataStoreWindowHost` is experimental under `RAXDESK103` (hosted windows). The
former IDs are retired, so remove their suppressions: the [side panel](#side-panel) (`RAXDESK104`) and the
[close drain](#closing-after-the-work-has-drained) (`RAXDESK105`: `CloseDrainAsync`, `DesktopCloseDrainContext`,
`DesktopCloseReason`, `ShutdownDrainTimeout` and `ShutdownStarting`) graduated in 0.22.0, `RAXDESK100` (custom
window hosts) graduated in 0.10.0, and `RAXDESK101` (the low-level presentation transport) was split in 0.10.0:
`ExecuteJavaScriptAsync`, `ConnectionCount` and `SubscribeConnectionEvents`, with
`DesktopConnectionEvent` and `DesktopConnectionEventKind`, are stable, and the
rest is internal to Desktop and Runic Artifex Windows and Views. See
[Experimental APIs](https://github.com/Runic-Artifex/sdk/blob/main/docs/experimental.md#retired).

## Security notes

- **Installed browsers.** Other users of a Linux or macOS machine can read a
  browser's command line (`/proc/<pid>/cmdline`, `ps`). Since 0.10.0 the
  command line no longer names the surface: the browser opens
  `<surface>/_rax_launch/<code>`, a one-time code that binds the surface to
  that browser through its `HttpOnly`, `SameSite=Strict` client cookie and
  redirects to the page. The credential-bearing bootstrap scripts
  (`webui.js`, `rax-desktop.js`) and the Bridge WebSocket are then refused
  to every other client (`client-not-bound`), even one that presents the
  credential and a forged `Origin`. On Linux a request for the code from a
  process of another user is refused (`browser-launch-foreign-user`) without
  using the code. Where the user cannot be checked (macOS), a process that
  reads the command line can still use the code before the browser does; when
  the browser then arrives with the used code, nobody keeps the surface: its
  sessions are closed, the browser shows an error page, a window still being
  opened fails with `DesktopException` code `browser-launch-conflict`, and the
  same code is reported to `DiagnosticSink`. Open the window again to start
  over. Embedded windows are not affected: they receive the credential from a
  document-start script, and Windows does not show other users' command lines.
  This applies to surfaces with the default `RequireSessionCredential` and
  `DesktopClientAdmission.Single`; with `Multiple`, the surface address stays
  on the command line and any client that knows it can connect.
- **Generated profiles.** A window without `DesktopWindowOptions.ProfilePath`
  gets a new profile folder in the temporary folder for its WebView2 or
  installed browser (`rax-desktop-webview-*`, `rax-desktop-<browser>-*`, and
  `rax-desktop-hosted-*` for a `rax-host/1` session), which holds the
  page's cookies, storage and cache and is deleted when the window or session
  ends. Only the user can open it: on Linux and macOS it has mode 0700, and
  since 0.25 on Windows it gets its own ACL, which grants only the user and
  SYSTEM and inherits nothing from the temporary folder, so other accounts with
  rights in a shared or redirected `TEMP` cannot read or change the profile.
  Since 0.25 the first generated profile of a run also deletes the generated
  profiles that a crashed run left, once nothing in them changed for a day and no
  process uses them: an application holds its profile's marker file open and
  locked until it deletes the profile, and a run removes only a profile whose
  marker it can lock, so it never takes one in use, whichever browser uses it. A folder the application names in `ProfilePath` is never
  removed, also when it is in the temporary folder. The macOS and GTK embedded
  windows keep their data in the engine's own store and use no such folder.
- In an installed browser, a page from an `AdditionalOrigins` entry receives
  the bootstrap only when it is same-site with the surface, such as another
  port of `http://127.0.0.1`: the browser does not send the binding cookie to
  a cross-site page such as `http://localhost:5173`.
- **Framing.** Since 0.11.0 every surface response sends
  `Content-Security-Policy: frame-ancestors 'self'` followed by the surface's
  `AdditionalOrigins`, and `X-Frame-Options: SAMEORIGIN`, so a page of another
  origin cannot frame the app. In an embedded window, a frame receives the
  credential only when its own origin and the origins of all documents that
  contain it are the surface's or its `AdditionalOrigins`. A content handler
  that sets its own `Content-Security-Policy` sends it as a second header, so
  the framing policy stays in force.
- **Content-Security-Policy.** `DesktopSurfaceOptions.ContentSecurityPolicy`
  sends a policy with the HTML of the surface's directory, HTML document,
  handler and `Resources` responses, as a header of its own next to the
  framing policy: the WebView or browser enforces each header, so a page can
  do only what all of them allow. Content is served over the loopback
  listener, so WebView2, WKWebView, WebKitGTK and installed browsers all apply
  it. The document-start scripts are not subject to page policies. The Bridge
  needs only `'self'`: `webui.js` and `rax-desktop.js` are served by the
  surface, the Bridge WebSocket is a same-origin connection, and since 0.11.0
  the Views Bridge's state arrives as data that the served `webui.js` parses
  with `JSON.parse`, without evaluating script. A policy without
  `'unsafe-eval'` therefore works and blocks inline, foreign and evaluated
  scripts. `ExecuteJavaScriptAsync` evaluates its script in the page with the
  `Function` constructor; under such a policy it fails with
  `InvalidOperationException`, so allow `'unsafe-eval'` only if the
  application uses it outside tests. `'self'` matches the same-origin `ws:`
  connection in current WebView2, WKWebView, WebKitGTK, Chromium and Firefox;
  an older WebKitGTK that does not needs `connect-src 'self' ws://127.0.0.1:*`.
  A value with a line break or another control character throws
  `ArgumentException`.

  ```csharp
  await host.CreateSurfaceAsync(new DesktopSurfaceOptions
  {
      Content = new DesktopContent.Directory(webRoot),
      ContentSecurityPolicy = "default-src 'self'; script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'",
  });
  ```
- **Surfaces in an installed browser.** Surfaces that share a listener share
  an origin. In an installed browser, a page of one surface can therefore load
  another surface's bootstrap and read that surface's credential. Embedded
  windows are not affected. Give a surface that shows less-trusted content its
  own origin with `DesktopSurfaceOptions.UseIsolatedListener`.
- **Camera and microphone in an installed browser.** Since 0.11.0 a
  Chromium-based browser opened with the `MediaCapture` grant asks the user,
  naming the requesting origin, instead of accepting capture for every origin
  it opens. Without the grant, Chromium-based browsers deny permission prompts.
- **Taking over the Bridge connection (#35).** A client that holds a surface's
  session credential, and in an installed browser is the bound client, can take
  the only Bridge connection from the page after the page's own WebSocket has
  been silent for 2 seconds, a residual risk of the handshake deadline. The
  page's Bridge then reconnects and is refused until that client's connection
  ends. A wrong credential is closed at once. Who can hold the credential depends
  on the presentation:
  - In an embedded window, only documents of the surface's origin and its
    `AdditionalOrigins`, through the document-start script.
  - In an installed browser, only the launched browser, except in the cases
    above: on macOS a process that reads the browser's command line can use the
    launch code first (opening then fails visibly), a page of another surface on
    the same listener can read the credential, and with
    `DesktopClientAdmission.Multiple` any client that knows the surface address
    can connect.
  - A process running as the same user can read the application's memory, and
    with it the credential, in either presentation. Runic Artifex does not protect
    against it.

  See the [security guide](https://github.com/Runic-Artifex/sdk/blob/main/docs/security.md)
  for choosing a presentation and the admission options.
