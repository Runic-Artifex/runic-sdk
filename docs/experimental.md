# Experimental APIs

Some Runic Artifex APIs are marked `[Experimental]` while their shape can still change.
Each family has one diagnostic ID. The C# compiler reports every use of a marked
type or member as an error with that ID, and the message links to the entry on
this page for the release you use. Suppressing the ID is the opt-in: it says
your project accepts changes to that API before it is supported.

One .NET API family is experimental: [`RAXDESK103`](#RAXDESK103), hosted
application windows. It is listed here with its ID, API and packages. It and the
npm `./experimental` exports are the explicit exception that stays experimental
after 1.0. The side
panel (`RAXDESK104`) and the close drain (`RAXDESK105`) graduated in 0.22.0
([graduated and retired IDs](#retired)).

An ID is `RAX`, the package family's prefix and a three-digit number. A prefix
that names no other diagnostics numbers its experimental families from `001`,
such as `RAXASSETS001`. A prefix that already names compiler or build
diagnostics numbers them from `100`, so the two never share a number: the D-Bus
source generator reports `RAXDBUS001` to `RAXDBUS013`, and an experimental
D-Bus family would be `RAXDBUS100`. No D-Bus API is experimental today. The
RunicArtifex.Desktop, RunicArtifex.Desktop.Kestrel and RunicArtifex.Desktop.NativeServer build targets
report `RAXDESK001` to `RAXDESK007`, so the experimental Desktop families number from `RAXDESK100`; `RAXDESK100` to
`RAXDESK102`, `RAXDESK104` and `RAXDESK105` are retired, `RAXDESK103` is in use, so the
next is `RAXDESK106`. The Navigation
ReactiveUI build targets report `RAXNAV002`, after the retired `RAXNAV001`,
so an experimental Navigation family would be `RAXNAV100`.

## Suppressing a diagnostic

Suppress the ID for a whole project, for example in its `.csproj` or a
`Directory.Build.props` that also covers its test project. With the ID
`RAXDBUS100`, which an experimental D-Bus family would have:

```xml
<PropertyGroup>
  <NoWarn>$(NoWarn);RAXDBUS100</NoWarn>
</PropertyGroup>
```

Or suppress it where you use the API, for a file or a region of one:

```csharp
#pragma warning disable RAXDBUS100 // The API is experimental.
// The code that uses the experimental API.
#pragma warning restore RAXDBUS100
```

<a id="RAXDESK103"></a>

## RAXDESK103

Hosted application windows (0.17): one Runic Artifex Desktop application shows another
one's windows over the [Runic Artifex host protocol](../specs/desktop/host-protocol.md),
`rax-host/1`. The protocol and its API are the stated exception to the 1.0
promise: they stay experimental after 1.0 and can change in any minor release
until they graduate, together with the npm `./experimental` exports of hosted
regions and components ([npm packages](#npm-packages); D055.8, D075.4). Suppress the ID in the
guest application, the host application and their tests. Start with
[hosted applications](../packages/dotnet/RunicArtifex.Application.Views.Desktop/README.md#hosted-applications)
and the [hosted windows example](../examples/hosted-windows/README.md). Regions (0.18), a
guest's Window in a region of a host page, are part of the same family: see the
[hosted regions guide](hosted-regions.md) and the
[hosted region](../examples/hosted-region/README.md) and
[hosted components](../examples/hosted-components/README.md) examples. An
appearance override per region (0.19, sdk#917, feature `region-appearance/1`)
is part of it too: see
[design and appearance](hosted-regions.md#design-and-appearance) and the hosted
region example's [design menu](../examples/hosted-region/README.md#design).

| Package | API |
| --- | --- |
| `RunicArtifex.Application.Views` | `RaxHostedApplicationException` |
| `RunicArtifex.Application.Views.Desktop` | The guest: `RaxGuestOptions`, `RaxHostInfo`, `RaxGuestSession`, `RaxDesktopHostOptions.Guest`, `RaxDesktopHost.IsHosted` and `RaxDesktopHost.Guest` ([hosted mode](../packages/dotnet/RunicArtifex.Application.Views.Desktop/README.md#hosted-mode)). The host: `IRaxHostedApplications`, `RaxDesktopHost.HostedApplications`, `AddRaxHostedApplications`, `RaxGuestStartInfo`, `RaxHostedApplicationOptions`, `RaxHostedApplication`, `RaxHostedWindow`, `RaxGuestInfo`, `RaxHostedWindowEventArgs`, `IRaxHostedWindowPolicy` and its request and decision types ([hosting another application](../packages/dotnet/RunicArtifex.Application.Views.Desktop/README.md#hosting-another-application)). From 0.18: the elevated pair (`RaxGuestOptions.AllowElevatedHost`, `RaxGuestStartInfo.AllowElevatedGuest`); regions (`RaxHostedWindowDecision.Embed` and `EmbedComponent`, `RaxHostedWindowRequest.CanEmbed`, `CanEmbedComponent` and `CanOpenWindow`, `RaxHostedRegion`, `RaxHostedRegionOptions`, `RaxHostedRegionState`, `RaxHostedRegionSize`, `RaxHostedRegionEventArgs`, `RaxHostedRegionDetachReason`, `RaxHostedWindowPresentationKind`, `IRaxHostedApplications.RegionAttached` and `RegionDetached`, `RaxGuestOptions.AllowComponentEmbedding`; [showing a guest's window in a region](../packages/dotnet/RunicArtifex.Application.Views.Desktop/README.md#showing-a-guests-window-in-a-region)). From 0.19: a region's appearance override (`RaxHostedAppearance`, `RaxHostedRegionOptions.Appearance`, `RaxHostedRegion.Appearance`, `CanSetAppearance` and `SetAppearanceAsync`, `RaxHostedWindowRequest.CanOverrideAppearance`; [appearance in a region](../specs/desktop/host-protocol.md#appearance-in-a-region-region-appearance1)). From 0.24: a region's loading and failure (`RaxHostedRegion.FrameLoads`, `FrameLoaded`, `LoadingTime`, `FailAsync`, `FailureReason` and `RetryAsync`, `RaxHostedRegionState.Failed`; [loading and failure](../specs/application/README.md#loading-and-failure)) |
| `RunicArtifex.Desktop` | `DesktopWindowHostOptions.EphemeralDataStore` and `IDesktopEphemeralDataStoreWindowHost`, which a custom window host implements to show hosted windows |
| `RunicArtifex.Application.Testing` | The test host: `RaxTestHost`, `RaxTestHostOptions`, `RaxTestHostedWindow`, `RaxTestGuest`, `RaxTestPresentationRequest`, `RaxTestPresentationKind` and `RaxTestLaunchRequest` ([test a hosted application](../packages/dotnet/RunicArtifex.Application.Testing/README.md#a-hosted-application)). From 0.18: `RaxTestHostOptions.EmbedWindow` and `AllowElevatedGuest`, `RaxTestHostedWindow`'s region members (`AttachRegionAsync`, `AttachComponentAsync`, `DetachRegionAsync`, `SetRegionBoundsAsync`, `FocusRegionAsync`, `IsRegion`, `IsAttached`, `FrameIsSameSite`, `Titles`, `RegionPages`) and `RaxTestComponent`. From 0.19: `RaxTestHostOptions.RegionAppearance` and `RaxTestHost.SetRegionAppearanceAsync` |

<a id="experimental-packages"></a>

## Experimental packages

A whole package can be experimental. Its build targets report its ID as an
error, as the compiler does for an experimental API, until the project
suppresses it. No package is experimental.

<a id="retired"></a>

## Graduated and retired IDs

When a family graduates, its attribute is removed and its API is supported like
the rest of its package. Its ID is retired and never names another family, so a
leftover suppression is harmless; remove it.

<a id="RAXDESK105"></a><a id="RAXDESK104"></a><a id="RAXDESK102"></a><a id="RAXASSETS001"></a><a id="RAXDESK101"></a><a id="RAXDESK100"></a><a id="RAXWPF001"></a><a id="RAXNAV001"></a>

| ID | API family | Graduated in |
|---|---|---|
| `RAXDESK105` | The close drain (0.19, sdk#900): a Window stays open after its close was decided until its accepted work has drained, and each operation declares what a close does to it, so a close or a shutdown never cancels durable work. Now stable: in `RunicArtifex.Application.Views`, `RaxCloseDrain`, `RaxWindowOptions.CloseDrain`, `RaxOperationClose`, `RaxOperationCloseAttribute`, `IRaxWindowContext.DrainOnClose`, `RaxWindowCloseResult.RemainingDurableWork`, `RaxWindowOpening<TViewModel>.ReportCloseDrainUnavailable` and, for generated code, `CommandDescriptor.Close`; `RaxDesktopHostOptions.CloseDrain` (`RunicArtifex.Application.Views.Desktop`); `RaxWindowTestHostOptions.CloseDrain` and `RaxTestWindow.IsDraining` (`RunicArtifex.Application.Testing`); `DesktopWindowOptions.CloseDrainAsync`, `DesktopCloseDrainContext`, `DesktopCloseReason`, `DesktopHostOptions.ShutdownDrainTimeout` and `DesktopHost.ShutdownStarting` (`RunicArtifex.Desktop`). On npm, `onBridgeDraining` is a root export; `@runic-artifex/views/experimental` keeps a deprecated re-export of the same function in 0.22, which 0.23 removes. Generated Bridges no longer suppress the ID. See [closing after the Window's work has drained](../packages/dotnet/RunicArtifex.Application.Views/README.md#closing-after-the-windows-work-has-drained). Remove a leftover `NoWarn` entry or `#pragma`. | 0.22.0 |
| `RAXDESK104` | The side panel (0.19, sdk#864): a page of a window's surface shown beside the window's page, in a strip on one edge by which the window grows. Now stable, unchanged since 0.21: `DesktopWindow.OpenSidePanelAsync`, `SidePanel` and `CheckSidePanel` and the `DesktopSidePanel*` types (`RunicArtifex.Desktop`); `IRaxWindowPresentation.OpenSidePanelAsync` and `SidePanel`, `RaxWindowPresentationFeatures.SidePanel`, `IRaxSidePanel` and the `RaxSidePanel*` types (`RunicArtifex.Application.Views`); `RaxTestWindowPresentation`'s side panel members and the side panel requests of `RaxWindowPresentationRequest` (`RunicArtifex.Application.Testing`). See the [side panel guide](side-panel.md). Remove a leftover `NoWarn` entry or `#pragma`. | 0.22.0 |
| `RAXDESK102` | Experimental package: the native Desktop server, `RunicArtifex.Desktop.NativeServer` (X1), which served Desktop surfaces from a Rust (axum) server instead of ASP.NET Core Kestrel. Its build targets reported the ID until a project suppressed it. It graduated with its first release (D053.26): new applications use it (D053.24), `RunicArtifex.Desktop.Kestrel` is the opt-in, and the [package README](../packages/dotnet/RunicArtifex.Desktop.NativeServer/README.md) describes it. Remove a leftover `NoWarn` entry. | 0.15.0 |
| `RAXASSETS001` | Development-directory asset source (`RunicArtifex.Assets`): `DevelopmentDirectoryAssetSource`, `IAssetSourceChangeNotifier`, `AssetWatchOptions` and `AssetSourceChangedEventArgs`, now on Linux, Windows and macOS. `Refresh` became `RefreshAsync`; `StartWatching(options)` returns nothing and the watch runs until the source is disposed, so `IAssetWatch` was removed. `dotnet rax dev` uses it when no Vite or Angular development server runs: the Desktop window serves the frontend output directory and reloads when it changes ([RunicArtifex.Tool](../tools/RunicArtifex.Tool/README.md)). | 0.10.0 |
| `RAXDESK101` | Low-level presentation transport (`RunicArtifex.Desktop`), partly graduated and the rest made internal. Stable: `DesktopSurface.ExecuteJavaScriptAsync` (now returning `ValueTask<string>`), `DesktopSurface.ConnectionCount` and `DesktopSurface.SubscribeConnectionEvents`, whose handler receives the new `DesktopConnectionEvent` (`Kind`, `Surface`) with `DesktopConnectionEventKind` instead of `PresentationInvocation`. Internal: `RegisterCapability`, `RunJavaScriptAsync`, `NavigateAsync`, `SendAsync` and the `Presentation*` types; calls between JavaScript and .NET go through [Runic Artifex Windows and Views](../packages/dotnet/RunicArtifex.Application.Views.Desktop/README.md). | 0.10.0 |
| `RAXDESK100` | Custom window hosts (`RunicArtifex.Desktop`, `RunicArtifex.Desktop.Gtk4`, `RunicArtifex.Application.Views.Wpf`): `IDesktopWindowHostFactory`, `IDesktopWindowHost`, `IDesktopEventLoopWindowHostFactory`, `ILinuxDesktopWindowHostFactory`, `IDesktopNativeDispatchWindowHost`, `IDesktopWindowStateHost`, `IDesktopFileDropWindowHost`, `DesktopWindowHostOptions`, `DesktopHostOptions.WindowHostFactory`, `LinuxDesktopRuntime.ClaimBackend`, `LinuxDesktopRuntime.IsLibraryAvailable`, `Gtk4WindowHostFactory` and `RaxWebView.CreateWindowHostFactory()`. What a host must do is in the RunicArtifex.Desktop README, [Custom window hosts](../packages/dotnet/RunicArtifex.Desktop/README.md#custom-window-hosts). | 0.10.0 |
| `RAXWPF001` | WPF child web presentation (`RunicArtifex.Application.Views.Wpf`): `RaxViewHost`, `RaxViewHostState`, `RaxWebView`, `WpfBridgeView<TViewModel>`, `WpfBridgeViewExtensions` and `WpfPlatformServices`. `RaxWebView.CreateWindowHostFactory()` joined `RAXDESK100`, the custom window-host family it belongs to. | 0.9.0 |
| `RAXNAV001` | Navigation (`RunicArtifex.Navigation`, `RunicArtifex.Navigation.Wpf`, `RunicArtifex.Navigation.ReactiveUI`, `RunicArtifex.Navigation.ReactiveUI.Reactive`) | 0.7.0-preview.7 |

`RunicArtifex.Platform.Administration.Windows` is no longer experimental as of 0.10.0.
Its experimental status was stated only in its README; it never had a diagnostic
ID, so there is no suppression to remove.

<a id="npm-packages"></a>

## npm packages

An npm package has no diagnostic ID: an experimental API is exported only from
the package's `./experimental` subpath, so importing one is the opt-in. It may
change or be removed in a minor release, and no stable export names an
experimental type. Graduation moves the export to the package's root entry.
Before 1.0 it stays in `./experimental` for one more minor release as a
deprecated re-export (from 0.22, D069.3), then it is removed; from 1.0 the
experimental export remains as a deprecated alias until the next major.

The exports below, hosted regions and components, belong to the
[`RAXDESK103`](#RAXDESK103) family and stay experimental after 1.0, as it
does (D055.8, D075.7).

Experimental npm APIs:

| Package | `./experimental` exports | Since |
|---|---|---|
| `@runic-artifex/views` | Hosted regions: `defineHostedRegion`, `hostedRegionTag`, `HostedRegionSizing`, `HostedRegionState`, `HostedRegionStateChangeDetail`, `HostedRegionTitleChangeDetail` and `RaxHostedRegionElement`, the `<rax-hosted-region>` element that shows a hosted guest's Window in a region of a host page ([hosted regions](../specs/application/README.md#hosted-regions), feature `hosted-regions/1`). From 0.19 it sets the CSS `color-scheme` of the frame, or of a component's element, from the region's appearance override. From 0.24 it stays `loading` until the host says the guest's page connected (feature `hosted-region-loading/1`), and has the `failed` state, `stalled`, `failureReason` and `retry()`. Its .NET side is [`RAXDESK103`](#RAXDESK103). | 0.18.0 |
| `@runic-artifex/react`, `@runic-artifex/vue`, `@runic-artifex/svelte`, `@runic-artifex/angular` | `RaxHostedRegion`, the framework's component for `<rax-hosted-region>`, and the element's types (Angular also `HostedRegionStateChange`). From 0.24 stalled and failed content, the stalled detail, the failure reason and `retry()` ([frameworks](hosted-regions.md#frameworks)), with the types `HostedRegionStatus` and `HostedRegionStateChangeDetail` (React, Vue, Svelte) | 0.18.0 |
| `@runic-artifex/views` | Trusted component mode: `defineRaxComponent`, `connectComponentBridge` and the types `RaxComponentBridge`, `RaxComponentConnection`, `RaxComponentContext`, `RaxComponentDefinition`, `RaxComponentElement`, `RaxComponentEndpoint`, `RaxComponentMount`, `RaxComponentOptions` and `RaxComponentStyle`, the runtime of a guest's Views as a custom element in a host page's own document ([components](../packages/web/views/README.md#components-experimental)). The `./component` entry of 0.18 to 0.20 exported them; 0.21 removed it. Its .NET side is [`RAXDESK103`](#RAXDESK103). | 0.18.0 (`./experimental` since 0.21.0) |
| `@runic-artifex/vite-plugin-rax` | `rax` with the `component` build target, which builds a guest's component next to its page, and the types `RaxExperimentalViteOptions` and `RaxComponentOptions` ([component build target](../packages/web/vite-plugin-rax/README.md#component-build-target-experimental)). Until 0.20 the root entry's `rax` took `component`; from 0.21 it throws for it. Its .NET side is [`RAXDESK103`](#RAXDESK103). | 0.18.0 (`./experimental` since 0.21.0) |
| `@runic-artifex/angular` | `raxComponentMount` and `RaxComponentMountOptions`: the mount function of an Angular guest's component build in [trusted component mode](hosted-regions.md#component-mode), with its styles in the element's shadow root ([components](../packages/web/angular/README.md#components-experimental)). Its .NET side is [`RAXDESK103`](#RAXDESK103). | 0.20.0 |

The APIs below graduated. 0.10.0 removed the `./experimental` entries of all six
packages then; 0.22.0 deprecated `onBridgeDraining` in `@runic-artifex/views/experimental`, which kept it
for one minor, and 0.23.0 removed it there.
Import them from the package root.

| Package | Graduated exports | Graduated in |
|---|---|---|
| `@runic-artifex/views` | `onBridgeDraining`, the close drain's flag (`closing` with `draining: true`, [window close](../specs/application/README.md#window-close)); `./experimental` kept a deprecated re-export in 0.22.0; 0.23.0 removed it. Its .NET side is [`RAXDESK105`](#RAXDESK105). | 0.22.0 |
| `@runic-artifex/views` | `collectionViewport`, `createCollectionViewportController`, `CollectionViewport`, `CollectionViewportController`, `CollectionViewportOptions`. The viewport keeps a fixed row height; `createQueryViewportController` (0.16) lays out query collections with variable heights. | 0.10.0 |
| `@runic-artifex/views` | `createLatestOperationController`, `LatestOperationController`, `LatestOperationIntent`, `LatestOperationState`. React, Vue and Svelte `useLatestOperation` and Angular `injectLatestOperation` wrap it, and the [operations package consumer](https://github.com/Runic-Artifex/sdk/tree/main/tests/fixtures/application/operations-consumer) is its sample. | 0.10.0 |
| `@runic-artifex/views-effect` | `followViewport`, `viewportChanges`, `ViewportRange` | 0.10.0 |
| `@runic-artifex/react` | `useCollectionViewport`, `CollectionViewportHandle` | 0.10.0 |
| `@runic-artifex/react` | `useSuspenseView`, `retrySuspenseView`, `SuspenseViewHandle`. `useSuspenseView` takes a new `{ releaseTimeout }` option (`SuspenseViewOptions`) instead of the fixed ten seconds. | 0.10.0 |
| `@runic-artifex/vue`, `@runic-artifex/svelte` | `useCollectionViewport`, `CollectionViewportHandle` | 0.10.0 |
| `@runic-artifex/angular` | `injectCollectionViewport`, `InjectCollectionViewportOptions` | 0.10.0 |

