# Hosted regions

From 0.18.0 a Runic Artifex host can show a guest application's Window in a **region** of one of its own pages instead of in
a native window of its own: an installer that shows a separate check tool as one step of its wizard, or a dashboard
that shows small widgets of other processes. This guide covers both ways a region shows a guest:

- **[Region mode](#region-mode)** (frame mode, `region/1`): the guest's page loads in a sandboxed, cross-origin frame
  from the guest's own loopback origin. Host page and guest page cannot read or script each other. Use it by default.
- **[Component mode](#component-mode)** (trusted component mode, `region-component/1`): the guest's Views render as a
  custom element in the host page's own document, with its theme and layout. Host page and guest code share one
  JavaScript realm. Use it only for applications of the same vendor.

Hosted applications are experimental: suppress [`RAXDESK103`](experimental.md#RAXDESK103). The npm element is in
`@runic-artifex/views/experimental`. Read [hosted applications](../packages/dotnet/RunicArtifex.Application.Views.Desktop/README.md#hosted-applications)
first: starting guests, policies and window mode work as there. The reference is the host protocol's
[Regions](../specs/desktop/host-protocol.md#regions-region1) and
[Component mode](../specs/desktop/host-protocol.md#component-mode-region-component1) sections and the Views protocol's
[hosted regions](../specs/application/README.md#hosted-regions). Two runnable examples go with it:

- [Hosted region](../examples/hosted-region/README.md): an installer whose wizard shows a check tool's Window in a
  region, with departure guards, fallback content per state, permissions, a design menu that both show
  ([design and appearance](#design-and-appearance)) and an elevated variant.
- [Hosted components](../examples/hosted-components/README.md): a dashboard that shows two widget processes as
  components, with the page's Content-Security-Policy and the Vite `component` build target.

## Region mode

### The guest

A Runic Artifex guest of 0.18 or later implements `region/1`; it needs no code of its own to be shown in a region. Its Window's
`OpenWindowAsync` completes as soon as the host decided, and its page loads when the host attaches the Window to a
region. What the guest should know:

- **Its page is its built content.** A frame shows only content that the guest's surface serves itself: a guest whose
  Window shows a development server's address (`dotnet rax dev`) cannot be attached (event 2026). Develop the guest
  on its own, or in window mode, and attach its build.
- **No `frame-ancestors` of its own.** Runic Artifex sends the frame's `frame-ancestors`, which names exactly the host page's
  origin. A guest whose own Content-Security-Policy says `frame-ancestors 'none'` blocks its own region.
- **Storage is session-scoped.** A region's `localStorage` and IndexedDB live in the host's web view profile or the
  user's browser, partitioned under the host page's site; window mode's data store per session does not apply.
- **Title and height.** The page's `document.title` names the frame (its accessible name) and reaches the host as
  `RaxHostedRegion.Title`. With `sizing="content-height"` the page's content height becomes the region's height.
- **Presentation requests** that do not apply in a region (maximize, move, minimize, visibility, full screen, colour
  scheme, the represented file) report `BackendUnavailable`; a menu bar is not shown. Dialogs, context menus,
  monitors and announcements are the host window's.
- **Tests.** `RaxTestHost` plays a region host: `RaxTestHostOptions.EmbedWindow` chooses the windows, and
  `AttachRegionAsync(embedder)` returns the one-time frame address to load in a test page
  ([testing](../packages/dotnet/RunicArtifex.Application.Testing/README.md#a-hosted-application)). The hosted region
  example's [check tests](../examples/hosted-region/Check/Tests/HostedCheckTests.cs) attach a region and play the
  host's departures without a browser.

### The host

The host's policy decides per window, at its open, whether it shows in a window or a region. The host follows the
regions its pages declare unless the application sets the MSBuild property `RaxDesktopRegionHost` to `false`
([MSBuild](msbuild.md#runicartifexapplicationviewsdesktop)), which an application without regions can do so that a trimmed or
NativeAOT build leaves the region host out:

```csharp
#pragma warning disable RAXDESK103 // Hosted application windows are experimental.
public ValueTask<RaxHostedWindowDecision> OpenWindowAsync(RaxHostedWindowRequest request, CancellationToken cancellationToken) =>
    ValueTask.FromResult(request.Owner is null && request.CanEmbed
        ? RaxHostedWindowDecision.Embed("check", new RaxHostedRegionOptions { Permissions = DesktopPermissionGrant.None })
        : RaxHostedWindowDecision.Refuse("The installer shows the check only in its step page."));
```

`CanEmbed` is `false` for a guest of 0.17, which cannot be shown in a region. The page declares the region:

```html
<rax-hosted-region name="check">
  <p slot="waiting">Starting the system check…</p>
  <p slot="stalled">The system check is taking longer than usual…</p>
  <p slot="failed">The system check could not start. <button type="button" id="check-retry">Try again</button></p>
  <p slot="detached">The system check is not shown right now.</p>
  <p slot="ended">The system check has ended.</p>
  <p slot="fallback">The system check is not shown.</p>
</rax-hosted-region>
<script type="module">
  import { defineHostedRegion } from "@runic-artifex/views/experimental";
  defineHostedRegion();
</script>
```

React, Vue, Svelte and Angular wrap it as `RaxHostedRegion` in their `./experimental` entries ([frameworks](#frameworks)).

- **States and fallback content.** The element is `waiting` until a window is attached, `loading` while the guest's
  page loads, `attached` once it connected, `failed` when the host application gave it up, `detached`, `ended` or
  `unsupported` (no host feature, or an embedding the page does not know). A child whose `slot` names the state shows
  in that state, `slot="fallback"` in any other; `slot="stalled"` shows in place of `slot="loading"` while the region is
  stalled, and a `failed` region without `slot="failed"` shows `slot="fallback"`. Content that says why, such as the
  reason a start failed, comes from the host's ViewModel. `RaxHostedRegion.State` follows the same states in C#
  (`Waiting`, `Loading`, `Attached`, `Failed`, `Detached`, `Ended`), with `StateChanged`, `Attached`, `Detached` (with
  the reason: `removed`, `reload`, `crashed`, `host`), `FrameLoaded`, `TitleChanged`, `DocumentEditedChanged` and
  `PreferredSizeChanged`, and `IRaxHostedApplications.RegionAttached` and `RegionDetached` for every guest.
- **Loading and failure.** The element shows its fallback content over the hidden frame until the host says that the
  guest's page connected: an engine also finishes loading a frame whose navigation failed, such as while the guest
  still starts, and WebView2 and Chromium then show a grey error page. Who decides each step
  ([the protocol](../specs/application/README.md#loading-and-failure)):

  | The element | Decided by | `raxregionstatechange` detail |
  | --- | --- | --- |
  | `loading` | The host, with each new frame launch address | `{state: "loading", stalled: false, reason: null}` |
  | `loading` and `stalled` | The page: the frame loaded, and the host has not said the guest's page connected one second later | `{state: "loading", stalled: true, reason: null}` |
  | `attached` | The host: the guest's page connected | `{state: "attached", stalled: false, reason: null}` |
  | `failed` | The host application: `RaxHostedRegion.FailAsync(reason)` | `{state: "failed", stalled: false, reason}` |

  The element reflects `stalled` as an attribute and has `stalled` and `failureReason` properties. By default the host
  keeps waiting; the application picks its limits from `FrameLoads` (the frame's loads since the region started
  loading, while the guest's page had not connected), `FrameLoaded` and `LoadingTime`, gives the region up with
  `FailAsync`, and loads it again with a new frame launch address with `RetryAsync`. The failure content can offer to
  try again: `element.retry()` asks the host, which loads the region again only when it failed, at most 3 times a
  minute (event 2031 otherwise); the page never names an address. A host page built with an earlier release attaches
  the region on the frame's load, as before, and shows a failed region as `detached`; a host of an earlier release
  sends no word of the guest's page, so the element attaches on the frame's load.

  ```csharp
  #pragma warning disable RAXDESK103
  region.FrameLoaded += async (_, e) =>
  {
      // The application's own limit: two loads without a connected page. A timer of its own can bound LoadingTime too.
      if (e.Region.FrameLoads >= 2 && e.Region.State == RaxHostedRegionState.Loading)
          await e.Region.FailAsync("unreachable");
  };
  ```

  ```js
  const region = document.querySelector("rax-hosted-region");
  region.addEventListener("raxregionstatechange", event => {
    // event.detail.reason is the host's reason for failed, such as "unreachable", for the page's own text.
  });
  document.getElementById("check-retry").addEventListener("click", () => region.retry());
  ```
- <a id="frameworks"></a>**Frameworks.** Each wrapper's fallback content shows in the element's `fallback` slot, and its
  stalled and failed content in the `stalled` and `failed` slots, with the element's fallbacks: a stalled region without
  stalled content shows the fallback for `loading`, and a failed one without failed content the fallback for `failed`.

  | Wrapper | Stalled content | Failed content | Stalled, reason and retry |
  | --- | --- | --- | --- |
  | React | `stalled` | `failed`: content, or a function of the status `{stalled, failureReason, retry}` | `failed`'s status, and a `fallback` function's second argument |
  | Vue | `#stalled` slot | `#failed="{ failureReason, retry }"` slot | the `failed` and `fallback` slot props; a template ref's `state`, `stalled`, `failureReason` and `retry()` |
  | Svelte | `stalled` snippet | `failed(status)` snippet | the snippets' `status`, also `fallback(state, status)`; `retry()` on the `bind:this` instance |
  | Angular | a projected `slot="stalled"` element | a projected `slot="failed"` element | `stalled()`, `failureReason()` and `retry()` of the `raxHostedRegion` template ref |

  The state change callback or output (`onStateChange`, `@state-change`, `onstatechange`, `(stateChange)`) also carries
  `stalled` and the reason, and also comes when only those changed. The wrappers' READMEs have an example each
  ([React](../packages/web/react/README.md#hosted-regions-experimental),
  [Vue](../packages/web/vue/README.md#hosted-regions-experimental),
  [Svelte](../packages/web/svelte/README.md#hosted-regions-experimental),
  [Angular](../packages/web/angular/README.md#hosted-regions-experimental)).
- **Size.** By default (`sizing="fill"`) the page's layout sets the region's size, and the guest's page scrolls inside.
  Give a filled region a height, such as a flex item in the space between header and footer. With
  `sizing="content-height"` the guest's height applies between `RaxHostedRegionOptions.MinimumHeight` and
  `MaximumHeight`.
- **Departures.** A departure the host decides, such as a wizard's Back or Next, asks the guest first: make the step's
  navigation entry a departure guard that returns `region.AsDepartureGuard().CanDepartAsync(departure, token)`, or call
  `RequestCloseAsync`. The guard lets the departure go ahead only once the guest allowed it and its Window closed. A
  page that removes or reloads the region without a decision in C# only detaches the window; it attaches again when a
  region of the same name appears in the same host window (`ReattachOnReload`, on by default). `DetachAsync` and
  `MoveToAsync(window, name)` move it under the host's control.
- **Focus.** Tab and Shift+Tab move through the frame in document order. `present`, and
  `RaxHostedRegionOptions.FocusOnAttach`, move the focus into the region only while the host page holds none: a
  guest never takes the focus from the host's controls. The clipboard and launches count as the user's only after the
  user moved the focus into the region (Tab, Shift+Tab or a click).
- **Permissions.** `RaxHostedRegionOptions.Permissions` is the frame's `allow` attribute and decides the frame's
  camera and microphone requests: `DesktopPermissionGrant.None` for none, `MediaCapture` for both. Without it, the
  frame gets what the host's own windows would. WebKitGTK denies them in a region (see the table below).
- **The page's Content-Security-Policy.** The guest's frame comes from `[::1]` (for a page on `127.0.0.1`) on a port
  that changes with each run, and a CSP host source cannot name an IPv6 address. A host page with a policy allows
  frames with `frame-src http:` (or `child-src`, or a `default-src` that does); otherwise the frame is blocked and the
  region stays `loading`. `<rax-hosted-region>` needs no inline styles (it adopts a constructed stylesheet), so
  `style-src 'self'` is enough:

  ```text
  default-src 'self'; script-src 'self'; frame-src http:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'
  ```

- **Development.** The frame's `frame-ancestors` names the origin with which the page connected to the host, so a host
  page served by a development server is its own embedder and works as the built page does.

### Engines

The engine lays the frame out: size, scrolling, zoom and DPI follow without reports, and screen readers reach the
guest's page as part of the host's window. What Runic Artifex routes per engine:

| | WebView2 | WKWebView | WebKitGTK 4.1 (GTK 3) | WebKitGTK 6 (`RunicArtifex.Desktop.Gtk4`) |
| --- | --- | --- | --- | --- |
| Files dropped onto the frame | To the guest (`files-dropped`, `RaxHostedServiceKind.FileDrop`) | To the guest | To the guest | Discarded: its window host routes no frames |
| Camera and microphone of the frame | By `RegionOptions.Permissions` | By `RegionOptions.Permissions` | Denied; while a region is attached, the host page's own requests too | Denied |
| A shortcut the guest's page leaves unhandled | Runs the host window's menu item | Native key equivalents | Native unhandled-key path | — |
| The frame's content process ends | Detach `crashed`, attach again | Detach `crashed`; the page reloads | Detach `crashed`; the page reloads | Detach `reload` |

### Engine support for `prefers-color-scheme` in a region

With an appearance override (`RaxHostedRegionOptions.Appearance`, `SetAppearanceAsync`) that sets a colour scheme,
`<rax-hosted-region>` sets the CSS `color-scheme` of the frame to it, with the plain keyword (`dark`, not
`only dark`). CSS Color Adjustment says that the framed document then prefers that scheme, but whether its
`prefers-color-scheme` media query follows depends on the engine. The guest's page always receives the scheme in its
appearance (`appearance().colorScheme`), whatever the engine does, so style a guest's page from the appearance.

The native smoke records each engine (`RunicArtifex.Application.HostedWindows.Smoke --region-appearance`, its
`ENGINE-RECORD` lines) on a light desktop, with the frame set to dark:

| Engine | `color-scheme: dark` as the frame loads | `dark` set after the load | `only dark` set after the load |
| --- | --- | --- | --- |
| WebView2 (Windows x64 and Arm64) | Follows | Follows | Follows |
| WKWebView (macOS 26.7) | Does not follow | Does not follow | Does not follow |
| WebKitGTK 4.1 (GTK 3), 2.54 | Follows | Follows | Follows |
| WebKitGTK 6 (`RunicArtifex.Desktop.Gtk4`), 2.54 | Follows | Follows | Follows |
| WebKitGTK 4.1 (GTK 3) and 6 (`RunicArtifex.Desktop.Gtk4`), 2.52.6 (Ubuntu 24.04) | Does not follow | Does not follow | Does not follow |
| Chromium 154 (browser hosts) | Follows | Follows | Follows |

Chromium follows only while nothing emulates a colour scheme: Playwright's `colorScheme` emulation, for example,
overrides every frame. On a dark desktop, WebKitGTK 4.1 follows a frame set to `light` or `only light` in the same
way. `only dark` changes nothing on any recorded engine, so Runic Artifex keeps the plain keyword. Because WKWebView and
WebKitGTK before 2.54 don't follow, a guest's `prefers-color-scheme` in a region is best effort: style the guest's page
from its appearance. On every engine above, the appearance with the override reached the guest's page before its first
content, and even before its first animation frame.

### Browser (serve-only) hosts

A serve-only application hosts guests only in regions of its pages, which run in the user's browser
([browser hosts](../packages/dotnet/RunicArtifex.Application.Views.Desktop/README.md#browser-serve-only-hosts)):

- `RaxHostedWindowRequest.CanOpenWindow` is `false`: a decision other than `Embed` or `EmbedComponent` fails the
  guest's open with `hosted-window-refused` (event 2020).
- The guest gets no dialogs, menus or window services, and no `present`.
- The frame is always cross-site: the browser holds other local applications' cookies. Without IPv6, a page on
  `127.0.0.1` shows the region's fallback content (`cross-site-unavailable`, event 2026). A page opened through
  `localhost` gets its frame from `[::1]`, else `127.0.0.1`.
- An elevated guest refuses a browser host's page (`guest-elevated`): its window stays open and detached.

### Elevated guests

An installer that runs as administrator can host a check tool that needs administrator rights too: the host sets
`RaxGuestStartInfo.AllowElevatedGuest` and the guest `RaxGuestOptions.AllowElevatedHost`
([elevated guests](../packages/dotnet/RunicArtifex.Application.Views.Desktop/README.md#hosting-another-application)). In a
region, the elevated guest admits connections to every listener, its frame's included, only from processes that run
elevated, such as the elevated host's WebView2: an installed browser or another unelevated process is refused (event
2029). On macOS, where Runic Artifex cannot look up a connection's process, an elevated guest refuses regions and components:
`Embed` leaves the window detached (event 2026, `refused`), so show fallback content that says so, as the
[hosted region example](../examples/hosted-region/README.md#elevated) does.

## Component mode

A component is the guest's Views as a custom element in the host page's own document: it inherits the page's CSS
custom properties, takes part in its layout, and Tab, drops and accessibility need no frame. Several components share
a page. The price is trust: the guest's code runs in the host page's realm, can read and change the page and use its
Bridge, and the host page holds the guest's token
([components in a host page](security.md#components-in-a-host-page)). Both sides opt in.

### The guest

```csharp
Guest = RaxGuestOptions.FromStandardInput() with
{
    // A filter on what the host says about itself, not a security boundary.
    AllowComponentEmbedding = host => host.Name == "Contoso Dashboard",
},
```

The guest lists `region-component/1` only for a host it allows. It also needs a **component build**: the `component`
target of `@runic-artifex/vite-plugin-rax` (experimental: the `rax` of its `./experimental` entry) builds an ES
module that defines the guest's element, next to its page:

```ts
// vite.config.ts
import { rax } from "@runic-artifex/vite-plugin-rax/experimental";

export default defineConfig({
  base: "./",
  plugins: [rax({ component: { entry: "src/component.ts", name: "service-widget" } })],
});
```

```ts
// src/component.ts: the mount function. It runs inside the element's own Runic Artifex instance.
import type { RaxComponentMount } from "@runic-artifex/views/experimental";

const mount: RaxComponentMount = ({ container }) => {
  const stop = new AbortController();
  void renderWidget(container, stop.signal); // connects the generated client in the element's instance
  return () => stop.abort();
};
export default mount;
```

- **Tags.** The build names the element `<name>-<hash of the build>`, so two guests, or two builds of one guest, never
  define the same tag; the same build loaded from a second origin, such as a second process of the guest, is
  `<tag>-2`. The page takes the tag from the module's `tag` export. Tags are prefixed in every engine: scoped custom
  element registries would allow plain names, but WebKitGTK 2.54 does not implement them. The hosted components
  example's probe prints whether the engine does (`REGION FINDING`): Chromium has them, WebKitGTK 2.54 does not, and
  CI records WebView2's.
- **Document state.** A component touches no history, title, global listener, `<html lang dir>` or document
  stylesheet. Its CSS becomes constructable stylesheets in its shadow root: use `:host` rather than `:root`, and the
  page's fonts. The development server serves the page only; build the component with `vite build`.
- A guest without the build refuses a component attach (`embedding-unsupported`).
- An Angular guest builds the component with Vite and the Analog Angular plugin (`dotnet new rax-app --frontend
  angular --angular-build vite` creates such a frontend); the Angular CLI cannot build it. Its entry's default export is
  `raxComponentMount(Widget)` from `@runic-artifex/angular/experimental`: an Angular application per element, whose
  component styles are constructable stylesheets of the shadow root rather than `<style>` elements in `document.head`
  ([Angular components](../packages/web/angular/README.md#components-experimental)). The hosted components example's
  widget has an Angular frontend.

### The host

```csharp
ValueTask.FromResult(request.CanEmbedComponent
    ? RaxHostedWindowDecision.EmbedComponent("indexer")
    : RaxHostedWindowDecision.Embed("indexer"));
```

`CanEmbedComponent` is `true` only when the guest allows this host. The page's Content-Security-Policy must admit the
guest's origin: components of an embedded host come from `127.0.0.1` on a port that changes with each run.

```text
default-src 'self'; script-src 'self' http://127.0.0.1:*; connect-src 'self' ws://127.0.0.1:*; frame-src http:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'
```

That admits any local server's scripts, should the page ever run injected script: keep such a page free of untrusted
content. `frame-src http:` covers guests that the policy shows in a frame. A module that the policy blocks does not
load, and the region shows its `unsupported` content. A browser host's components come from `[::1]`, which a policy
can admit only with `http:` and `ws:`; prefer frame mode there. In a component, `RaxHostedRegion.IsComponent` is
`true`; `RegionOptions.Permissions` and `sizing="content-height"` do not apply, and the guest sends no title.

## Design and appearance

From 0.19 a host can give a region's window an **appearance override** of its own (`region-appearance/1`, part of
[`RAXDESK103`](experimental.md#RAXDESK103)). The case is an installer whose wizard step shows a check tool's
Window, where both offer the same design menu: Light, Dark, High contrast and System. "High contrast" is the
applications' own palette, not a contrast theme of the desktop, so the desktop's appearance never reports it. The
installer's menu decides for both, because to the user they are one window. The
[hosted region example](../examples/hosted-region/README.md#design) does this.

**The host** maps each design to a `RaxHostedAppearance`. Each member that is set replaces the host's desktop value
for the region window's pages, and `null` keeps it, so the desktop's text scale and accent colour still reach the guest.
"System" is no override: `null`, or `DesktopColorScheme.NoPreference`, which reads as `null`.

```csharp
#pragma warning disable RAXDESK103 // Hosted application windows are experimental.
static RaxHostedAppearance? AppearanceOf(string design) => design switch
{
    "light" => new RaxHostedAppearance { ColorScheme = DesktopColorScheme.Light },
    "dark" => new RaxHostedAppearance { ColorScheme = DesktopColorScheme.Dark },
    "high-contrast" => new RaxHostedAppearance { ColorScheme = DesktopColorScheme.Light, Contrast = DesktopContrast.More },
    _ => null, // System: the desktop's appearance.
};

// The policy passes the current design when the guest's window opens, so its page starts in it.
RaxHostedWindowDecision.Embed("check", new RaxHostedRegionOptions { Appearance = AppearanceOf(design) });

// The design menu changes it later, attached or detached.
await region.SetAppearanceAsync(AppearanceOf(design), cancellationToken);
```

**The guest's page** receives the merged appearance as its own, before its first content: `appearance()` and
`onAppearance` report the colour scheme, contrast and reduced motion that the host set over the engine's media queries.
Runic Artifex sets no attribute or colour scheme on the guest page's root, so the page maps the appearance there itself, once at
the start and on each change, and styles from that:

```ts
import { appearance, onAppearance, type Appearance } from "@runic-artifex/views";

const mapAppearance = (look: Appearance) => {
  document.documentElement.style.colorScheme = look.colorScheme ?? "";
  document.documentElement.dataset["contrast"] = look.contrast ?? "no-preference";
  document.documentElement.toggleAttribute("data-reduced-motion", look.reducedMotion === true);
};
mapAppearance(appearance());
onAppearance(mapAppearance);
```

The same page in a window of its own then follows the desktop with the same code; it needs nothing specific to regions.

What the override does and does not do:

- **Per window.** It applies to the region window's pages only, a component's included. Windows that the region window
  owns open as windows of their own, in the desktop's appearance. So do the guest's other windows, and
  `RaxGuestSession.Appearance` stays the desktop's. The host's own pages are untouched: the host page applies its
  design itself.
- **Replaced as a whole.** `SetAppearanceAsync` replaces the override; `null` removes it. It works from any thread, and
  the guest receives the latest of overrides set in quick succession. `RaxHostedRegion.Appearance` is the current one.
- **Detached is allowed.** Setting it while the region is detached is recorded for the window: the next page that an
  attach loads starts in it. `MoveToAsync` and re-attaching keep it, since it belongs to the window, not to the slot.
  `SetAppearanceAsync` returns `false` only for an ended region and for a guest without the feature.
- **Older guests.** A guest of 0.18 does not apply overrides. `RaxHostedWindowRequest.CanOverrideAppearance` and
  `RaxHostedRegion.CanSetAppearance` are `false`. An `Embed` with an `Appearance` still embeds the window, in the
  desktop's appearance, and the host logs event 2030 once for it. A policy for which the design matters decides with
  `CanOverrideAppearance`:

  ```csharp
  request.CanOverrideAppearance
      ? RaxHostedWindowDecision.Embed("check", options with { Appearance = AppearanceOf(design) })
      : RaxHostedWindowDecision.Refuse("This installer needs a check of 0.19 or later.");
  ```

- **Tests.** `RaxTestHost` plays the host: `RaxTestHostOptions.RegionAppearance` gives a region window its
  override from its open, and `SetRegionAppearanceAsync` changes it
  ([Testing](../packages/dotnet/RunicArtifex.Application.Testing/README.md#a-hosted-application)).

**CSS limits.** A host can't change a frame's media queries from outside, so the override reaches the guest's page
through its appearance store, not through CSS:

- `prefers-contrast`, `forced-colors` and `prefers-reduced-motion` can't be set on a frame. A page that styles from
  them doesn't follow the override: style from the store instead, `[data-contrast="more"]` and `[data-reduced-motion]`
  after the mapping above in place of `@media (prefers-contrast: more)` and `@media (prefers-reduced-motion: reduce)`.
- A desktop that **forces** colours, such as a Windows contrast theme, keeps forcing them in the frame, whatever the
  override says: the engine paints them, and `appearance().engine.contrast` is `"forced-colors"`.
- `<rax-hosted-region>` sets the override's colour scheme as the CSS `color-scheme` of the frame, or of a component's
  element, and clears it without one. The engine's own rendering at the frame follows it, such as its scrollbars and a
  component's form controls. Whether the frame's `prefers-color-scheme` follows it too depends on the engine:
  `prefers-color-scheme` in a region is best effort, per
  [engine support for `prefers-color-scheme` in a region](#engine-support-for-prefers-color-scheme-in-a-region). Set
  the page's `color-scheme` from its appearance, as the mapping does.
- A component lives in the host page's document, so its media queries are the host page's. Style a component from the
  store, never from `prefers-color-scheme`.

## Security notes

The [security guide](security.md) has the details: [hosted windows in a region](security.md#hosted-windows-in-a-region)
and [components in a host page](security.md#components-in-a-host-page). In short:

- A frame's page has its own origin, cross-site to the host page, and is admitted with a one-time code and a frame
  token that the host page never sees. No cookies cross, and only the host page's origin may frame it.
- The host page can show or hide the guest's page, and lay elements over it (clickjacking, T19). That is within what
  a host can do to its guests anyway; do not embed guests in host pages that render untrusted content.
- A component shares the host page's realm: embed components only of applications of your own vendor.
- Elevated guests admit only elevated peers, and refuse browser hosts and, on macOS, regions.

## Troubleshooting

The host logs these events (`RunicArtifex.Application.Views.Desktop`; the
[event table](../packages/dotnet/RunicArtifex.Application.Views/README.md) has their fields):

| Event | Meaning |
| --- | --- |
| 2026 `DesktopHostedRegionAttachFailed` | The guest refused or failed to attach its window to the region; the window stays open and detached, and the page shows its fallback. The reason says why (table below). |
| 2027 `DesktopHostedRegionSameSite` | The guest serves the frame from the host page's own loopback family, since it cannot listen on the other (no IPv6): the frame receives the host page's cookies. Embedded hosts only. |
| 2028 `DesktopHostedRegionFailed` | Region handling failed with an exception. |
| 2029 `DesktopHostedPeerRefused` | An elevated guest (of the elevated pair) refused a connection from a process that does not run elevated, or whose process it cannot look up. Logged by the guest, at most ten a minute. |
| 2030 `DesktopHostedRegionAppearanceUnavailable` | The host gave a region window an appearance override, but the guest does not apply one (0.18 or older): the window shows the desktop's appearance. Once per window. |
| 2031 `DesktopHostedRegionRetryRefused` | The host page asked for a failed region again more than 3 times within a minute; the region stays failed until the application calls `RetryAsync`. |
| 2020 `DesktopHostedWindowPolicyFailed` | Also when a browser host's policy decided a window mode (`WindowModeUnavailable`) or an `Embed` that cannot apply (`EmbedUnavailable`). |

| Reason of 2026 | Cause | Fix |
| --- | --- | --- |
| `refused` | An elevated guest on macOS, which cannot check which process connects to it; frames and components alike. | Show the guest in a window, or run the pair unelevated. The page's fallback content should say why. |
| `guest-elevated` | An elevated guest and a browser host's page. | An embedded host, run as the elevated pair. |
| `cross-site-unavailable` | The guest cannot listen on the other loopback family (IPv6 disabled), and the host does not allow the same site (browser hosts, and components of browser hosts). | Enable IPv6 loopback, or use an embedded host. |
| `embedding-unsupported` | A component attach for a guest without a component build. | Build the guest with the `component` target, or decide `Embed`. |
| `invalid-request` | The embedder is not an `http` origin on `127.0.0.1`, `[::1]` or `localhost` with a port, or the size is out of range. | Serve the host page from a loopback origin. |
| `invalid-reply` | The guest's reply was out of form. | Use matching Runic Artifex versions on both sides. |
| `failed` | Another failure, such as a guest Window that shows a development server's address. | Attach the guest's built content. |

Other symptoms:

| Symptom | Cause | Fix |
| --- | --- | --- |
| The guest's page does not change with the host's design, or only after a change. | It styles from `prefers-contrast` or `prefers-color-scheme`, which a frame cannot be given; it maps `onAppearance` without applying `appearance()` at the start; or the guest is 0.18 (event 2030). | Style from the appearance store ([design and appearance](#design-and-appearance)); update the guest. |
| The region stays `loading`. | The host page's Content-Security-Policy blocks the frame; or the guest's page sets `frame-ancestors 'none'`; or the guest's address refused the frame's connection, and its page never connected (`FrameLoads` counts such loads). | `frame-src http:`; remove the guest's `frame-ancestors`; give the region up with `FailAsync` after the application's limit, and offer to try again. |
| The frame is smaller than the region. | A `sizing="fill"` region without a height of its own, such as a block in a page without one. | Give the element a height, or make it a flex item that fills the space. |
| The region stays `waiting`. | No window was decided for it: the guest did not start, its policy refused it, two host windows declared the name (`region-ambiguous`), or `CanEmbed` was `false`. | Check the start's exception, event 2019 and the decision. |
| A component region is `unsupported`. | The page's policy does not admit `http://127.0.0.1:*` in `script-src` or `ws://127.0.0.1:*` in `connect-src`; the console names the blocked module. | Add both. |
| Drops onto the frame do nothing. | A `RunicArtifex.Desktop.Gtk4` host, or a policy that refuses `FileDrop`. | GTK 3, WebView2 or WKWebView; check `ServiceAsync`. |
| The camera does not start in the frame. | WebKitGTK, or `RegionOptions.Permissions` without `MediaCapture`. | Grant it; on Linux show the guest in a window. |
| `native-server-unavailable`, "its library 'rax_server' could not be loaded", or "implements ABI 5, but RunicArtifex.Desktop needs ABI 6". | `RunicArtifex.Desktop.NativeServer` of an older version than `RunicArtifex.Desktop`. | Use the same version of every Runic Artifex package. |

To see what the host's web view does with region frames on Windows, set `RAX_DESKTOP_REGION_TRACE=1` before starting
the host: WebView2 then writes each frame it creates, navigates (launch codes and fragments redacted) and destroys, each
process failure and each region route change to standard error as `REGION TRACE webview2: …`. It is a diagnostic aid
for reports, not an interface: its lines may change in any release.

## Still checked by hand

Automation checks that the guest's controls inside a region's frame appear in the accessibility tree (UI Automation,
the macOS accessibility API, AT-SPI). Whether a screen reader speaks them in document order is checked by hand: NVDA
and Narrator on Windows, VoiceOver on macOS. Tab from the host's control before the region into the guest's page and
out to the next host control, and listen that the frame is announced by the guest's title.

The frame's colour scheme is also checked by hand, in WebView2, WKWebView and WebKitGTK: on a light desktop, give a
region an override with `ColorScheme = DesktopColorScheme.Dark` and check that the frame's backdrop and scrollbars, and
the guest page's form controls, show dark; `SetAppearanceAsync` with `Light` shows them light again.
