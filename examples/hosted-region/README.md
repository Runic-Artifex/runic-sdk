# Hosted region

An installer shows a separate check tool as one step of its wizard, in its own
window ([region mode](../../docs/hosted-regions.md)). The installer's header,
step indicator and footer stay; the check tool's page fills the content area
between them. The check tool is a Runic Artifex Desktop application of its own, with its
own process and ViewModel, and it also runs on its own. Hosted applications and
regions are experimental, and so is a region's appearance override: both
projects suppress [`RAXDESK103`](../../docs/experimental.md#RAXDESK103).

| File | What it does |
| --- | --- |
| [`Check/Program.cs`](Check/Program.cs) | The guest. Its own `hosted` parameter accepts a host; without it the check opens its own window. It accepts an elevated host (`AllowElevatedHost`, see [Elevated](#elevated)). |
| [`Check/CheckViewModel.cs`](Check/CheckViewModel.cs) | Three checks, which run when the Window opens. Its close guard asks, with a message box, before a running check is given up. It does not know whether it is in a region. |
| [`Check/Frontend/src/app.ts`](Check/Frontend/src/app.ts) | The check's page. It maps its appearance onto its root with `onAppearance`, so it shows the installer's design in the region ([Design](#design)). |
| [`Check/Tests`](Check/Tests/HostedCheckTests.cs) | The check in a region without an installer: `RaxTestHost` attaches it to a region, plays the installer's departures and gives it the installer's design. |
| [`Installer/CheckPolicy.cs`](Installer/CheckPolicy.cs) | The installer's policy: `RaxHostedWindowDecision.Embed("check", options)` when `CanEmbed`, with the frame's permissions and the current design as the appearance override. |
| [`Installer/InstallerViewModel.cs`](Installer/InstallerViewModel.cs) | The wizard: Welcome, System check, Finish in a navigation region. Its check step is a departure guard that asks the check (`RaxHostedRegion.AsDepartureGuard`). It follows the region's state, title, attaches and detaches, and starts the check again after it ended. Its design menu sets the check's appearance (`SetAppearanceAsync`). |
| [`Installer/InstallerWindow.cs`](Installer/InstallerWindow.cs) | The installer's window: its close asks the current step first, as Back and Next do. |
| [`Installer/Frontend/index.html`](Installer/Frontend/index.html) | The step page: `<rax-hosted-region name="check">` with content for each state. |
| [`Installer/Program.cs`](Installer/Program.cs) | The host: GTK 3 on Linux, the page's Content-Security-Policy, the host-wide region events, `--elevated` and `--probe`. |

Run the installer. It builds the check first:

```sh
dotnet run --project examples/hosted-region/Installer -c Release
```

Choose **Next**. The installer starts the check, whose Window shows in the step
page while its three checks run; the step indicator shows the check page's title,
such as "System check (passed)". Tab moves from the installer's Back and Next
into the check's page and out again; a screen reader reads the check as part of
the installer's window. Choose **Next** or **Back** while the check runs: the
check asks, in a message box owned by the installer's window, whether to stop it.
**Keep checking** keeps the wizard on the step. Once the check allows it, its
Window closes, the check exits and the wizard moves on. **Back** from Finish
starts the check again. Closing the installer's window asks the same way.
Choose a **Design** in the header: the installer's page and the check's page
both change to it at once, as one window ([Design](#design)).

Run the check on its own, in a window of its own:

```sh
dotnet run --project examples/hosted-region/Check -c Release
```

## What each side does

- **The decision.** The installer's policy shows the check's Window in the
  region "check" (`Embed`) when the check speaks `region/1`
  (`RaxHostedWindowRequest.CanEmbed`); a check of 0.17 could not be embedded,
  and the policy refuses it. The check asks for nothing: its
  `OpenWindowAsync` completes at once, and its page loads when the region
  attaches the Window.
- **The region.** The page declares the region with `<rax-hosted-region>`
  (`defineHostedRegion()` from `@runic-artifex/views/experimental`). The
  region's layout sets its size (`sizing="fill"`): it fills the content area,
  and the check's page scrolls inside it. The check's page loads in a
  sandboxed frame from the check's own loopback origin, `[::1]` for the
  installer's page on `127.0.0.1`, so no cookie of the installer's page reaches
  the check, and neither page can read or script the other.
- **States and fallback content.** The element shows the frame while the
  region is attached, and otherwise the child whose `slot` names its state:
  `waiting` (the check is starting, or could not start, with the reason),
  `loading`, `detached` (with the reason from `InstallerViewModel.CheckNote`),
  `ended` (with a button that starts the check again) and `unsupported`.
  `slot="fallback"` covers any other. The installer's C# follows the same
  states (`RaxHostedRegion.State`, `StateChanged`) and shows the latest
  attach or detach and its reason (`Attached`, `Detached`) in the footer.
- **Departures.** Back, Next and the window's close are navigation departures
  of the wizard's step region. The check step's guard calls
  `RaxHostedRegion.AsDepartureGuard()`, which sends the check a close request:
  the check's `CanCloseAsync` decides, and the departure goes ahead only once
  the check allowed it and its Window closed. A page that removes or reloads the
  region without a decision in C# only detaches the Window, which attaches again
  when the region reappears (`ReattachOnReload`).
- **Permissions.** `CheckPolicy.RegionOptions.Permissions` is
  `DesktopPermissionGrant.None`: the frame's `allow` attribute stays empty, and
  the installer window's engine refuses the frame's camera and microphone
  requests, whatever the installer's own windows may use. `MediaCapture` would
  allow both (not on WebKitGTK, which denies them in a region and, while a
  region is attached, the host page's own requests too).
- **Focus.** `FocusOnAttach` moves the keyboard focus into the check when it
  attaches, but only while the installer's page holds no focus; the check never
  takes the focus from the installer's controls. Clipboard and launches count as
  the user's only after the user moved the focus into the region.
- **Dialogs.** The check's message box shows as the installer's, owned by the
  installer's window. While the region is detached, the check's dialogs report
  `OwnerUnavailable`.
- **The page's policy.** The installer sends a Content-Security-Policy with
  `frame-src http:`. The check's frame comes from `[::1]` on a port that
  changes with each run, and a CSP host source cannot name an IPv6 address; a
  policy without a `frame-src` that admits it (or a `default-src` that does)
  blocks the frame, and the region stays `loading`. The check's own page sends
  no `frame-ancestors`: Runic Artifex sends the frame's, which names only the
  installer's page. A guest page whose policy says `frame-ancestors 'none'`
  blocks its own region.

## Design

Both applications offer the same designs: Light, Dark, High contrast and
System. High contrast is their own palette, the light design with stronger
contrast rules, which the desktop never reports. The installer's design menu
decides for both, because to the user they are one window. This is
[design and appearance](../../docs/hosted-regions.md#design-and-appearance) in
the hosted regions guide.

- **The installer's page** applies the chosen design to itself
  ([`Installer/Frontend/src/app.ts`](Installer/Frontend/src/app.ts)), and for
  System its own appearance.
- **The check's window** gets the design as an appearance override
  (`InstallerViewModel.AppearanceOf`): Light and Dark set `ColorScheme`, High
  contrast sets `ColorScheme = Light` and `Contrast = More`, and System is
  `null`, no override, so the check shows the desktop's appearance. The policy
  passes the current design when the check's window opens
  (`RaxHostedRegionOptions.Appearance`), and the menu changes it with
  `RaxHostedRegion.SetAppearanceAsync`, also while the region is detached:
  the next page shows it from its first render.
- **The check's page** reads the design as its appearance, which the store
  reports over the engine's media queries, and maps it onto its root with three
  lines, once at the start and on each change (`onAppearance`). Runic Artifex sets
  nothing on the guest's root. Its CSS styles `[data-contrast="more"]`, since
  `prefers-contrast` cannot be set on a frame from outside, and its
  `color-scheme` follows the design.
- **Only the region's window.** The override applies to the check's window in
  the region. A window that it owned would open as a window of its own, in the
  desktop's appearance, as the check's other windows would. A check of 0.18
  still shows in the region, in the desktop's appearance; the installer then
  logs event 2030 once.

## Elevated

The issue this example follows (#866) is an installer that runs as
administrator and hosts a check tool that needs administrator rights too (#865).
With `--elevated` the installer starts the check with
`RaxGuestStartInfo.AllowElevatedGuest`; the check accepts it because it sets
`RaxGuestOptions.AllowElevatedHost`, and then checks itself that its parent is
the installer, elevated and the same user. In a region, the elevated check
admits connections, its frame's included, only from processes that run elevated,
such as the installer's WebView2 (event 2029 for a refused one).

On Windows, run it from an elevated terminal (**Run as administrator**):

```sh
dotnet run --project examples/hosted-region/Installer -c Release -- --elevated
```

- Without administrator rights, `--elevated` fails to start the check with
  `host-not-elevated`, which the step shows.
- An elevated installer without `--elevated` starts a check that runs elevated
  too and refuses the installer (`guest-refused`, `guest-elevated`).
- A real installer and check declare
  `<requestedExecutionLevel level="requireAdministrator" />` in their
  application manifests and are installed where only administrators can write,
  such as `Program Files`. The installer names the check by a fully qualified
  path; this example's path is its build output, which only suits trying it.
- On Linux the pair is root (`sudo`). On macOS an elevated check refuses
  regions, since Runic Artifex cannot check which process connects to it there: the
  region stays `detached` (event 2026, `refused`), and the step's fallback
  content says why.

## Checks

```sh
dotnet run --project examples/hosted-region/Check/Tests -c Release
xvfb-run -a dotnet run --project examples/hosted-region/Installer -c Release -- --probe
```

The check's tests start the built check with `RaxTestHost` and need no
display. `--probe` is CI's check on a real desktop: the installer goes to the
check step, the check's Window attaches to the region and its page reports its
title from the frame, the installer switches the design to High contrast and
the check's page reports that it applied it (the check writes the page's
appearance to standard error, which the installer logs as event 2022), the
installer detaches it and attaches it again (`DetachAsync`, `MoveToAsync`) and
the new page starts in the design, and Next leaves the step through the check's
close guard until the region ends and the check exits. CI runs the tests in the
Window and View journeys job, the probe in the native job's Linux legs (GTK 3
and WebKitGTK 4.1), and `--probe --elevated` in its Windows x64 leg, whose steps
run elevated: there installer and check run as the elevated pair in WebView2.

Not automated: a screen reader reading the check in document order. Check it by
hand with NVDA and Narrator on Windows and VoiceOver on macOS: Tab from Back
into the check's table and button, and out to Next, and listen that the frame is
announced by the check's title.

The example builds the Runic Artifex packages from source. To copy it, replace the
`ProjectReference` and `Import` lines with package references, as
[First Window](../first-window/README.md#copy-it-into-your-own-project) shows.
