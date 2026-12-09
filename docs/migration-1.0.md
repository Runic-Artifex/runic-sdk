# Upgrading to 1.0

This guide collects what an application written against Runic SDK 0.9.x changes
to run on 1.0. An application still on a 0.7 or 0.8 preview starts with
[From 0.7/0.8 previews](#from-0708-previews), which lists what 0.7.0-preview.7 to
0.9.0 removed and renamed, and then follows the rest of the guide. 0.10.0 made
every breaking change planned before 1.0; 0.11.0 only
added APIs but changed some defaults; 0.12.0 changed macOS behaviour and macOS
packaging, which needed breaking changes; 0.13.0 replaced Views protocol 3 with
protocol 4, which 0.25.0 raised to 5 with the rename; 0.21.0 renamed APIs added since 0.12 after the API
review before 1.0; 0.25.0 renamed every package, namespace and build name once,
from `Runic` to `RunicArtifex` and `rax` ([From 0.24 to 0.25](#from-024-to-025));
the `1.0.0-rc.N` releases and 1.0.0 take fixes only.
An application on 0.y needs every section from its own release on: one on 0.24
needs only [From 0.24 to 0.25](#from-024-to-025), one on 0.12 every section from
[From 0.12 to 0.13](#from-012-to-013), and one on 0.11 also
[From 0.11 to 0.12](#from-011-to-012). Each section links
the release notes, which give the full detail and the pull requests:

- 0.10.0: [Upgrading](../eng/release/notes/0.10.0.md#upgrading),
  [Behaviour changes](../eng/release/notes/0.10.0.md#behaviour-changes),
  [Security](../eng/release/notes/0.10.0.md#security)
- 0.11.0: [Upgrading](../eng/release/notes/0.11.0.md#upgrading),
  [Behaviour changes](../eng/release/notes/0.11.0.md#behaviour-changes),
  [Security](../eng/release/notes/0.11.0.md#security)
- 0.12.0: [Upgrading](../eng/release/notes/0.12.0.md#upgrading),
  [Behaviour changes](../eng/release/notes/0.12.0.md#behaviour-changes),
  [Breaking changes](../eng/release/notes/0.12.0.md#breaking-changes)
- 0.13.0: [Upgrading](../eng/release/notes/0.13.0.md#upgrading),
  [Breaking changes](../eng/release/notes/0.13.0.md#breaking-changes),
  [Behaviour changes](../eng/release/notes/0.13.0.md#behaviour-changes)
- 0.14.0: [Fork integration](../eng/release/notes/0.14.0.md#fork-integration-validation-and-dynamicdata-v1),
  [Text splices and requests with `hello`](../eng/release/notes/0.14.0.md#text-splices-and-requests-with-hello-p1)
- 0.15.0: [Desktop presentation servers](../eng/release/notes/0.15.0.md#desktop-presentation-servers-x2),
  [Views protocol](../eng/release/notes/0.15.0.md#views-protocol-v5),
  [Navigation](../eng/release/notes/0.15.0.md#navigation-n1),
  [Embedded frontends](../eng/release/notes/0.15.0.md#embedded-frontends-h1-726-730),
  [Startup](../eng/release/notes/0.15.0.md#startup-s1),
  [Native message path](../eng/release/notes/0.15.0.md#native-message-path-x3),
  [Early first window](../eng/release/notes/0.15.0.md#early-first-window-h2),
  [Cleanups](../eng/release/notes/0.15.0.md#cleanups-c1),
  [Windows administration](../eng/release/notes/0.15.0.md#windows-administration-w1),
  [Fallback presentations](../eng/release/notes/0.15.0.md#runic-desktop-an-ordered-list-of-fallback-presentations-h1)
- 0.16.0: [Upgrading](../eng/release/notes/0.16.0.md#upgrading),
  [Security](../eng/release/notes/0.16.0.md#security-connection-keys-on-cs-webui),
  [View requests](../eng/release/notes/0.16.0.md#view-requests-and-view-questions-v-sdk796),
  [Who is connected](../eng/release/notes/0.16.0.md#who-is-connected-to-a-window-d4),
  [Window presentation](../eng/release/notes/0.16.0.md#window-presentation-and-color-schemes-w),
  [Window management](../eng/release/notes/0.16.0.md#window-management-wm),
  [Platform](../eng/release/notes/0.16.0.md#platform-menu-check-marks-power-events-and-recent-documents-p),
  [Forms](../eng/release/notes/0.16.0.md#forms-f),
  [Editable rows](../eng/release/notes/0.16.0.md#editable-rows-and-nested-fields-c4),
  [Translated text](../eng/release/notes/0.16.0.md#translated-text-e5),
  [Query collections](../eng/release/notes/0.16.0.md#query-collections-q-c5),
  [Blobs and uploads](../eng/release/notes/0.16.0.md#blobs-and-uploads-bl-c6),
  [Region collections](../eng/release/notes/0.16.0.md#region-collections-d1),
  [Navigation paths](../eng/release/notes/0.16.0.md#navigation-paths-back-and-the-url-d2),
  [Testing and page errors](../eng/release/notes/0.16.0.md#testing-and-page-errors-t),
  [Views protocol 4 features](../eng/release/notes/0.16.0.md#views-protocol-4-features),
  [Known issues](../eng/release/notes/0.16.0.md#known-issues)
- 0.17.0: [Upgrading from 0.16](../eng/release/notes/0.17.0.md#upgrading-from-016),
  [Security](../eng/release/notes/0.17.0.md#security-cs-webui-blob-endpoint),
  [The application's language](../eng/release/notes/0.17.0.md#the-applications-language-and-runics-own-text),
  [Translations 0.9.1](../eng/release/notes/0.17.0.md#runic-translations-091-and-the-translated-template-sx),
  [Appearance](../eng/release/notes/0.17.0.md#appearance-beyond-light-and-dark-s10),
  [Shared clients](../eng/release/notes/0.17.0.md#shared-clients-for-viewmodels-with-the-same-members-sc-839),
  [Owner-less file dialogs](../eng/release/notes/0.17.0.md#owner-less-file-dialogs-for-cs-webui),
  [Hosted application windows](../eng/release/notes/0.17.0.md#hosted-application-windows-experimental-runicdesk103),
  [Views protocol 4 features](../eng/release/notes/0.17.0.md#views-protocol-4-features),
  [Known issues](../eng/release/notes/0.17.0.md#known-issues)
- 0.18.0: [Upgrading from 0.17](../eng/release/notes/0.18.0.md#upgrading-from-017),
  [Elevated hosts and guests](../eng/release/notes/0.18.0.md#elevated-hosts-and-guests-865-experimental),
  [Region mode](../eng/release/notes/0.18.0.md#region-mode-866-experimental),
  [Trusted component mode](../eng/release/notes/0.18.0.md#trusted-component-mode-866-experimental),
  [Window building blocks](../eng/release/notes/0.18.0.md#window-building-blocks-864),
  [Runic's own text in German](../eng/release/notes/0.18.0.md#runics-own-text-in-german-881),
  [Smaller changes](../eng/release/notes/0.18.0.md#smaller-changes),
  [Known issues](../eng/release/notes/0.18.0.md#known-issues)
- 0.19.0: [Upgrading from 0.18](../eng/release/notes/0.19.0.md#upgrading-from-018),
  [Bridge costs](../eng/release/notes/0.19.0.md#bridge-costs-that-grew-with-the-viewmodel-909-910-911),
  [Side panel](../eng/release/notes/0.19.0.md#side-panel-864-experimental),
  [Appearance per hosted region](../eng/release/notes/0.19.0.md#an-appearance-override-per-hosted-region-917-experimental),
  [Maximize, restore and placement](../eng/release/notes/0.19.0.md#maximize-restore-and-placement-of-an-open-window-897),
  [Per-window services](../eng/release/notes/0.19.0.md#per-window-services-for-a-window-the-application-opened-itself-896),
  [Windows title bar](../eng/release/notes/0.19.0.md#windows-title-bar-and-the-systems-dark-mode-888),
  [Close drain](../eng/release/notes/0.19.0.md#close-drain-900-experimental),
  [Fixes](../eng/release/notes/0.19.0.md#fixes),
  [Known issues](../eng/release/notes/0.19.0.md#known-issues)
- 0.20.0: [Upgrading from 0.19](../eng/release/notes/0.20.0.md#upgrading-from-019),
  [Bridge analyzers](../eng/release/notes/0.20.0.md#bridge-errors-and-warnings-while-you-type-with-code-fixes-962),
  [Development source map](../eng/release/notes/0.20.0.md#development-source-map-and-open-in-editor-951),
  [Generated clients](../eng/release/notes/0.20.0.md#generated-clients-link-to-their-c-sources-952),
  [Runic Inspect](../eng/release/notes/0.20.0.md#runic-inspect-select-an-element-and-see-how-it-is-connected-955),
  [Development build of the Views package](../eng/release/notes/0.20.0.md#development-tools-cost-nothing-in-production-975),
  [IDE contract](../eng/release/notes/0.20.0.md#dotnet-runic-dev-an-ide-contract-959),
  [Template](../eng/release/notes/0.20.0.md#the-templates-vite-pages-compile-their-catalog-with-the-translations-vite-plugin-944),
  [Trusted component mode for Angular guests](../eng/release/notes/0.20.0.md#trusted-component-mode-for-angular-guests-947-experimental),
  [Fixes](../eng/release/notes/0.20.0.md#fixes),
  [Known issues](../eng/release/notes/0.20.0.md#known-issues)
- 0.21.0: [Upgrading from 0.20](../eng/release/notes/0.21.0.md#upgrading-from-020),
  [JavaScript debugging on Linux](../eng/release/notes/0.21.0.md#javascript-debuggers-attach-to-the-window-on-linux-1029-preview),
  [`dotnet runic dev --browser`](../eng/release/notes/0.21.0.md#debug-the-page-in-chrome-on-every-os-dotnet-runic-dev---browser-1053),
  [React DevTools and Vue DevTools](../eng/release/notes/0.21.0.md#runic-state-in-react-devtools-and-vue-devtools-1041),
  [Custom object formatters](../eng/release/notes/0.21.0.md#readable-view-clients-and-states-in-the-console-1042),
  [WebView2 DevTools](../eng/release/notes/0.21.0.md#webview2-devtools-window-and-devtools-extensions-in-development-1056),
  [The Runic DevTools panel](../eng/release/notes/0.21.0.md#a-runic-panel-in-the-developer-tools-of-chrome-edge-and-the-windows-window-1060),
  [Selection paths, Angular text locale and field types](../eng/release/notes/0.21.0.md#selection-paths-angular-text-locale-and-field-types-1064),
  [Fixes](../eng/release/notes/0.21.0.md#fixes),
  [Known issues](../eng/release/notes/0.21.0.md#known-issues)
- 0.22.0: [Upgrading from 0.21](../eng/release/notes/0.22.0.md#upgrading-from-021),
  [Behaviour and output changes](../eng/release/notes/0.22.0.md#behaviour-and-output-changes),
  [Development-only views and members](../eng/release/notes/0.22.0.md#development-only-views-and-members-1109),
  [The side panel and the close drain are stable](../eng/release/notes/0.22.0.md#the-side-panel-and-the-close-drain-are-stable),
  [CS-WebUI pages in a JavaScript debugger](../eng/release/notes/0.22.0.md#cs-webui-pages-in-a-javascript-debugger),
  [Runic DevKit](../eng/release/notes/0.22.0.md#runic-devkit-the-runicapplication-capability-and-the-templates-vsconfig),
  [Fixes](../eng/release/notes/0.22.0.md#fixes)
- 0.23.0: [Upgrading from 0.22](../eng/release/notes/0.23.0.md#upgrading-from-022),
  [Behaviour and output changes](../eng/release/notes/0.23.0.md#behaviour-and-output-changes),
  [Interaction lifetime](../eng/release/notes/0.23.0.md#the-lifetime-of-an-interaction-and-questions-without-a-deadline-1146),
  [`dotnet runic dev --browser`](../eng/release/notes/0.23.0.md#dotnet-runic-dev---browser-an-address-of-its-own-for-each-session-for-one-browser-1187),
  [The application icon](../eng/release/notes/0.23.0.md#the-application-icon-from-one-source-1207),
  [Fixes](../eng/release/notes/0.23.0.md#fixes),
  [Known issues](../eng/release/notes/0.23.0.md#known-issues)
- 0.24.0: [Upgrading from 0.23](../eng/release/notes/0.24.0.md#upgrading-from-023),
  [Breaking changes](../eng/release/notes/0.24.0.md#breaking-changes),
  [Behaviour and output changes](../eng/release/notes/0.24.0.md#behaviour-and-output-changes),
  [Shared ViewModel libraries](../eng/release/notes/0.24.0.md#share-viewmodels-and-their-clients-through-a-library-1318),
  [Frontends in JavaScript workspaces](../eng/release/notes/0.24.0.md#frontends-in-javascript-workspaces),
  [Web bundles](../eng/release/notes/0.24.0.md#web-bundles-build-the-frontend-in-one-ci-job-publish-in-another),
  [`dotnet runic dev` and the launch profile](../eng/release/notes/0.24.0.md#dotnet-runic-dev-uses-the-launch-profile-and-passes-the-projects-and-the-profiles-arguments),
  [Fixes](../eng/release/notes/0.24.0.md#fixes),
  [Known issues](../eng/release/notes/0.24.0.md#known-issues)
- 0.25.0: [Upgrading from 0.24](../eng/release/notes/0.25.0.md#upgrading-from-024),
  [Breaking changes](../eng/release/notes/0.25.0.md#breaking-changes),
  [Behaviour and output changes](../eng/release/notes/0.25.0.md#behaviour-and-output-changes),
  [The Runic Artifex rename](../eng/release/notes/0.25.0.md#the-runic-artifex-rename-1497-d079),
  [`rax migrate`](../eng/release/notes/0.25.0.md#rax-migrate-moves-a-project-to-the-runic-artifex-names),
  [`net11.0` applications](../eng/release/notes/0.25.0.md#net110-applications-1456-1457),
  [`net11.0` builds with runtime async](../eng/release/notes/0.25.0.md#net110-builds-compiled-with-runtime-async-1460),
  [Fixes](../eng/release/notes/0.25.0.md#fixes),
  [Known issues](../eng/release/notes/0.25.0.md#known-issues)

## Before you start

1. Update every Runic NuGet and npm package to the same release, then rebuild and
   regenerate. Views protocol 5 (4 before 0.25) is a strict match: a page and a .NET host from
   different protocol versions do not connect (`BridgeError` kind `failed` with
   one `protocol` diagnostic). `Runic.Application.Views.CsWebUi` keeps a
   prerelease version of its own; take the one listed in the release notes.
2. Remove every `RUNICDESK100`, `RUNICDESK101` and `RUNICASSETS001` suppression
   and every `./experimental` import of 0.9 (see [npm packages](#npm-packages)).
   From 0.22, also remove every `RUNICDESK104` (side panel) and `RUNICDESK105`
   (close drain) suppression, and import `onBridgeDraining` from
   `@runic-artifex/views` instead of `@runic-artifex/views/experimental`, where
   it is deprecated in 0.22 and removed in 0.23 ([From 0.22 to 0.23](#from-022-to-023)). From 0.22, also load
   `runic-views.js` in pages that load `runic-desktop-views.js` or
   `runic-cswebui.js`: that copy logs a console warning in 0.22, and from 0.23
   the build no longer copies it, so such a page gets no Bridge (warning
   `RUNICBRIDGE019`); a project that references more than one host sets
   `RunicApplicationHost`.
   What is experimental now, hosted applications (`RUNICDESK103`), from 0.18
   the npm packages' new `./experimental` entries for hosted regions,
   from 0.20 `runicComponentMount` in `@runic-artifex/angular/experimental`, and
   from 0.21 trusted component mode in the `./experimental` entries of
   `@runic-artifex/views` and `@runic-artifex/vite-plugin-runic`, is
   listed in [experimental APIs](experimental.md).
3. Commit your frontend's lock file (see [MSBuild](#msbuild)).
4. Builds with `TreatWarningsAsErrors` meet the new warnings `RUNICNAV002`,
   `RUNICBRIDGE029` and `RUNICDBUS013`, and from 0.20 every `RUNICBRIDGE` warning
   fails them ([From 0.19 to 0.20](#from-019-to-020)); see the
   [diagnostics catalog](diagnostics.md).

Compatible versions: CsWebUi 2.5.0-beta.4.8 or later, Vite `>=8.3.3 <9`,
TypeScript 5.2 or later, Node `^24.18.0 || ^26.0.0` (Node 24 is the certified
version). The SDK tools (`dotnet-runic`, `Runic.Create` and the asset packer
that `Runic.Assets` runs during the build) are built with Runic Command Line
0.13.0 (since 0.19; 0.12.0 in 0.18, 0.11.0 from 0.14, 0.9.1 before) and carry
their own copy; no SDK library references Command Line, so an application may
use any Command Line version itself (0.13.0 is current).

The toolchain floor is a .NET 10 SDK with runtime 10.0.15 or later, of any
feature band: 10.0.115+ or 10.0.404+ (since 0.25; SDK 10.0.404 in 0.24 and
10.0.403 from 0.12.1 to 0.23), or since 0.18 the .NET 11 SDK with the .NET 10
runtime installed, and, for a Bun frontend, Bun 1.4.4 or later, each within its major
version (0.12.1); for an npm or pnpm frontend, `dotnet runic doctor` also wants
Node 24.22.3 or a later Node 24 (24.22.1 before 0.24), or Node 26. Since 0.22 doctor accepts the npm 11 that Node 24
and 26 ship (11.12.1 or later) beside the certified npm 12.2.0; before, it
failed `package-manager` below npm 12.2.0. On an older SDK or Bun, such as SDK 10.0.401 or Bun
1.4.2, `dotnet runic doctor` fails its `dotnet-sdk`, `javascript-runtime` or
`package-manager` check, and so exits 1 under the default `--fail-on fail`.
Since 0.14 the build warns too
([`RUNICBRIDGE033`](diagnostics.md#raxbridge033)): for the SDK on every build,
for Bun when it builds a Bun frontend. Under Nix, `buildRunicApplication`
builds with your nixpkgs' SDK and Bun, which may still be older.

`Runic.Desktop` now brings `Runic.Platform` and `Runic.Platform.Linux.DBus` at its
own exact version, and Tmds.DBus.Protocol, on every OS.
On macOS, Runic supports macOS 15 or later on Apple silicon (`osx-arm64`) only;
see [From 0.11 to 0.12](#from-011-to-012).

## From 0.7/0.8 previews

An application on a 0.7 or 0.8 preview makes these changes first, then the
rest of this guide. Rebuild after updating: generated Bridges, TypeScript
clients and mocks change. Most old names were removed rather than deprecated,
so code that uses them no longer compiles. The tables name each type or
package; member renames in the same areas are in the 0.9.0
[Upgrading](../eng/release/notes/0.9.0.md#upgrading) tables, and the Window
and build property renames of 0.7.0-preview.7 in
[Moved and renamed since 0.7.0-preview.6](../packages/dotnet/RunicArtifex.Application.Views/README.md#moved-and-renamed-since-070-preview6).

The old package IDs end at 0.7.0-preview.6; changing only the version fails
restore with `NU1101` or `NU1102`. Namespaces are unchanged (0.7.0-preview.7):

| Old package | New package |
| --- | --- |
| `Runic.Application` | `Runic.Application.Views` |
| `Runic.Application.CsWebUi` | `Runic.Application.Views.CsWebUi` |
| `Runic.Application.Desktop` | `Runic.Application.Views.Desktop` |
| `Runic.Application.Wpf` | `Runic.Application.Views.Wpf` |
| `Runic.Application.ReactiveUI` | `Runic.Application.Views.ReactiveUI` |
| `Runic.Application.ReactiveUI.Reactive` | `Runic.Application.Views.ReactiveUI.Reactive` |

XAML that names `assembly=Runic.Application.Wpf` names
`Runic.Application.Views.Wpf`, or uses the `rv` namespace
`https://runic-artifex.eu/xaml/views` (0.7.0-preview.8).

From 0.14 to 0.22, the removed types that the table marks 0.9.0 and that
[Removed types](#removed-types) lists, such as `RunicReactiveSchedulerProvider`,
`INativePickerOwner` and `RunicBridgeJsonIgnore`, failed with `CS0619` naming
their replacement instead of `CS0246`. 0.23 removed those error tombstones, so
the code fails with `CS0246` again; the tables give the replacement.

| 0.7/0.8 | 1.0 | Release |
| --- | --- | --- |
| `RunicBridge*` build properties, `RunicViewsWindowProject`, `RunicBridgeFrontendInput` items | `RunicApplicationFrontend*` names; an old name fails with `RUNICBRIDGE017`, which names the new one | 0.7.0-preview.7; errors since 0.9.0 |
| `RunicApplicationId`, `RunicApplicationName` | `ApplicationId`, `ApplicationTitle` (`RUNICBRIDGE017`); macOS and Polkit read `ApplicationId` too | 0.9.0 |
| `<ProjectName>.RunicBridgeComposition` | `<RootNamespace>.RunicViewsComposition`; set `RunicApplicationFrontendCompositionType` to keep the old name | 0.9.0 |
| `RunicApplicationFrontendPackageDirectory`, `RunicApplicationFrontendViteDevServerEnabled=true`, `RunicApplicationHostAdapter` | Removed (the frontend directory is the package directory), `RunicApplicationFrontendDevServerKind=vite`, internal (set `RunicApplicationFrontendGenerationEnabled=true`) | 0.9.0 |
| Privileged actions: `RunicPolkitPolicy`, `RunicMacLaunchDaemonPlist`, `RunicElevatedHelper`; `RunicPrivilegedAction` metadata `AllowAny`, `AllowInactive`, `AllowActive`, `AllowGui`, `IconName` | `RunicPolkitPolicyCopyEnabled`, `RunicMacLaunchDaemonPlistCopyEnabled`, `RunicWindowsElevatedHelper`; `PolkitAllowAny`, `PolkitAllowInactive`, `PolkitAllowActive`, `PolkitAllowGui`, `PolkitIconName`. The old names fail with `RUNICPA108` | 0.9.0 |
| D-Bus `AdditionalFiles` metadata `Namespace="…"` | `RunicDBusNamespace="…"` (the old name works until 2.0) | 0.9.0 |
| `CsWebUiWindow<T>`, `ReactiveRunicWindow<T>`, `provider.OpenWindow<…>`, `OpenDesktopWindowAsync`, `WebUiApplication.Wait()` | `RunicWindow<T>`, opened with `host.OpenWindowAsync<TWindow>()` inside `RunicDesktopHost.Run` or `RunicCsWebUiHost.Run` | 0.7.0-preview.7 |
| `CsWebUiConfigurationException`; CS-WebUI's `WebUiException` when a window cannot be shown | `RunicWindowConfigurationException` (`Diagnostics`) | 0.7.0-preview.7, 0.8.0-preview.1 |
| `PlatformServices.ForWindow(…)`, `.CreateStatusIcon()`, `.PresentAsync(…)` and the other members | `DesktopPlatformServices.…` (`Runic.Application.Views.Desktop`) | 0.9.0 |
| `new RunicDesktopHost(provider, desktop) { WindowOptions = …, MenuCommands = … }`, `new RunicCsWebUiHost(provider) { UseWebView = true }` | `RunicDesktopHostOptions` or `RunicCsWebUiHostOptions` passed to `Run` or the constructor; `using var menu = host.UseApplicationMenu(commands);` | 0.9.0 |
| `INativePickerOwner` | `INativeWindowOwner` (`Runic.Platform.Runtime`); for WPF dialogs, `WpfPlatformServices.ForWindow(window)` instead of an owner of your own | 0.9.0 |
| `IUiDispatcher`, `PresentationDispatcher` | Removed; run window work through `DesktopNativeOwner.InvokeAsync` | 0.9.0 |
| `PortalPlatformProvider`, the owner-scoped `Create…(owner)` factories of the platform providers, `Gtk3PortalWindowOwner`, `Gtk4PortalWindowOwner` | `new PortalApplication(applicationId, sink).Create…()`; window services from `DesktopPlatformServices.ForWindow(window)` or `AddRunicPlatformServices()`; the host parents portal requests | 0.9.0 |
| `DesktopPlatform.OpenUrl(url)`, `OpenUriAsync(owner, uri)` | `await launcher.LaunchUriAsync(new Uri(url))` on the window's `IDesktopFileLauncher`; without a window, `DesktopPlatformServices.ForApplication().FileLauncher.LaunchUriAsync(uri)` or `IApplicationPlatformServices` (since 0.14) | 0.9.0 |
| `PlatformFailureCode.IoError`; stored `PlatformFailureCode` numbers | `IOError` for I/O failures, `Other` for the rest, and a default arm; add 1 to each stored number | 0.9.0 |
| `new DesktopMenuCommand("open", "Open window")` | `new DesktopMenuItem(Title: "Open window", CommandId: "open")`. **The arguments swap:** both are strings, so the old order still compiles. The item then shows the command id as its title and runs a command named after the title, or the menu is refused with `ArgumentException` when that title is not a valid command id. Name the arguments. See [Menu model and status icons](#menu-model-and-status-icons) | 0.10.0 |
| `session.BeginCloseAsync(timeout)`, `RunicWindowTestHost.BeginCloseAsync(timeout)` | `DrainAsync(timeout, cancellationToken)`; the token stops only the wait | 0.9.0 |
| `new RunicReactiveSchedulerProvider().For(context)`, `RunicReactiveSchedulerProvider.InstallMainThreadScheduler(…)`, `IRunicReactiveSchedulerProvider` | `ReactiveSchedulers.For(context)`, `ReactiveSchedulers.InstallMainThreadScheduler(…)`, `IReactiveSchedulerProvider` (`Runic.Application.Views.ReactiveUI` or `.Reactive`) | 0.9.0 |
| `using Runic.Navigation.ReactiveUI;` for `AddRunicReactiveModelContext()` | `using Runic.Application.Views.ReactiveUI;` (or `.Reactive`); reference `Runic.Navigation.ReactiveUI` yourself for region observables and `CreateBackCommand` | 0.7.0-preview.7 |
| `[assembly: RunicBridgeJsonIgnore]` | Delete it. DTO members with an unconditional `[JsonIgnore]` (condition `Always` or none) or `[JsonExtensionData]` are left out of the Bridge contract by default; `[assembly: RunicIncludeJsonIgnored]` in the ViewModel's assembly keeps them | 0.9.0 |
| `BridgeDiagnostics.IncludeFailureDetail = x` | `RunicWindowOptions.IncludeFailureDetail` per window, or the host options' default | 0.9.0 |
| `RunicBridgeHotReload`, `[RunicBridgeCodec]`, `IRunicBridgeCodec<T>`, `BridgeWindowCloseResult`, `BridgeValidationMessage`, `BridgeCommandResultCardinality` | `RunicViewsHotReload` (`(sender, e)` handler), `[RunicCodec]`, `IRunicCodec<T>`, `RunicWindowCloseResult`, `RunicValidationMessage`, `RunicCommandResultCardinality` | 0.9.0 |
| `ViewModelBridge<T>`, `PropertyDescriptor<T>`, `CommandDescriptor<T>`, `BridgeWire` in hand-written code | `Runic.Application.Views.Generated`, for generated code only; rebuild. Since 0.19 the Bridge types have no type parameter (see [From 0.18 to 0.19](#from-018-to-019)) | 0.9.0 |
| `RunicInteractionInvocation.Enter(…)` | Removed; work outside a Bridge invocation uses a .NET handler | 0.9.0 |
| Routes bound by hand with `IBridgeTransport.Bind`/`BindAsync` and called from the page with `__runicBridge.call(name, …)` | No custom routes: expose a ViewModel command, operation or property and call it through the generated client. A custom transport: see [Views protocol 4](#views-protocol-4) | 0.13.0 |
| `INavigationActivated`, `OnActivatedAsync`, `INavigationRegionGuard.CanLeaveAsync`, `NavigationResume`, `INavigationRegion`, `INavigationEntry` | `INavigationArrived`, `OnArrivedAsync`, `CanDepartAsync`, `NavigationArrival`, `NavigationRegion`, `NavigationEntry` | 0.9.0 |
| `ReactiveRoutedRegion<T>`; `RunicNavigator.DiagnosticId` and `RUNICNAV001` suppressions | `NavigationRegion<TContent>`; remove them (navigation is stable) | 0.9.0; 0.7.0-preview.7 |
| `InMemoryViewTransport`, `ViewTestArguments`, `host.Transport.DrainPublications()` | `InMemoryBridgeTransport`; `TakeMessages()` (`TakePublications()` from 0.9 to 0.12); `RunicViewDriver` calls instead of arguments. See [Mocks and tests](#mocks-and-tests) | 0.9.0, 0.13.0 |
| `reply.Ok`, `reply.EnsureOk()`, `host.Snapshot()` | `reply.Succeeded`, `reply.ThrowIfFailed()`, `host.Root.Snapshot()` | 0.9.0 |
| `IAssetSnapshotSource`, `IAssetManifestProvider`; `OpenSnapshotAsync`, `OpenReadAsync` | `IAssetSource`; `OpenAsync` | 0.9.0 |
| The five `IWindows…Client` interfaces of `Runic.Platform.Administration.Windows`; synchronous service, share and domain calls | Removed (wrap the sealed clients for test fakes); `…Async(…, cancellationToken)` | 0.9.0 |
| `new DBusSignal(…)`, `new DBusPropertyChanges(…)` | Created only by the connection; `DBusProxy.ReadPropertyChanges(signal)` | 0.9.0 |
| `import … from "@runic-artifex/svelte/views"` | `from "@runic-artifex/svelte"` | 0.9.0 |
| `@runic-artifex/vite-plugin-runic/virtual` references, named imports from `virtual:runic/client`, `reportRunicState`, `preserveRunicHmrResource` | Removed; `import "@runic-artifex/vite-plugin-runic/client";` has no exports | 0.9.0 |
| `mockTypedView` from `@runic-artifex/views/mock`; `isViewClient`, `viewSourceIdentity` from `@runic-artifex/views` | `@runic-artifex/views/generated/mock` (rebuilding regenerates `*.mock.ts`); `@runic-artifex/views/bindings` | 0.9.0 |
| Core types (`ViewSource`, `ViewClient`, `CollectionViewport`, …) from `@runic-artifex/react`, `vue`, `svelte` or `angular` | `from "@runic-artifex/views"` | 0.9.0 |
| `runicSpaPageOptions` from `@runic-artifex/sveltekit` | `from "@runic-artifex/sveltekit/page-options"` | 0.9.0 |
| `RunicViewOutlet` (`@runic-artifex/angular`) | `ViewOutlet`; the old name is a deprecated alias, removed in 2.0 | 0.7.0-preview.7 |
| `BridgeErrorKind` `disconnected` for a released View; views-effect `ViewDisconnected` for it | `released`; `ViewReleased` | 0.8.0-preview.6 |
| `ViewReference`, `"timedOut"`, `client.startSaveWithRequestId(id, input)`, `waitForBridge(5000)`, views-effect `ViewBridgeTimeout`, `ViewCommandFailed` | `PageReference`, `"timed-out"`, `client.startSave(input, { requestId: id })`, `waitForBridge({ timeout: 5000 })`, `ViewTimeout`, `ViewFailed` | 0.9.0 |
| `dotnet runic … --output json`, `Runic.Assets.Packer … --output json`; tool-specific exit codes | `--format json`; 0, 1, 2, 3 and 130 as below. See [CLI tools](#cli-tools) | 0.9.0 |
| `dotnet runic support`, `RAPPSUP` codes | `runic-translations support` (Runic Translations), `RTRSUP` codes | 0.9.0 |
| `runic-create create MyApp`, `--directory`; template `--host desktop-gtk4` | `runic-create MyApp`, `--output`/`-o`; `--host desktop --linux-gtk 4` | 0.9.0 |

`RUNICPLAT001` (since 0.14) warns about a `DesktopMenuItem` whose title looks
like a command id and whose command id looks like a title, and its code fix
swaps and names the arguments; see
[Menu model and status icons](#menu-model-and-status-icons).

An application that parses its own command line with Runic Command Line meets
these changes in Command Line 0.8.0
([notes](https://github.com/Runic-Artifex/runic-cli-sdk/blob/v0.8.0/eng/release/notes/0.8.0.md#upgrading)).
The SDK tools made the same change in 0.9.0:

| Command Line 0.7 | Command Line 0.8 and later |
| --- | --- |
| `tool --output json` | `tool --format json`. `OutputSelector("--format", "--output")` on the catalog keeps `--output` as a hidden alias; `OutputSelector("--output")` keeps the old spelling. A command option named `--format` is `RCLI0026` |
| Exit codes 3 validation, 4 cancelled, 5 unavailable, 10 command failure, 70 host failure | 0 success; 1 expected failure, including unavailable and command failure; 2 usage and validation errors; 3 unexpected (host) failure; 130 cancelled. A repeated termination signal still exits with 128 plus the signal number. Scripts that test the old numbers test the new ones, or read the JSON fault code where they must tell categories apart |

Command Line 0.11.0 does not accept `--output` by default either, but a catalog
without it answers `--output json` with `Did you mean '--format'?`. An
application whose commands have their own `--format` (an export format, say)
moves the selector with `[assembly: OutputSelector("--output-format")]`. It
also states which category a handler returns: `Validation` (exit 2) for input
of the wrong shape, `CommandFailure` or `Unavailable` (exit 1) for a domain
failure on well-formed input; a handler that returned `Validation` for a
refused operation returns `CommandFailure`
([0.11.0 notes](https://github.com/Runic-Artifex/runic-cli-sdk/blob/main/eng/release/notes/0.11.0.md)).

Notification activations need a check since 0.11.0 (SEC-09): see
[Linux portal and D-Bus](#linux-portal-and-d-bus).

## MSBuild

| 0.9 | 1.0 |
| --- | --- |
| `<RunicApplicationFrontendReactiveUiFlavor>` or `<RunicBridgeReactiveUiFlavor>` | Remove it (`RUNICBRIDGE017`). The flavor follows the adapter you reference: `Runic.Application.Views.ReactiveUI.Reactive` for System.Reactive |
| Mixed ReactiveUI flavors that arrive through packages or projects, or `Runic.Application.Views.ReactiveUI` with `Runic.Navigation.ReactiveUI.Reactive` | `RUNICBRIDGE023`: use one flavor in every Runic ReactiveUI adapter |
| A ReactiveUI command without a Runic ReactiveUI adapter: CS0234 in generated code | `RUNICBRIDGE025`; reference `Runic.Application.Views.ReactiveUI` or `.Reactive` |
| Filters on `RUNICBRIDGE001` for generator crashes | `RUNICBRIDGE024` |
| No frontend lock file: the build ran `npm install --ignore-scripts` | `RUNICBRIDGE026`. Commit `package-lock.json`, `pnpm-lock.yaml` or `bun.lock`, or set `RunicApplicationFrontendAllowUnlockedInstall=true` |
| `npm-shrinkwrap.json` only: `npm install` | `npm ci --ignore-scripts` |
| `RunicApplicationFrontendPackageManager` other than `npm`, `pnpm`, `bun` used npm silently | Warning `RUNICBRIDGE029` |

```sh
cd Frontend && npm install && git add package-lock.json
```

Details: 0.10.0 [Build properties and build errors](../eng/release/notes/0.10.0.md#build-properties-and-build-errors),
0.11.0 [Build properties](../eng/release/notes/0.11.0.md#build-properties).

## Views

Generated bridges are `internal sealed` in `Runic.Application.Views.Generated.Bridges`.
Code that constructs one, including tests through `InternalsVisibleTo`, adds the
namespace:

```csharp
using Runic.Application.Views.Generated.Bridges;

new RunicWindowTestHost<ShellViewModel>(shell, (t, c, vm) => new ShellBridge(t, vm, content: c));
```

| 0.9 | 1.0 |
| --- | --- |
| `BridgeProtocol.Version` 2; telemetry and testing `ErrorKind` `disconnected` for a released View | 4 (3 in 0.10 to 0.12; see [Views protocol 4](#views-protocol-4)); `released` (`RunicCallReply<T>.ErrorKind`, `RunicViewPublication.ErrorKind`, `RunicViewDriver.Mount`/`Unmount` messages) |
| `ObserveOn(ReactiveSchedulers.For(context))` added after a plain `command.Execute()` in a turn | Remove it: the result, `IsExecuting`, `CanExecute` and `ThrownExceptions` arrive on the turn's model context. Don't block a turn on them (it deadlocks) |
| CPU-heavy `MainThreadScheduler` work after `ConfigureAwait(false)`, in `Task.Run` or from a timer created in a turn | Runs on that turn's model context; move it to `TaskPoolScheduler` |
| Event 1042 logged at once for a fire-and-forget failure in a Bridge call | Logged when the outermost Bridge call ends; use `ObserveBridgeExceptions` where your code handles a bridged command's exception itself |
| Setter values and command arguments unlimited; checked writes, operation starts and interactions 64 KiB | All limited to the window's input limit, 1 MiB UTF-8 by default; raise `MaximumInputBytes` (`RunicWindowOptions`, `RunicDesktopHostOptions`, `RunicCsWebUiHostOptions`) if a page sends more. Also: numbers 4 096 characters, 64 awaited command calls per window, presentation and other identifiers 128 characters (mount tokens of 256 characters in 0.10 to 0.12) |
| A `ReactiveValidationObject` property message repeated at `[]` | `[]` holds only object-level rules; Toolkit object-level results that name a member appear once, at the member |
| A reply could arrive before the call's state frames on other Views | The reply waits up to 5 s for them |
| Views state sent to the page as a script | Sent as data on the connection's push channel, which `__runicBridge.onMessage` delivers (`__{route}Changed(state)` in 0.10 to 0.12) |

`IRunicWindowHost.Validate` and the Views.Desktop menu commands follow the menu
changes in [Desktop and hosts](#desktop-and-hosts).

Details: 0.10.0 [Views (.NET)](../eng/release/notes/0.10.0.md#views-net) and
[Testing](../eng/release/notes/0.10.0.md#testing); 0.11.0
[Behaviour changes](../eng/release/notes/0.11.0.md#behaviour-changes).

## Navigation

0.10 and 0.11 only add Navigation APIs (`RunicNavigator.IsBusy`, non-generic
`NavigationRegion.BackToAsync`/`ClearHistoryAsync`). Start a WPF application's
first page synchronously, so that a construction failure throws at startup:

```csharp
// 0.9: async void OnStartup … await Main.ResetAsync<HomeViewModel>();
Main.Start(NavigationTarget.Create<HomeViewModel>());
window.Show();
```

`RUNICNAV002` is a new warning. Details: 0.10.0
[Navigation](../eng/release/notes/0.10.0.md#navigation).

Tabs that each keep their own stack of pages need no tab models since 0.12. The
page owns the tab regions and a `NavigationSelection` among them
(`navigator.CreateSelection(this, [a, b])`), and WPF binds it with
`rn:NavigationSelector.Selection` instead of `rn:NavigationSelector.Region`.
Switching tabs then asks the pages of the tab left, and retiring the page or
closing the window asks every tab. Keep `NavigationSelector.Region` for
borrowed models without stacks of their own, such as settings pages. See
[Selecting tabs](../packages/dotnet/RunicArtifex.Navigation.Wpf/README.md#selecting-tabs).

## Desktop and hosts

### Availability

| 0.9 | 1.0 |
| --- | --- |
| `DesktopPlatform.IsEmbeddedWindowAvailable` | `DesktopPlatform.GetAvailability(options).Embedded.IsAvailable` |
| `DesktopPlatform.IsBrowserAvailable(browser, folder)` | `DesktopPlatform.GetAvailability(new() { BrowserFolder = folder }).GetPresentation(browser).IsAvailable` |
| `GetAvailability(folder[, linux])` | `GetAvailability(new DesktopHostOptions { BrowserFolder = folder, Linux = linux })` |
| `host.GetAvailability()` | `DesktopPlatform.GetAvailability(options)`, or `host.Validate(windowOptions)` for one window |
| `DesktopPlatform.GetLinuxEmbeddedBackends()` | `DesktopPlatform.GetAvailability().LinuxBackends` |
| `Capabilities == <flags>` | `HasFlag`: the set gains `Announcements` and, per OS, `State`/`FileDrop` |

### Surface and custom hosts

| 0.9 | 1.0 |
| --- | --- |
| `surface.RegisterCapability(…)`, `PresentationResult` | ViewModel commands and operations through Views (`Runic.Application.Views.Desktop`) |
| `surface.RunJavaScriptAsync(script)` | `await surface.ExecuteJavaScriptAsync(script + "; return '';")` (`ValueTask<string>`; call `.AsTask()` before `WaitAsync`) |
| `surface.NavigateAsync(url)`, `SendAsync`, `PresentationSession` | No public replacement; navigate with the window's content or through Views |
| `SubscribeConnectionEvents(invocation => …)`, `PresentationEventKind` | `SubscribeConnectionEvents(connection => …)` with `DesktopConnectionEvent`, `DesktopConnectionEventKind`; count pages with `ConnectionCount` |
| `IDesktopWindowHostFactory` and the custom host types behind `RUNICDESK100` | Stable; remove the suppressions. Hosts receive `DesktopWindowHostOptions.WebContent` and `AdditionalOrigins` |

### Menu bar

The menu bar uses the `Runic.Platform` menu model (see [Platform](#platform)).

| 0.9 | 1.0 |
| --- | --- |
| `Runic.Desktop.DesktopMenu(title, IReadOnlyList<…>)` | `Runic.Platform.DesktopMenu(title, ImmutableArray<DesktopMenuEntry>)`; write `[.. list]` for a list |
| `new DesktopMenuBarItem(title, "file.save")`, `DesktopMenuBarSeparator` | `new DesktopMenuItem(title, "file.save")`, `DesktopMenuSeparator` |
| `Runic.Desktop.DesktopMenuEntry`, `DesktopMenuRole`, `DesktopShortcut`, `DesktopShortcutModifiers` | Same names in `Runic.Platform` |
| `IDesktopMenuCommandTarget.CanExecute(string)`/`Execute(string)` | `CanExecute(DesktopMenuItem)`/`Execute(DesktopMenuItem)`; read `item.CommandId` |
| A declared `DesktopHostOptions.MenuBar` only in the page or on macOS | Shown natively in WebView2, GTK 3 and GTK 4 windows; the client area shrinks. Keep the old look with `DesktopWindowOptions.MenuBarPresentation = DesktopMenuBarPresentation.Page` (or `None`) |
| A GTK window always kept its bar | On X11 and KDE Plasma Wayland it moves into the global menu; `DesktopHostOptions.Linux = new() { GlobalMenu = false }` keeps it. Flatpak manifests need `--talk-name=com.canonical.AppMenu.Registrar` (manifests that `dotnet runic package flatpak` writes include it) |
| `Validate` reported `menu-bar-unsupported` for Windows and GTK | Only for `Native` windows without a bar, and for each OS's reserved shortcuts (Windows and Linux: Ctrl+Z/Y/X/C/V/A, Ctrl+Shift+Z, Alt+F4, F10) |
| A `Native` decorated GTK window's child was the web view | A vertical `GtkBox`; the web view is its last child |
| Browser accelerators (F5, Ctrl+P, Ctrl+F) on declared keys | The declared item runs unless the page calls `preventDefault()` |

Titles are 1–128 characters without NUL; command ids 1–64 ASCII letters, digits,
`.`, `_` or `-`, not starting with `runic.`. Anything else throws
`ArgumentException`. Views.Desktop menu commands receive the item's
`CommandParameter`; a throwing command target is logged as event 3014.

### Web content and browsers

Embedded windows (WebView2, WPF `RunicWebView`, WebKitGTK, WKWebView) keep the
page on the application. Restore the old behaviour per window:

```csharp
new DesktopWindowOptions
{
    WebContent = new()
    {
        ExternalNavigation = DesktopExternalNavigation.AllowInWindow, // links to other sites stay in the window
        AllowDownloads = true,                                        // downloads were allowed
        DevTools = true,                                              // DevTools outside Development
    },
};
```

- `target="_blank"` and `window.open` no longer open a second WebView; open
  windows from .NET.
- An installed browser launches `<surface>/_runic_launch/<code>`; a cross-site
  `AdditionalOrigins` entry (`localhost` for a `127.0.0.1` surface) gets no
  bootstrap in browser mode: use a same-site origin. The path
  `<surface>/_runic_launch/` is reserved.
- Surfaces send `frame-ancestors 'self'` and `X-Frame-Options: SAMEORIGIN`; a
  surface framed elsewhere gets no Bridge credential. WKWebView needs
  `MediaCapture` for camera and microphone.
- The page's Bridge closes at `pagehide` instead of `beforeunload`.
- Remove `'unsafe-eval'` from your Content-Security-Policy
  (`RunicDesktopHostOptions.ContentSecurityPolicy`) unless a page dependency or
  `ExecuteJavaScriptAsync` evaluates strings.

### Windows, drops and WPF

- A placement saved full-screen restores full-screen; Windows `IsFullScreen` is
  `true` after `SetFullScreenAsync(true)`; a macOS `Kiosk` window enters full
  screen; GTK 4 on X11 applies `X`/`Y`. The connection timeout counts from the
  page's first request.
- Same-origin iframe drops raise `FilesDropped`; macOS promised files arrive in
  `PromisedFiles` with possibly empty `Paths`; GTK reports the negotiated `Effect`.
- `RunicWebView.CreateWindowHostFactory()` is stable (remove `RUNICDESK100`);
  `WpfBridgeView` and `RunicViewHost` use the default web content policy.

### CS-WebUI

- A released View answers kind `released`, "This View was released."; calls are
  no longer serialized behind an admission gate.
- Update any copy of `runic-cswebui.js` kept outside `www/`: an older copy
  receives no state.
- A WebUI library you supply (`CSWEBUI_NATIVE_LIBRARY`) needs `efac0e24dd` or
  later and logs event 2101 once.

Details: 0.10.0 [Runic Desktop and GTK 4](../eng/release/notes/0.10.0.md#runic-desktop-and-gtk-4),
[Desktop and CS-WebUI hosts](../eng/release/notes/0.10.0.md#desktop-and-cs-webui-hosts),
[WPF](../eng/release/notes/0.10.0.md#wpf); 0.11.0
[Upgrading](../eng/release/notes/0.11.0.md#upgrading) and
[Behaviour changes](../eng/release/notes/0.11.0.md#behaviour-changes).

## Platform

### Menu model and status icons

`DesktopMenuItem` changes meaning: it was the abstract base of status icon
entries and is now the sealed command item. A `case DesktopMenuItem` written
against 0.9 still compiles but matches only commands. Keep a default arm: the
`DesktopMenuEntry` union and `DesktopMenuRole` are open.

```csharp
// 0.9
new DesktopMenuCommand("open", "Open window")
// 1.0: the title comes first
new DesktopMenuItem(Title: "Open window", CommandId: "open")
```

Both arguments are strings, so a call converted without swapping them compiles.
Name them as above. Since 0.14, `RUNICPLAT001` warns about a title that looks like
a command id (`"file.new"`) next to a command id that looks like a title or is not
a valid one, and its code fix swaps and names the arguments.

| 0.9 | 1.0 |
| --- | --- |
| `DesktopMenuItem` (base), `ImmutableArray<DesktopMenuItem>` in `DesktopStatusIconState.Menu` | `DesktopMenuEntry` |
| `DesktopMenuCommand.Id`, `.Label` | `DesktopMenuItem.CommandId`, `.Title` |
| `new DesktopMenuSubmenu(label, items)` | `new DesktopMenu(label, items)` |
| `activation.MenuItemId`, `new DesktopStatusIconActivation(kind, MenuItemId: …)` | `activation.CommandId`, `CommandId: …` |
| Command ids starting with `runic.` | Rename them (reserved) |

Status icon menus accept a repeated command id with different `CommandParameter`s;
more than 32 activations waiting for a slow `Activated` handler are dropped
(`status-icon-activations-dropped`).

### Launching and services

| 0.9 | 1.0 |
| --- | --- |
| `LaunchUriAsync(new Uri("ms-settings:…"))` threw | Opens Settings on Windows; `Unavailable(BackendUnavailable)` elsewhere. Only `ms-settings:<page>` is allowed |
| `mailto:` URIs with an `attach…` header | `ArgumentException` |
| `LaunchAsync(path, Open)` on scripts, installers, disk images, `.rdp`, `.theme` and similar | `Failed(PermissionDenied)`; use `Reveal` or `ChooseApplication` |
| `snapshot.Statuses["platform.uris.launch"]` and the other literals | `PlatformCapabilityIds.UrisLaunch` and its siblings (same values); code that compares the whole key set adds the new `platform.*` keys |
| WPF `AnnounceAsync` `Unavailable`; Flatpak/Snap secrets without Secret Service permission `Unavailable` | `Success`; stored through the Secret portal |
| Windows saves took the folder's inherited ACL | The replaced file's DACL |

Also newly working: MSIX login startup through the manifest's `StartupTask`,
locked BitLocker and APFS volumes (`IsLocked`, `MountAsync` is `Failed(Locked)`),
Windows optical eject, Linux trash `directorysizes`; UDisks2 `OptionNotPermitted`
is `Failed(InvalidData)`.

### Linux portal and D-Bus

- Notification activations that match no notification the process showed keep
  only `http`, `https` and `mailto` links and are untrusted (SEC-09, 0.11.0):
  another process on the session bus can send one, and one also arrives after a
  restart. In `IDesktopNotifications.Activated`, check
  `DesktopNotificationActivation.IsTrusted` before acting on `NotificationId`,
  `ActionId` or `ActivationUri`. When it is `false`, look the identifiers up in
  the application's own state and act only on what you find there; don't open a
  document, run an action or follow a link because an activation names it.
  Windows and macOS activations, and Linux activations of a notification the
  running process showed, are trusted.
- Portal diagnostics are logged at their `Severity`; some `status-icon-*`,
  `login-startup-*` and `desktop-application-*` codes become warnings.
- Exported D-Bus objects run at most 16 calls with 64 waiting
  (`LimitsExceeded`); override `DBusObject.MaxConcurrentCalls` for calls that
  wait for a user. Values nested deeper than 64 levels are `InvalidArgs`.

### Windows administration

| 0.9 | 1.0 |
| --- | --- |
| `TaskTrigger.StartBoundary`/`EndBoundary` (`string?`) | `DateTime?` (`Kind` selects target clock, UTC or local offset) |
| `ImmutableArray<byte>` security descriptors (`ShareSpecification`, `ShareSnapshot`, `ShareUpdate`) | `WindowsSecurityDescriptor.FromBinaryForm(bytes)` or `.FromSddl("…")`; `.BinaryForm`, `.ToRawSecurityDescriptor()` |
| `FirewallRuleSpecification.Protocol = 6` | `FirewallProtocol.Tcp`; other numbers `(FirewallProtocol)47` |
| `ServiceStatus.NativeAcceptedControls` | `ServiceStatus.AcceptedControls` (`ServiceAcceptedControls`) |
| `ActiveDirectoryClient.Create…Async` returned `Task` | `Task<ActiveDirectoryObjectIdentity>` (existing `await`s compile) |
| Remote WMI by IP address, NTLM fallback | Kerberos only: name the server by DNS or NetBIOS name |
| A firewall update could leave an unscoped inbound allow rule | `ArgumentException` |

Details: 0.10.0 [Platform and Runtime](../eng/release/notes/0.10.0.md#platform-and-runtime),
[Windows administration](../eng/release/notes/0.10.0.md#windows-administration),
[D-Bus](../eng/release/notes/0.10.0.md#d-bus); 0.11.0
[Behaviour changes](../eng/release/notes/0.11.0.md#behaviour-changes).

## Assets

`DevelopmentDirectoryAssetSource` is stable on Linux, Windows and macOS; remove
`RUNICASSETS001` suppressions and `OperatingSystem.IsLinux()` guards.

| 0.9 | 1.0 |
| --- | --- |
| `source.Refresh(ct)` | `await source.RefreshAsync(ct)` |
| `using IAssetWatch watch = source.StartWatching(options, ct);`, `watch.IsWatching` | `source.StartWatching(options);` and dispose the source to stop |
| Archives included `.git` and `.env*` | Left out at any depth (`RAS1002` for such an entry point); source maps warn `RAS1005`. `RunicAssetsDefaultExcludes=false` or `--no-default-excludes` restores the old contents |

Details: 0.10.0 [Assets](../eng/release/notes/0.10.0.md#assets), 0.11.0
[Assets](../eng/release/notes/0.11.0.md#assets).

## npm packages

Every `./experimental` entry of 0.9 is removed and its exports moved to the package
root (TS2307 or `ERR_PACKAGE_PATH_NOT_EXPORTED` otherwise). 0.18 adds new
`./experimental` entries for hosted regions (`defineHostedRegion`,
`RunicHostedRegion`): run the command below before you adopt them, since it
rewrites every `./experimental` import:

```sh
grep -rlE "@runic-artifex/[a-z-]+/experimental" src | xargs sed -i -E 's#(@runic-artifex/[a-z-]+)/experimental#\1#g'
# macOS: sed -i ''
```

| 0.9 | 1.0 |
| --- | --- |
| Telling "unavailable" from "invalid argument" by `BridgeError.message` | `BridgeError.reason` (`"unavailable"`, `"invalid-input"`; open); views-effect `ViewRejected.cause.reason` |
| Mock `failNext(route, { kind: "disconnected" })` | `bridge.disconnect()` |
| Mock or hand-written snapshot replies with `protocol: 2` or none | A `hello` reply with `protocol: 4` and `implementation`; see [Views protocol 4](#views-protocol-4) |
| A custom `IBridgeTransport` answering an unbound route `kind: "disconnected"` | The window's dispatcher answers `kind: "released"`, `message: "This View was released."`; a transport only implements `Serve` and `BroadcastAsync` ([Views protocol 4](#views-protocol-4)) |
| A hand-written `createLatestOperationController` wrapper in a component | `useLatestOperation()` (React, Vue, Svelte), `injectLatestOperation()` (Angular) |
| Generated client `Promise<<Name>Client>` | `Promise<<Name>Client & globalThis.Disposable>`; the `.d.ts` files need TypeScript 5.2 (`esnext.disposable`) |
| Vite `>=8.0.12 <9` | `>=8.3.3 <9` |

An operation start rejected as `unavailable` also sets `BridgeError.reason`, and
under `vite dev` with the plugin's development client the connection is observed
from page load.

Details: 0.10.0 [Views npm packages](../eng/release/notes/0.10.0.md#views-npm-packages-wire-and-generated-clients),
[Framework adapters](../eng/release/notes/0.10.0.md#framework-adapters-sveltekit-and-the-vite-plugin);
0.11.0 [Behaviour changes](../eng/release/notes/0.11.0.md#behaviour-changes).

## CLI tools

| 0.9 | 1.0 |
| --- | --- |
| `--output json` | `--format json` (`--output` stays a hidden alias until 2.0; `Runic.Create --output` is still the destination). Regenerate installed completion scripts |
| Tool-specific exit codes | 0 success, 1 failed or unavailable, 2 usage, 3 internal, 130 cancelled (the administration verifier keeps 0/1/2) |
| `Runic.Create` prompts disabled by redirecting standard output | Prompts on standard error: pass `--yes`, set `RUNIC_COMMANDLINE_NO_INPUT=1` or redirect standard input |
| `dotnet runic dev` with `runic()` in Vite | Needs `@runic-artifex/vite-plugin-runic` 0.11 or later; otherwise readiness times out with `RAPPDEV1007` |
| `dotnet runic doctor` failed on Node 26 | Warns; `--fail-on warn` also fails on the new checks |

An Angular frontend that declares the plugin adds the session proxy to its
`proxyConfig` file:

```js
// proxy.conf.mjs
import { runicDevSessionProxy } from "@runic-artifex/vite-plugin-runic";
export default { ...runicDevSessionProxy() };
```

Details: 0.10.0 [Command-line tools](../eng/release/notes/0.10.0.md#command-line-tools),
0.11.0 [Command-line tools](../eng/release/notes/0.11.0.md#command-line-tools).

## Templates

Existing projects are not rewritten. To match a new `runic-app` project:

- commit `packages.lock.json` (`RestorePackagesWithLockFile`) and the frontend
  lock file;
- drop `'unsafe-eval'` from the policy outside `Development`;
- replace `packaging/package.mjs` with `dotnet runic package` (`--packaging`
  copies its manifests as editable overrides; see the [packaging guide](packaging.md));
- for Angular, add `runicDevSessionProxy()` as above.

Projects created from the 0.9.0 template also take the 0.9.1 frontend
dependency updates ([0.9.1 notes](../eng/release/notes/0.9.1.md)). Details: 0.11.0
[Templates](../eng/release/notes/0.11.0.md#templates).

## From 0.11 to 0.12

0.12.0 changes behaviour on macOS, the supported macOS architectures and the
layout of macOS packages. No public API is removed, so code that compiled
against 0.11 compiles unchanged; outside macOS only file saves change. The
tables also apply to an application coming from 0.9.

### macOS quit and lifecycle

Every quit takes one path, also with no window open: Command and Q, Dock › Quit,
a script's quit Apple event, and logout, restart or shutdown. Runic asks
`DesktopHostOptions.ConfirmQuitAsync`, then each window's close guard in turn,
then cancels `host.ShutdownRequested` and closes the remaining windows; the quit
completes when the application's code returns. A refusal keeps the application
running and cancels a logout.

| 0.11 | 0.12 |
| --- | --- |
| Command and Q asked each window to close | `ConfirmQuitAsync`, the close guards, then `ShutdownRequested` is cancelled |
| Dock › Quit, scripts and logout ended the process from AppKit, skipping close guards and `ShutdownRequested` | The same path as Command and Q; they can be refused |
| A quit with no window open did nothing | `ShutdownRequested` is cancelled. Without a surface and without `HandlesShutdownWithoutWindow`, the process is then terminated |
| Save prompts in close guards only, never on logout | `ConfirmQuitAsync`, which also runs on logout, and on Ctrl+C, SIGTERM and SIGHUP when set (`DesktopQuitSource.Signal`, every OS) |
| A Dock click with no window did nothing | `DesktopHost.ReopenRequested` (`HasVisibleWindows`) |
| No Dock menu | `DesktopHostOptions.MacOS.DockMenu`, run through `host.MenuCommands` |
| `NSApp.delegate = …` | `DesktopHostOptions.MacOS.ForwardingApplicationDelegate`; Runic's delegate forwards what it does not handle. Setting `NSApp.delegate` loses open events, universal links, quitting, reopening and the Dock menu |

An application that keeps running behind a status icon, or that asks about
unsaved documents, moves to:

```csharp
var options = new DesktopHostOptions
{
    // 0.11: only the close guards asked, and never on Dock › Quit or logout.
    ConfirmQuitAsync = async (request, cancellationToken) =>
        !documents.HasUnsavedChanges || await documents.SaveAllOrAskAsync(request.Source, cancellationToken),
    // Keep running with no window open, and end on ShutdownRequested.
    HandlesShutdownWithoutWindow = true,
    // 0.11: NSApp.delegate = myDelegate (an Objective-C object).
    MacOS = new MacOSDesktopOptions { ForwardingApplicationDelegate = myDelegate },
};
return DesktopEventLoop.Run(options, async host =>
{
    host.ReopenRequested += (_, e) => { if (!e.HasVisibleWindows) OpenMainWindow(); };
    await RunUntilAsync(host.ShutdownRequested);
    return 0;
});
```

`DesktopEventLoop.Run` now runs AppKit's own loop (`[NSApp run]`) with Runic's
delegate instead of polling every 5 ms:

| 0.11 | 0.12 |
| --- | --- |
| Native callbacks and Runic's main-thread work ran between polls, in the default run loop mode only | In every mode, also while a menu tracks, a window resizes live or a modal panel runs: queued work can run while a menu or panel is open |
| `MacOSPlatformProvider.CreateOpenRequests` on the main thread before the first window or status icon, else `InvalidOperationException` | Under `DesktopEventLoop.Run`, on any thread at any time; open events that arrive earlier are kept (up to 64) and delivered in order. The launch's own open event arrives after the launch's arguments |
| `Run(Func<Task>)` created `NSApp` only when a service needed it | Always creates it on macOS |
| AppKit calls without a window needed a window's `InvokeNativeAsync` | `DesktopEventLoop.InvokeOnMainThreadAsync` |

### macOS window coordinates

Positions on macOS are points measured right and down from the primary
screen's top-left corner, as on Windows and Linux. The primary screen is the one
with the menu bar.

| 0.11 | 0.12 |
| --- | --- |
| `MoveAsync(x, y)`, `DesktopWindowOptions.X`/`Y`: the frame's bottom-left corner, measured up from the primary screen's bottom | The frame's top-left corner, measured down from the primary screen's top. `MoveAsync(workArea.X, workArea.Y)` puts the title bar below the menu bar |
| `DesktopWindowState.X`/`Y` and `Placement`: bottom-left, no `Origin` | Top-left, `Placement.Origin = DesktopCoordinateOrigin.TopLeft` |
| `DesktopMonitor.Bounds`/`WorkArea`: `Y` is the bottom edge | `Y` is the top edge; a monitor above the primary has a negative `Y`; the primary's `WorkArea.Y` is the menu bar's height |
| Saved placements | Nothing to do: a placement without `Origin` (`null`) opens where it did and is reported top-left from then on |
| `ResizeAsync` kept the bottom-left corner; the window grew upward | It keeps the top-left corner |

Positions the application computed itself, for example from `NSScreen` frames,
are flipped once, or marked as bottom-left so that Runic converts them:

```csharp
// 0.11: AppKit's bottom-left corner of the frame.
await window.MoveAsync(frame.X, frame.Y);
// 0.12: the top-left corner, measured down from the primary screen's top.
await window.MoveAsync(frame.X, primaryScreenHeight - (frame.Y + frame.Height));

// Or keep a stored bottom-left position and let Runic convert it when the window opens.
var placement = stored with { Origin = DesktopCoordinateOrigin.BottomLeft };
```

Windows and Linux ignore `Origin`; every built-in host writes `TopLeft`
(`"Origin":0` in JSON), which 0.11 readers ignore.

### macOS architectures and packaging

| 0.11 | 0.12 |
| --- | --- |
| `osx-x64` (Intel) publishes and packages | Not a Runic target: publish for `osx-arm64`. `dotnet runic package` refuses `osx-x64` with `RAPPPKG1004`, and `dotnet runic doctor --runtime osx-x64` fails `target-rid` |
| `dotnet runic package macos --runtime osx-arm64,osx-x64` built a universal bundle | Refused with `RAPPPKG1004`: every target takes one runtime identifier |
| Every published file in `Contents/MacOS` | Only Mach-O files; every other file moves to `Contents/Resources` with a relative symbolic link left in `Contents/MacOS`, and a folder without Mach-O files moves whole, leaving one link to the folder (a folder with Mach-O files stays and keeps only them; `www` moves to `Contents/Resources/www` without a link). `AppContext.BaseDirectory` lookups work unchanged; code that enumerates `Contents/MacOS` sees links. A script that copies into, signs or walks `Contents/MacOS` after `dotnet runic package` handles the links: it puts new non-code files in `Contents/Resources` (writing through a linked folder lands there anyway), copies the bundle with a tool that keeps links, such as `ditto`, signs the Mach-O files and not the links (the bundle's signature seals a link as a resource), and follows or skips links when it walks the folder |
| `.txt`, `.md`, `.png` and other system types exported as `<ApplicationId>.<ext>` with rank `Owner` | The system type with rank `Alternate`. Set `RunicMacFileTypeHandlerRank=Default` to ask to be the default handler, and `RunicMacFileTypeIdentifiers` (`.log=public.log`) for a type the built-in list does not know. Your own extensions stay exported with `Owner` |
| Nested libraries and executables left unsigned, or signing failed | Each is signed with the hardened runtime, deepest first; the bundle is verified with `codesign --verify --deep --strict` |
| No camera or microphone usage strings | `RunicMacCameraUsageDescription`, `RunicMacMicrophoneUsageDescription`; without them a page's `getUserMedia` fails with `NotAllowedError`, even with `MediaCapture` |
| No sandbox, no `.pkg` | Opt in with `--sandbox` (`RunicMacSandbox`), `--provisioning-profile`, `--pkg`, `--installer-sign` and `RunicMacApplicationCategory` |

An `Info.plist` or `entitlements.plist` override in `packaging/macos/` takes the
new fields where the project uses the matching options; an `Info.plist` override
without `{{UsageDescriptions}}` fails with `RAPPPKG1006` once a usage
description is set, as does an `entitlements.plist` override without
`{{Entitlements}}` that lacks a key `--sandbox` or `--provisioning-profile`
needs:

```xml
<!-- packaging/macos/Info.plist -->
  <key>NSHighResolutionCapable</key><true/>{{ApplicationCategory}}{{UrlSchemes}}{{DocumentTypes}}{{UsageDescriptions}}

<!-- packaging/macos/entitlements.plist -->
<dict>{{Entitlements}}
```

```xml
<PropertyGroup>
  <RunicMacCameraUsageDescription>Video calls show your camera.</RunicMacCameraUsageDescription>
  <RunicMacFileTypeHandlerRank>Default</RunicMacFileTypeHandlerRank>
</PropertyGroup>
```

A sandboxed application that sets `AllowDownloads` adds
`com.apple.security.files.downloads.read-write` to its entitlements override.

### macOS development bundle

`dotnet run`, `dotnet watch` and `dotnet runic dev` on macOS start
`obj/…/runic-macos/<AssemblyName>.app/Contents/MacOS/<AssemblyName>`, an ad-hoc
signed bundle, instead of `bin/…/<AssemblyName>`. Notifications, login startup,
open registration and the `Info.plist` URL schemes and file types work as in a
packaged application, and macOS keeps one set of permissions for the
development bundle and the shipped application. `AppContext.BaseDirectory` is
still the build output. To run the build output directly, as in 0.11:

```xml
<PropertyGroup>
  <RunicMacDevelopmentBundle>false</RunicMacDevelopmentBundle>
</PropertyGroup>
```

Launch profiles with `commandName: Executable` and IDEs that start the output
directly are unaffected.

### Saves and downloads

| 0.11 | 0.12 |
| --- | --- |
| Windows: replacing a file another program holds open without delete sharing was `CommitUnknown(IOError)` | `NotCommitted(ResourceBusy)`: the file was not replaced; try again later |
| A second `BeginWriteAsync` on a save lease was `Failed(ResourceBusy)` | Repeatable: a new write begins once the previous commit finished or its transaction was disposed; `Failed(ResourceBusy)` only while one is open |
| A commit compared the file with the selection | With the content the application last saw: the last committed write, or a document's last `OpenReadAsync`. After `NotCommitted(Conflict)`, read with `OpenReadAsync` and write again to overwrite |
| macOS App Sandbox: `platform.files.save` unavailable, `BeginWriteAsync` `Unavailable(AtomicReplaceUnavailable)` | Available: selections save through item replacement |
| A document editor kept the path and reopened it with `OpenFileAsync` and `SaveFileAsync` | `IFileDialogs.OpenDocumentAsync`/`SaveDocumentAsync` return one `IDocumentFileLease` that reads and saves repeatedly; `CreateBookmarkAsync` and `IDesktopFileBookmarks.OpenDocumentAsync` keep recent files |
| macOS window with downloads refused: an attachment WebKit can show was shown in the window | Cancelled, as on Linux. With `AllowDownloads` the file goes to Downloads, as in the other embedded windows |

A save loop that treated the second `BeginWriteAsync` as the end of the lease,
or `CommitUnknown(IOError)` on Windows as "maybe written", checks the new
outcomes:

```csharp
switch (await write.CommitAsync())
{
    case FileCommitResult.NotCommitted { Code: PlatformFailureCode.ResourceBusy }:
        // Windows: another program holds the file open; nothing was written.
        break;
    case FileCommitResult.NotCommitted { Code: PlatformFailureCode.Conflict }:
        // Another program changed the file: reload, or read and write again to overwrite.
        break;
}
```

Details: 0.12.0 [Upgrading](../eng/release/notes/0.12.0.md#upgrading),
[Behaviour changes](../eng/release/notes/0.12.0.md#behaviour-changes) and
[Breaking changes](../eng/release/notes/0.12.0.md#breaking-changes).

## From 0.12 to 0.13

0.13.0 replaces Views protocol 3 with protocol 4, the protocol that 1.0 keeps,
and turns on spell checking in Linux windows. Generated code changes with the
protocol; application code changes only where it implements or calls the host
bridge or a transport itself, uses the untyped mock or `InMemoryBridgeTransport`
directly, or reads `TimeSpan` text. The tables also apply to an application
coming from 0.9.

### Views protocol 4

Update every Runic NuGet and npm package to 0.13.0 together, rebuild so the
generated clients, bridges and mocks are regenerated, and reload open pages. A
page and a host of different protocol versions do not connect: a cached 0.12 page
reports a `protocol` diagnostic ("The .NET host uses Views protocol 4, but this
client implements protocol 3 …") and its calls fail.

| 0.12 | 0.13 |
| --- | --- |
| Views protocol 3: one host route per member (`counterSetStep`), a `Snapshot` and `Mount`/`Unmount` per View, `__{route}Changed` pushes, long-poll routes for operations, interactions and the menu bar | Protocol 4: one request endpoint and one push channel per connection, a `hello` handshake, `open`/`close`, frames with member changes, replies that name a revision, `watch` pushes. Nothing to change in code that uses generated clients |
| `TimeSpan` values as `"1.02:03:04.5000000"` (.NET `c` format) | ISO 8601 durations, `"P1DT2H3M4.5S"`, `"PT0S"`, `"-PT1.5S"`. The TypeScript type stays `string`: parse it with `Temporal.Duration.from` or your own code, and update stored or compared strings |
| A custom `IBridgeTransport` with `Bind`/`BindAsync`/`Publish`, `IAsyncBridgeTransport` or `IBridgeUtf8Transport` | `Serve(IBridgeRequestHandler)` and `BroadcastAsync`, plus `IBridgeConnectionTransport.SendAsync` if the transport can address one connection; report closed connections with `ConnectionClosed`. See [Custom window hosts](../packages/dotnet/RunicArtifex.Application.Testing/README.md#custom-window-hosts) |
| Code that reads `IBridgeArguments` | Removed; generated descriptors read the request's JSON value |
| A custom `__runicBridge` or a test double with `call(name, …args)` and `onReconnect`, or code that wraps the host's `__runicBridge`, such as a wrapper that intercepts or logs its `call`s | `request(message): Promise<string>`, `onMessage(listener)` and the now required `onConnectionChange(listener)` ([Host bridge](../specs/application/README.md#host-bridge-page)). A wrapper wraps `request`, `onMessage` and `onConnectionChange` instead of `call`, and passes each through: a 0.13 client never calls `call`, so a wrapper of `call` sees nothing |
| A copy of `runic-desktop-views.js` or `runic-cswebui.js` kept outside the web content | Take the 0.13 copy; a 0.12 copy speaks protocol 3 |
| `snapshot` changed only after .NET confirmed a setter | It shows the setter's value at once, until the state that includes the edit arrives. A failed setter rejects and the member returns to .NET's value. Await the setter's promise where the page needs .NET's confirmation, such as a "Saved" indicator |
| A text input bound to state with `(input)="client.setName(…)"`, or a command per key | It keeps working with a setter. Prefer `injectTextField` ([Angular](../packages/web/angular/README.md#text-inputs)) or `useTextField` ([React](../packages/web/react/README.md#text-inputs-usetextfieldview-read-write-options), [Vue](../packages/web/vue/README.md#text-inputs-usetextfieldview-read-write-options), [Svelte](../packages/web/svelte/README.md#text-inputs-usetextfieldview-read-write-options)) for coalescing and keeping the draft after an error, a setter rather than a command per key, and don't disable the field on its own busy state ([Text inputs](../packages/web/views/README.md#text-inputs)) |
| `BridgeFailureDetail.type` is `string` | `string \| undefined` |
| `BridgeError.route` such as `counterIncrement` | The View route, such as `counter` |
| `BridgeOperationUncertainError.contract` `{ViewModel}:{fingerprint}:{route prefix}` | `{view}:{fingerprint}`; `route` is separate |
| An operation started by 0.12 and recovered after the upgrade | `unknown`: every contract fingerprint changes (`runic-bridge-contract-v5`) |
| The `version` diagnostic for any producer | Only for `Runic.Application.Views`; another producer is identified by `implementation` in `hello` |
| Telemetry `runic.bridge.route` holding a host route such as `editorSetTitle` | The View route (`editor`), with the member in `runic.bridge.member`; `runic.bridge.frame` is `state`, `frame` or `failure` |
| Content of a parent View presented at the parent's first change | Presented once a client read the parent's state (`open` or `snapshot`): a route publishes nothing before its first state |
| A page that calls the menu bar routes (`__runicMenuBarWatch`, `__runicMenuBarInvoke`, `__runicMenuBarWait`) itself | Menu bar page protocol 2: requests to the reserved route `runic.menu-bar` and `menu-bar` pushes ([menu-bar-page.md](../specs/desktop/menu-bar-page.md)); `createMenuBarController` does this |
| Code that compared `BridgeWire.EncodeCanonical` output with stored strings | RFC 8785 (JCS): numbers as IEEE doubles written as ECMAScript does, minimal string escaping. `0.1` and `0.10000000000000000001` are one value; `1e400` and invalid Unicode throw `FormatException` |

Generated TypeScript (`@runic-artifex/views/generated`, `/generated/wire`) and
generated C# descriptors change shape; regenerate rather than edit them. The
wire decoders `guid`, `dateOnly`, `timeOnly` and `dateTimeOffset` are now
`uuid`, `localDate`, `localTime` and `offsetDateTime`, and `float32` is new.

### Mocks and tests

The untyped mock (`@runic-artifex/views/mock`) answers protocol-4 requests,
addressed by request kind and member wire name instead of route suffixes.
Generated typed mocks (`mock<Name>(bridge, definition)`) keep their definitions.

| 0.12 | 0.13 |
| --- | --- |
| `bridge.view("counter", { routes: { Increment: state => … } })` | `bridge.view("counter", { commands: { increment: state => … } })` |
| `routes: { SetName: (state, value) => … }` | `set: { name: (state, value) => … }`; without a handler a `set` applies the value |
| `routes: { CanIncrement: () => false }` | `can: { increment: () => false }`, or `canIncrement: false` in the state |
| `bridge.route(name, handler)` for any other route | `bridge.intercept(request => reply \| undefined)` and `bridge.push(message)` |
| `bridge.failNext("counterIncrement", failure)` | `bridge.failNext({ route: "counter", kind: "command", member: "increment" }, failure)`, or `view.failNext({ kind, member }, …)`; typed mocks keep `failNext(method, …)` |
| `bridge.calls` with route names such as `editorSave` | `MockCall { kind, route, member, message }` with wire member names: `{ kind: "command", route: "editor", member: "save" }`. Typed mocks' `calls` hold the same objects |
| Typing tests against an instant mock | `createMockBridge({ latency: "slow", reorderRequests: true })` and key-by-key typing ([Typing in tests](../packages/web/views/README.md#typing-in-tests)) |
| `InMemoryBridgeTransport.Call("counterSetStep", new BridgeTestArguments(Int64Value: 5))`, `CallAsync`, `Routes` | `host.Root.Set(vm => vm.Step, 5)` and the other `RunicViewDriver` calls, or `transport.Request("""{"kind":"set","route":"counter","member":"step","value":5,"edit":1}""")` after a `hello` |
| `InMemoryBridgeTransport.TakePublications()`, `RunicPublicationKind.Delta` | `TakeMessages()` (`RunicBridgeMessage(Json, ConnectionKey)`) on the transport, the drivers' `TakePublications()`; `RunicPublicationKind.Frame` with `Sets`, `Texts` and `Fields` |
| `RunicViewDriver.Mount(token)`/`Unmount(token)` | `Mount(presentation)`/`Unmount(presentation)` send `open`/`close` |
| `RunicCallReply.State` from the reply | Read with a `snapshot` after the reply, which carries `Revision`, `Released` and `Superseded` |

### Spell checking and windows

| 0.12 | 0.13 |
| --- | --- |
| Linux (GTK 3 and GTK 4) windows never checked spelling | They check `spellcheck` fields by default, as WebView2 and WKWebView did. Set `DesktopWindowOptions.SpellChecking = false` for the 0.12 behaviour, for example in an editor that draws its own marks |
| Spelling languages: the platform's choice | `DesktopHostOptions.SpellCheckingLanguages` (BCP 47, for the whole application) and `DesktopHost.SetSpellCheckingLanguagesAsync`. Linux uses enchant dictionaries, falling back to the user's locale variables; macOS sets `NSSpellChecker`'s language for one language and identifies the language automatically for several; Windows ignores them (`window-option-unsupported`, WebView2 uses `DesktopWindowOptions.Language`). A language without a dictionary is reported as `spell-checking-dictionary-missing` |
| A Nix-packaged application had no dictionaries | `buildRunicApplication { spellingDictionaries = with pkgs.hunspellDicts; [ en_US de_CH ]; }` (`desktop` and `desktop-gtk4` hosts) |
| GTK 4 on X11: a restored `DesktopWindowPlacement` opened where the window manager placed it, a maximized one restored there, and KWin positions drifted by the frame | The window opens at the saved position, a maximized placement restores to its saved bounds, and the reported position is the frame's top-left corner. Saved placements need nothing. On Wayland the position is still ignored |

An application that opens its Windows through `RunicDesktopHost` turns the
checker off for every Window through the host options, starting from the
host's defaults:

```csharp
return RunicDesktopHost.Run(services, new DesktopHostOptions(), new RunicDesktopHostOptions
{
    WindowOptions = RunicDesktopHost.DefaultWindowOptions with { SpellChecking = false },
}, async host =>
{
    await using var window = await host.OpenWindowAsync<MainWindow>();
    await window.WaitForCloseAsync();
    return 0;
});
```

An application that brings its own spell checker, such as an editor that draws
its own marks, turns the native checker off in those windows, so that the two
do not both mark words. Off means `spellcheck="false"` on each document's
`<html>`, which the fields inherit; an element with its own
`spellcheck="true"` is still checked by the native checker, so leave the
attribute off the editor. See
[Spell checking](../packages/dotnet/RunicArtifex.Desktop/README.md#spell-checking).

Details: 0.13.0 [Breaking changes](../eng/release/notes/0.13.0.md#breaking-changes),
[Behaviour changes](../eng/release/notes/0.13.0.md#behaviour-changes) and
[Added](../eng/release/notes/0.13.0.md#added).

## From 0.13 to 0.14

### Validation and DynamicData

| 0.13 | 0.14 |
| --- | --- |
| An empty validation message crossed as `""`. | It crosses as `Invalid value.`, in `validation` and in `…Errors`. Give the rule a message if the page shows another text. |
| A hand-written `ViewModelBridge<T>` subclass called the constructor ending in `collections`. | The constructor has a last optional `validationReader` parameter; existing calls compile. |

### Text splices and the handshake

0.14.0 adds the Views protocol feature `text-splice/1` and lets a page send its first requests with `hello`. Views
protocol 4 does not change: features are negotiated in `hello`, so a 0.13 page and a 0.14 host still connect and use
whole values. Update every Runic NuGet and npm package to 0.14.0 together and rebuild so that the generated clients,
bridges and mocks are regenerated.

| 0.13 | 0.14 |
| --- | --- |
| A setter or frame of a long `string` member carried its whole value, about 100 KB each way per keystroke at 100,000 characters | Splices of the changed characters ([Long text: splices](../packages/web/views/README.md#long-text-splices)). Nothing to change; `snapshot` still holds whole strings and the C# setter still receives the whole value |
| An operation started by 0.13 and recovered after the upgrade | `unknown`: every contract fingerprint changes (`runic-bridge-contract-v6`) |
| A request before `hello` (`InMemoryBridgeTransport.Request`, the mock Bridge, a custom producer test) answered `no-hello` at once | It waits up to 5 seconds for a `hello` and is admitted after it. Send the `hello` first, or advance a fake clock (`WindowContentSessionOptions.TimeProvider`, the mock's `scheduling: "manual"`) to get `no-hello`. A `receive` still answers at once |
| A test double for `__runicBridge` saw `open` only after it answered `hello` | `open` can arrive before the `hello` reply; answer them in the order a producer would. A double that answers a request sent with the `hello` with `no-hello` gets it again after the `hello` |
| Tests that asserted a refused producer received no `open` | The `open` sent with the `hello` reaches it; nothing is sent after the refusal |
| `RunicViewPublication` without splices | `Splices` (`RunicTextSplice`) on frames of connections that list `text-splice/1`; `InMemoryBridgeTransport`'s own `hello` lists no features, so driver tests keep `Sets` |
| Event 1019 `BridgeRequestBeforeHello` for every request before `hello` | Only for a request answered `no-hello` |

Details: 0.14.0 [Text splices and requests with `hello`](../eng/release/notes/0.14.0.md#text-splices-and-requests-with-hello-p1).

### Testing

| 0.13 | 0.14 |
| --- | --- |
| `driver.Snapshot()`, `Set`, `Write`, `Start`, `Mount`, `View`, `Track` and `transport.Request` in a suite that runs tests in parallel | `await driver.SnapshotAsync()`, `SetAsync`, `WriteAsync`, `StartAsync`, `MountAsync`, `ViewAsync`, `TrackAsync` and `RequestAsync`. The synchronous methods still work, but block a thread-pool thread per test while the window's asynchronous work needs the pool. |
| `ExecuteAsync(vm => vm.RenameCommand, """{"title":"Groceries"}""")` | `ExecuteAsync(vm => vm.RenameCommand, new RenameInput("Groceries"))`; for a string input name the type: `ExecuteAsync<string>(vm => vm.SearchCommand, "milk")`. |
| `SetJson(vm => vm.Filter, json)` for a DTO, list or union | `SetAsync(vm => vm.Filter, filter)`. |
| Parsing each `RunicBridgeMessage.Json` for its route | `message.Route` and `message.Kind`. |
| Registering a hand-built ViewModel so `RunicWindowTestHost.Create` resolves it | `RunicWindowTestHost.Create(services, viewModel)`. |
| `<RunicApplicationFrontendGenerationEnabled>false</…>` in a console test runner that references `Runic.Application.Testing` | Remove it, unless the project sets another property that requires generation. |

### Windows

| 0.13 | 0.14 |
| --- | --- |
| `((RunicDesktopHost)host).OpenWindowAsync<TWindow>(options, activation)`, or a separate `RunicDesktopHost` parameter, to open with a launch's activation context | `host.OpenWindowAsync<TWindow>(options, activation)` on any `IRunicWindowHost`. |
| A singleton that hands a value to the next Window's ViewModel, guarded by a semaphore | `windows.OpenWindowAsync<TWindow, TParameter>(parameter)`, and `IRunicWindowParameter<TParameter>` in the ViewModel's constructor. |

### Removed types

From 0.14 to 0.22, a type removed in 0.9 or 0.13 that the code still named failed
with `CS0619` and its replacement instead of `CS0246`. 0.23 removed these error
tombstones ([From 0.22 to 0.23](#from-022-to-023)): such code now fails with
`CS0246` (type not found). The replacements:

| Removed | Use |
| --- | --- |
| `[assembly: RunicBridgeJsonIgnore]` (0.9) | Delete it; add `[assembly: RunicIncludeJsonIgnored]` to keep `[JsonIgnore]` members |
| `RunicReactiveSchedulerProvider`, `IRunicReactiveSchedulerProvider` (0.9) | `ReactiveSchedulers.For(context)`, `ReactiveSchedulers.InstallMainThreadScheduler(loggerFactory)`, `IReactiveSchedulerProvider` |
| `INativePickerOwner` (0.9) | `INativeWindowOwner` |
| `IAsyncBridgeTransport`, `IBridgeUtf8Transport` (0.13) | `IBridgeTransport.Serve` and `BroadcastAsync`, `IBridgeConnectionTransport.SendAsync` |
| `IBridgeArguments` (0.13) | Rebuild: generated descriptors read the request's JSON value |
| `BridgeTestArguments` (0.13) | The `RunicViewDriver` methods, such as `SetAsync` and `ExecuteAsync(command, input)` |

A page that still calls the host's `__runicBridge.call(name)`, the protocol-3 API, now
gets one console warning that points to `__runicBridge.request`.

### Nix and the toolchain

| 0.13 | 0.14 |
| --- | --- |
| A package installed its own `share/mime/packages/<ApplicationId>.xml` (with `magic` or `sub-class-of`) in `postFixup`, after `buildRunicApplication` replaced it with a definition by extension | Install it in `postInstall`: the builder keeps it, and fails when it lacks a type of `RunicApplicationFileTypes` ([File types and URL schemes](../nix/README.md#file-types-and-url-schemes)) |
| One build per out-of-date `frontend.hash` or `dotnetTools.hashes` entry | `nix run .#<package>.fixedOutputHashes` prints them all ([Fixed-output hashes](../nix/README.md#fixed-output-hashes)) |
| .NET SDK 10.0.401 or Bun 1.4.2 built without a word | Warning `RUNICBRIDGE033`; `dotnet runic doctor` already failed. Install SDK 10.0.404 and Bun 1.4.4 or later, or add the code to `NoWarn` while nixpkgs still packages the older ones |

### Client notifications

| 0.13 | 0.14 |
| --- | --- |
| `subscribe` listeners ran once per frame, while the WebSocket message was handled, and `snapshot` changed with each frame | Once per animation frame with the newest state (a timer while the page is hidden); `snapshot` is the state listeners last received ([Notifications](../packages/web/views/README.md#notifications)). Code that counted notifications or logged every intermediate state sees only the newest. Several Views' changes can now reach the DOM in one task, so a `MutationObserver` callback can see records of elements that the same update removed. A setter's value and the result of an awaited call are still delivered at once |
| `snapshot` read right after a frame arrived, outside an awaited call | It can be up to one frame behind until the next animation frame; await the call whose result you need, or read the state in `subscribe` |
| A test double for `__runicBridge` saw subscribers notified during its `onMessage` call | Notified at the end of the task in an environment without `requestAnimationFrame` (Node, bun), or at the next animation frame where one exists (jsdom, happy-dom, browsers). The mock Bridge still delivers each push at once, and its `flush()` delivers the rest |
| A CS-WebUI page without its own `webui.setEventCallback` showed WebUI's "Connection with the backend is lost" banner | No banner: `runic-cswebui.js` installs an event callback, and WebUI shows the banner only without one. Show the connection state yourself, from `__runicBridge.onConnectionChange` or the Views connection-state stream ([Connection state](../packages/web/views/README.md#connection-state)) |

Details: 0.14.0 [Client and host performance](../eng/release/notes/0.14.0.md#client-and-host-performance-t2).

### Fields

0.14.0 adds a field API for every frontend framework and member type, over the generated `{View}Fields`
descriptors ([Fields](../packages/web/views/README.md#fields)). Text fields bound with `useTextField`,
`injectTextField` or `createTextFieldController` keep working; check the receipts row if their `write` is a checked
write.

| 0.13 | 0.14 |
| --- | --- |
| `useTextField(view, state => state.title, (client, value) => client.writeTitle(value, …))`: a `rejected` or `conflict` receipt resolved like a success and dropped the draft | The draft stays and `error` is a `FieldError` (`rejected`, `conflict`); `committed-with-error` sets `error`, and the receipt's `validation` is `errors`. Code that read the receipt itself to show an error can read `error` instead |
| Tests that compared the whole text field state, `{ value, editing, error }` | The state also has `text`, `errors` and `conflict` |
| A number or choice member bound through a command or a hand-made computed (`useCommand(value => client.setStep(value))`) | `useField(view, CounterFields.step)`: React `inputProps`, Vue `v-model="step.value"`, Svelte `{@attach step.attach}`, Angular `injectField` or `[runicField]` |
| App-local form adapters (Reactive Forms bridges, Svelte function bindings) | `[runicField]` from `@runic-artifex/angular/forms` with `[formControl]`, Signal Forms' `runicFieldModel` and `validateRunicField`; Svelte `useField` |
| Native `change` events or a hand-written debounce to write after a pause and on blur | `useField(view, field, { commit: "pause", delay })`; `await field.commit()` before a command that depends on the field, such as Save; it resolves with the field's state, so Save can skip a failed write |
| Showing `{name}Errors` or `validation.errors` next to an input by hand | The field's `errors` |

Details: 0.14.0 [Frontend field API](../eng/release/notes/0.14.0.md#frontend-field-api-f1).

### Dialogs, launcher and message boxes without a window

| 0.13 | 0.14 |
| --- | --- |
| Importing or exporting a file was impossible after the embedded window fell back to the installed browser (`OwnerUnavailable`) | `new OpenFileOptions(OwnerPolicy.PreferOwner)` (and `SaveFileOptions`, `OpenDirectoryOptions`) shows an unowned dialog there; owned windows are unchanged |
| A fallback window's `platform.files.open` and the other file capabilities were `OwnerUnavailable` | They describe the unowned dialogs of `PreferOwner` and can be `Available`; check `platform.dialogs.owned` for `RequireOwner` calls, or `platform.dialogs.unowned` |
| Code that treated `(OwnerPolicy)1` as undefined | It is `OwnerPolicy.PreferOwner` |
| `Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })`, `xdg-open` or a window's launcher borrowed from some window, to open a URI or reveal a file without a window | `IApplicationPlatformServices.FileLauncher` from the container, or `DesktopPlatformServices.ForApplication().FileLauncher`, with the launcher's URI policy and `PlatformResult` |
| A browser-fallback window's `IDesktopFileLauncher` reported `OwnerUnavailable` | It launches through the application's launcher until the window closes |
| `MessageBoxW` (or the platform's equivalent) P/Invoked for an error before any window exists | `ForApplication().MessageBoxes.ShowAsync(new DesktopMessageBox(text) { OwnerPolicy = OwnerPolicy.PreferOwner })`, or `IApplicationPlatformServices` from the container |
| A browser-fallback window's `platform.messageBoxes` was `OwnerUnavailable` | It describes the unowned boxes of `PreferOwner`; `RequireOwner` boxes still report `OwnerUnavailable` |

Details: 0.14.0 [Platform: dialogs, launcher and message boxes without a window](../eng/release/notes/0.14.0.md#platform-dialogs-launcher-and-message-boxes-without-a-window-a2).

### Navigation hooks under RunicModelContext

| 0.13 | 0.14 |
| --- | --- |
| With `RunicModelContext`, factories, guards, initialize, resume and arrival hooks and owned `Dispose` ran on the thread pool, outside turns | They run in the model context, each starting in a turn of its own, as with WPF's `DispatcherModelContext`. Set page state directly in the hook; `ModelContext.InvokeAsync` still works and runs inline. Don't block in a hook (`Wait()`, `Thread.Sleep`, synchronous I/O); await |
| A wrapper around `RunicModelContext` that implemented `IRunicModelHookScheduler` by posting the hook as a turn | Remove it; `RunicModelContext` does this itself |
| Content a factory returned for a rejected initial target was disposed before `CreateRegion` threw | It is disposed asynchronously; `WhenIdleAsync` waits for it |

Details: 0.14.0 [Navigation hooks on the model turn](../eng/release/notes/0.14.0.md#navigation-hooks-on-the-model-turn-a2).

### Connections

| 0.13 | 0.14 |
| --- | --- |
| A client connected by `useView`, `injectView` or `createViewController` was disposed, and its route closed, as soon as its component unmounted or its source changed | It stays connected for `keepAlive` milliseconds (2000 by default) and the next binding that follows the same connector takes it over ([Client lifetime](../packages/web/views/README.md#client-lifetime)). Tests that assert the route closes at unmount pass `{ keepAlive: 0 }` or wait for the period. The takeover also crossed tests: before 0.21, the next test's binding of the same View took over the client of the previous test's mock Bridge. Since 0.21 a kept client is taken over only on its own Bridge, so a new mock Bridge per test isolates the tests; a suite with one Bridge calls `releaseKeptViews()` after each test |
| `String(error)` in a status line ("BridgeError: …") | `describeBridgeError(error)`; `isBridgeError(error, "released")` instead of `error instanceof BridgeError && error.kind === "released"` |
| An app-local `bindTextInput` or `field-input.ts` for plain TypeScript pages | `bindField(element, client, EditorFields.title, options)` and `commitFields(...)` from `@runic-artifex/views` |
| SvelteKit: `runicDevSession()` in `vite.config.ts` | `runic({ html: false })`, and `import "@runic-artifex/vite-plugin-runic/client";` in `src/hooks.client.ts`, for the timeline and the stale-input warning |
| Angular: `runicDevSessionProxy()` only confirmed the dev session | It also receives the development client's reports; load it from `main.ts` with `if (typeof ngDevMode === "undefined" \|\| ngDevMode) await import("@runic-artifex/vite-plugin-runic/client");` |
| A tool that read `/__runic/state` from the Angular proxy expected 204 | 200 with the state JSON |

Details: 0.14.0 [Frontend connections and DX](../eng/release/notes/0.14.0.md#frontend-connections-and-dx-f2).

### CLI tools

The SDK tools are built with Runic Command Line 0.11.0. Exit code 2 now means
that the command line is wrong; a failure on what the command found exits 1.

| 0.13 | 0.14 |
| --- | --- |
| A missing or ambiguous project (`RAPPDEV1002`), a project MSBuild cannot evaluate (`RAPPDEV1003`), a missing program (`RAPPDEV1004`), an invalid Views Window project (`RAPPDEV1005`), a failed Window rebuild in `dev` (`RAPPDEV1006`), `--no-restore` without packages (`RAPPDEV1008`) or a missing Window entry (`RAPPDEV1009`) exited 2 | They exit 1. Test 1, or read `fault.code` from `--format json` |
| An existing `size --report` (`RAPPSIZE1003`), an invalid package identity (`RAPPPKG1001`) or missing Flathub sources (`RAPPPKG1007`) exited 2 | They exit 1; `package flathub` with neither or both of `--git-commit` and `--git-tag` still exits 2 |
| The packer's missing source directory (`RAS1001`) and a non-empty `runic-create` destination (`RCREATE003`) exited 2 | They exit 1 |
| Human standard error read `RAPPDEV1002: The selected project does not exist.` | It reads `The selected project does not exist.`, then the `Help for RAPPDEV1002` line; a usage error adds the usage line and the help command. Compare the message, or `fault.code` in JSON output |

Details: 0.14.0 [Runic Command Line 0.11.0 in the SDK tools](../eng/release/notes/0.14.0.md#runic-command-line-0110-in-the-sdk-tools-l1).

## From 0.14 to 0.15

### Views protocol

0.15.0 adds the Views protocol features `presentation-epoch/1` and `presented/1`. Views protocol 4 does not change: a
0.14 page and a 0.15 host still connect and behave as in 0.14. Update every Runic NuGet and npm package to 0.15.0
together and rebuild so that the generated clients are regenerated.

| 0.14 | 0.15 |
| --- | --- |
| A presentation number in state, stamped on the root and every page and compared in each command, so that a late Next or Back does nothing | `[RunicPresentationScoped]` on the command and `RunicPresentation.Renew(this)` where the page changes; a call from an earlier page resolves without running ([Commands scoped to their page](../packages/dotnet/RunicArtifex.Application.Views/README.md#commands-scoped-to-their-page)) |
| A `UiRendered(id)` command called from the page after the next animation frame | `await RunicPresentation.WaitForPresentedAsync(viewModel, timeout)` |
| A close token and a close-acknowledged command with a timeout of its own | `CloseAsync(timeout)` waits for the page's acknowledgement within its timeout (at most 5 seconds); read `RunicWindowCloseResult.PagesAcknowledged` |
| A `switch` over `BridgeConnectionState` with `connecting`, `connected`, `reconnecting` and `lost` | Handle `"closed"` too: the application closed the window. It stays `closed` when the connection then drops |
| A kept client of content presented again showed its old state until `refreshPresentation` read it | The Bridge pushes the content's state when its presentations resume |
| A test that expected no push after `Main = b; Main = a` | A `state` push of the resumed content route |

Details: 0.15.0 [Views protocol (V5)](../eng/release/notes/0.15.0.md#views-protocol-v5).

### Navigation

| 0.14 | 0.15 |
| --- | --- |
| A retained result entry whose caller cancelled, or that called `DismissAsync` while covered, was resumed by the Back of the entry above it, showing its answered question again | That Back retires it too and resumes the entry below it; a return from a result entry may leave the region empty. Code that waited for the dismissed dialog to reappear and then called its `CompleteAsync`/`DismissAsync` to leave it can drop that step |
| A page with tabs kept an application-defined `CanLeaveTabAsync()` beside its pages' departure guards, to ask the shown tab before a push covered the page or before work that dropped the tabs | `NavigationRegionOptions.AskOnParentRetain` on the tab regions for the push; `tab.ConfirmDepartureAsync(kind, onConfirmed)` for work outside navigation. Delete the second interface |
| An application kept its own prompt stack beside a dialog region, because `Supersede` dropped the first prompt and `RejectWhileBusy` the second | `new NavigationRegionOptions { Admission = NavigationAdmission.Queue }`: prompts stack above each other in order ([Queueing requests](../packages/dotnet/RunicArtifex.Navigation/README.md#queueing-requests)) |

Details: 0.15.0 [Navigation (N1)](../eng/release/notes/0.15.0.md#navigation-n1).

### Embedded frontends

| 0.14 | 0.15 |
| --- | --- |
| A CS-WebUI application with `RunicApplicationFrontendDelivery=Embedded` built as `Files` with `RUNICBRIDGE030`. | It embeds the frontend and serves it from the assembly; the output has no `www/`. Remove the property to keep `www/`. |
| A CS-WebUI application embedded its frontend itself and extracted it to a temporary folder for `SetRootFolder`. | Set `RunicApplicationFrontendDelivery=Embedded`, or `RunicCsWebUiHostOptions.Assets` for an archive of its own, and remove the extraction code and any overrides of Runic's copy targets. |
| An `IAssetSource` wrapper that filtered an archive's manifest by a folder prefix. | `archive.Subdirectory("folder")`. |

Details: 0.15.0 [Embedded frontends](../eng/release/notes/0.15.0.md#embedded-frontends-h1-726-730).

### Startup

| 0.14 | 0.15 |
| --- | --- |
| `AssetArchive.ReadEmbedded` failed at load when an asset of the embedded archive did not match its SHA-256 digest | It checks the manifest and the ZIP directory at load and leaves the digests to the build, which checks every archive it packs and, with `RAS2006`, every `RunicAssetsEmbeddedArchive`. An asset whose length or ZIP entry is wrong fails when it is opened. Call `await source.ValidateAsync()` to check every digest at run time, for a resource that another build step embedded |
| An archive file loaded with `AssetArchive.Read` or `ReadAsync` | Unchanged: every asset is checked before they return |
| A `RunicAssetsEmbeddedArchive` that was not a valid archive built and failed at run time | The build fails with `RAS2006`; pack the archive again |
| A publish with `-p:PublishReadyToRun=true` failed with `NETSDK1191`, or a workaround passed the property to the application project only (`CustomAfterMicrosoftCommonTargets`) | It publishes; remove the workaround. ReadyToRun is recommended for framework-dependent and self-contained publishes ([Packaging](packaging.md#startup-readytorun-and-invariant-globalization)) |
| An application that wanted ICU off its startup path set `InvariantGlobalization` | The host no longer loads ICU itself. Keep `InvariantGlobalization` only for an interface without culture-specific text ([Packaging](packaging.md#startup-readytorun-and-invariant-globalization)) |

Details: 0.15.0 [Startup](../eng/release/notes/0.15.0.md#startup-s1).

### Native message path

Nothing changes for applications that use `Runic.Desktop.NativeServer`. The
native library's C ABI is now version 2, and `Runic.Desktop` still accepts
only the library of its own version. A library that
`RunicDesktopNativeServerLibraryDirectory` or Nix's `runicServer` supplies must
be built from the same release (`nix/runic-server.nix` does this);
an older one fails at startup with `native-server-unavailable`.

### Early first window

| 0.14 | 0.15 |
| --- | --- |
| On Windows the WebView2 window appeared only once WebView2 had started, and code (or a UI test) that found the process's top-level window could expect the page in it | A start that takes longer than 1.5 seconds shows the window first, titled `Loading…` with a loading surface, and the WebView after it. UI automation that looks for the page waits for the page's document or title, not only the window |
| A user who closed the window while the presentation opened made `OpenWindowAsync` fail, and with `EmbeddedThenBrowser` or `Fallbacks` the next presentation opened | `OpenWindowAsync` returns the window closed (`IsOpen` false, `WaitForCloseAsync` returns) and no fallback opens; `ConfirmCloseAsync` is not asked before the page has loaded |

Details: 0.15.0 [Early first window (H2)](../eng/release/notes/0.15.0.md#early-first-window-h2).

### Cleanups

| 0.14 | 0.15 |
| --- | --- |
| SvelteKit: `runicDevSession()` in `vite.config.ts` (deprecated in 0.14) | `runic({ html: false })`, and `import "@runic-artifex/vite-plugin-runic/client";` in `src/hooks.client.ts`. `runicDevSession` is no longer exported, so a configuration that imports it fails to load |
| Vue: `await title.commit(); if (title.error === undefined) …` | Either still works; `commit()` now resolves with the field's state, so `if ((await title.commit()).error === undefined) …` reads it as in the other bindings. A wrapper typed `() => Promise<void>` still accepts it |
| A `console.log` of a View's state, or a counter in state, to see whether a scoped command ran | The DevTools dock's **Views** and **Superseded commands** cards, or `views` and the `superseded` timeline entries in `/__runic/state` |
| macOS serve-only (`RUNIC_APPLICATION_SERVE_ONLY=1`): the process started AppKit, so it could be quit from the Dock and received open-document and open-URL Apple events | Serve-only starts no AppKit (URL ready in about 10 ms instead of 50–80 ms with NativeAOT). Stop it with Ctrl+C, SIGTERM or a line on standard input; open documents and URLs in a run that presents a window |

Details: 0.15.0 [Cleanups (C1)](../eng/release/notes/0.15.0.md#cleanups-c1).

### Windows administration

| 0.14 | 0.15 |
| --- | --- |
| A missing GPMC (`0x80040154`) or WMI provider namespace or class (`0x8004100E`, `0x80041010`) was `AdministrationErrorCategory.Unavailable` | `AdministrationErrorCategory.NotInstalled`; `Unavailable` means an installed machine, endpoint or service cannot be reached. Code that matched `Unavailable` (or the raw HRESULT) to report a missing component matches `NotInstalled` |
| Native 1332, 1376, 1387, 2220 and 2221 (an account, local group or user that does not exist) were `NativeFailure`; 1388 was `NativeFailure` | `NotFound`; 1388 (an account that cannot join a local group) is `InvalidData` |
| Native 1460 (`ERROR_TIMEOUT`) was `NativeFailure` | `Unavailable` |
| Native 1051, 1061 and 1062 (a service with running dependents, a control the service cannot accept now, a service that is not running) were `NativeFailure` | `Conflict` |

Details: 0.15.0 [Windows administration](../eng/release/notes/0.15.0.md#windows-administration-w1).

### Desktop presentations

| 0.14 | 0.15 |
| --- | --- |
| A chain of presentations opened window after window, collecting the failures. | `DesktopWindowOptions.Fallbacks = [BrowserKind.ChromiumBased, BrowserKind.Firefox]`; catch `DesktopPresentationException` and read `Attempts`. |
| A failed `EmbeddedThenBrowser` fallback threw the browser's `DesktopException`, with the browser's underlying failure as inner exception. | It throws a `DesktopPresentationException` with the same `Code` and `Category`; `InnerException` is the browser's `DesktopException`. `catch (DesktopException)` still matches; a check for the exact type does not. |

Details: 0.15.0 [Runic Desktop: an ordered list of fallback presentations](../eng/release/notes/0.15.0.md#runic-desktop-an-ordered-list-of-fallback-presentations-h1).

### Desktop presentation server

`Runic.Desktop` no longer references ASP.NET Core. Kestrel, which served every Runic Desktop window, moved into its own
package, `Runic.Desktop.Kestrel`, and an application references the server it uses: the native server
`Runic.Desktop.NativeServer`, which needs no ASP.NET Core at all and is the default Desktop server from 1.0 on, or
`Runic.Desktop.Kestrel`. A Runic Desktop
executable without either fails to build with [`RUNICDESK004`](diagnostics.md#raxdesk004).

Choose the native server unless the application uses ASP.NET Core itself (its own endpoints, `IConfiguration` or
`IHostEnvironment` from `DesktopHostOptions.ConfigureServices`, or ASP.NET Core packages): it starts faster, uses less
memory, and keeps the ASP.NET Core runtime off the user's machine.

| 0.14 | 0.15 |
| --- | --- |
| `Runic.Application.Views.Desktop`, `Runic.Application.Views.Wpf` or `Runic.Desktop` alone served windows from Kestrel | Add `<PackageReference Include="Runic.Desktop.NativeServer" Version="0.15.0" />` to the application project for the native server, or `<PackageReference Include="Runic.Desktop.Kestrel" Version="0.15.0" />` to keep Kestrel. A library that only references Runic Desktop changes nothing; the executable chooses |
| A Nix flake with `buildRunicApplication` | Nothing to set: with `Runic.Desktop.NativeServer` in the lock file the builder compiles the native server from source and runs the application on the .NET runtime without ASP.NET Core (`nativeServer`, `dotnet-runtime`) |
| ASP.NET Core types (`IConfiguration`, `IHostEnvironment`, `Microsoft.AspNetCore.*`) compiled in an application through `Runic.Desktop`'s framework reference | They compile with `Runic.Desktop.Kestrel`, which references `Microsoft.AspNetCore.App`. Without it, reference the framework or the `Microsoft.Extensions.*` packages the application uses itself |
| `RunicDesktopMinimalHost` was read by `Runic.Desktop` | `Runic.Desktop.Kestrel` reads it; it has no effect on the native server |
| An executable that only uses Runic Desktop's types and never opens a window, such as a code generator | `<RunicDesktopServer>None</RunicDesktopServer>` |
| `DesktopHostOptions.ConfigureServices` received the ASP.NET Core host's services | Unchanged with `Runic.Desktop.Kestrel`. On the native server it receives a plain `ServiceCollection` with logging, so `IConfiguration`, `IHostEnvironment` and `IHostApplicationLifetime` are not registered unless the callback adds them |

A framework-dependent application with `Runic.Desktop.Kestrel` still needs the ASP.NET Core runtime on the user's
machine; with the native server it needs only the .NET runtime, and a self-contained one carries no
`Microsoft.AspNetCore.*` files. `dotnet new runic-app` and `dnx Runic.Create` reference `Runic.Desktop.NativeServer`;
`--desktop-server kestrel` references `Runic.Desktop.Kestrel` instead.

Details: 0.15.0 [Desktop presentation servers](../eng/release/notes/0.15.0.md#desktop-presentation-servers-x2).

## From 0.15 to 0.16

0.16.0 only adds APIs. Its new wire members are Views protocol 4 features negotiated in `hello`, so a 0.15 page and a
0.16 host, or the reverse, connect and behave as in 0.15. Update every Runic NuGet and npm package to 0.16.0 together
and rebuild so that the generated clients are regenerated; `Runic.Application.Views.CsWebUi` is `0.16.0-preview.1`. The
tables below list what an application must check (behaviour that changed) and what it may replace with a new API.

### Security and connections

The [security fix](../eng/release/notes/0.16.0.md#security-connection-keys-on-cs-webui) for CS-WebUI needs a 0.16 page
and a 0.16 host.

| 0.15 | 0.16 |
| --- | --- |
| A CS-WebUI application kept its own copy of `runic-cswebui.js` outside `www/` | Replace it with the 0.16 copy, or the page sends no session and is only partly protected |
| A hand-written Views protocol client | List `request-session/1` in its `hello` and send its session with each request; a request of another session is answered `no-hello` |
| `RunicInteractionInvocation.ConnectionKey` on CS-WebUI or the in-memory test transport was the transport's key (`connection-1`) | It is the window's key, which no later connection reuses (`connection-1#1`, `0:1#2`). Compare it with `RunicViewDriver.Connection` or `IRunicConnections`, not with the transport's key; messages the test transport records keep the transport's keys |
| A CS-WebUI `MultiClient` window told pages apart through its own command argument or claims | `IRunicConnections.Caller` and `Current`, and `RunicConnectionState<T>` for a value per connection; keys are not user identity, so keep your own sign-in |

Details: 0.16.0 [Security](../eng/release/notes/0.16.0.md#security-connection-keys-on-cs-webui),
[Who is connected to a window](../eng/release/notes/0.16.0.md#who-is-connected-to-a-window-d4).

### View requests, questions and command identity

| 0.15 | 0.16 |
| --- | --- |
| A ReactiveUI interaction asked by a command on another route of the window, or by a menu-bar command, was answered by a .NET handler or fallback | A page with a handler mounted answers it, also a 0.15 page on a 0.16 host. Keep the .NET answer only for when no page is mounted |
| A timer, `Task.Run` or background loop that a page's command started asked that page's interactions | It runs with no page identity (`RunicInteractionInvocation.Current` is `null`) and follows the rules outside a command. Enter `RunicInteractionInvocation.EnterWindow(viewModel)` for long-lived work that should ask the window's page |
| An async ReactiveCommand run by an in-page menu click asked its page after an `await` | Ask before the first `await`, or use a CommunityToolkit `IAsyncRelayCommand`, which keeps the page until its task completes |
| A state flag or counter that the page watched to focus a field or scroll to a row | A get-only `ViewRequest<T>` and `Raise(input)`; the page handles `client.requests.<name>` |
| A CommunityToolkit ViewModel asked the page through a command the page called back | `ViewQuestion<TInput, TOutput>.AskAsync(input, cancellationToken)` with a .NET fallback |

Details: 0.16.0 [View requests and view questions](../eng/release/notes/0.16.0.md#view-requests-and-view-questions-v-sdk796).

### Fields and forms

| 0.15 | 0.16 |
| --- | --- |
| A page switched on `kind === "text"` for `decimal`, `DateOnly`, `TimeOnly`, `DateTime` or `DateTimeOffset` members | They have the kinds `decimal`, `date`, `time` and `datetime`; handle them, or treat an unknown kind like `value` |
| Empty text in a nullable `decimal`, date or time member sent `""` | It sends `null`; in a non-nullable member it is an `invalid-text` error |
| A `datetime` field showed the wire string | It shows the page's local time and writes a local edit with the page's offset. A nullable UTC `DateTime` that starts as `null` needs a `parse` that writes UTC |
| `time` text showed `10:30:00` | It shows `10:30`; tests that compare the text expect the shorter form |
| Number text accepted `0x10` and `0b1` | They are `invalid-text` |
| A field bound to `<input type="number">` or `type="date"` in an application that sets the window's locale with `IRunicWindowLocale` | Give it `locale: null` (`bindField` does that itself), or bind it to a text input (`inputmode="decimal"`): without its own `locale` it follows the window's locale |
| A departure guard read `IsDirty` without the user's last keystrokes | With a 0.16 page and host the window's pages write their drafts first (`field-flush/1`), so a guard can run up to 1 second later. In tests set `InMemoryBridgeTransport.FieldFlush` |
| A saved-baseline copy and comparison of its own for `IsDirty` | `RunicEditSession<T>` with `Accept` and `Revert` |
| A command per cell to edit a row, or a whole-object setter for one member | `[RunicRowEditor]` and nested fields (`InvoiceFields.lines.at(id).quantity`) |

Details: 0.16.0 [Forms](../eng/release/notes/0.16.0.md#forms-f),
[Editable rows and nested fields](../eng/release/notes/0.16.0.md#editable-rows-and-nested-fields-c4),
[Translated text](../eng/release/notes/0.16.0.md#translated-text-e5).

### Windows and platform

| 0.15 | 0.16 |
| --- | --- |
| `DesktopHost.NoteRecentDocumentAsync` and `ClearRecentDocumentsAsync` did nothing on Windows and Linux | They add to and clear the recent documents there too: Explorer's Recent items and the Jump List, and `recently-used.xbel`. Remove a check that skipped them, or guard a call you do not want there |
| Code restored a minimized Windows window itself before `DesktopWindow.FocusAsync` | `FocusAsync` restores it; the extra restore can go |
| An implementation of `IRunicWindowService` of your own | It still compiles: the new members throw `NotSupportedException` until it implements them |
| A dictionary of open windows by document, to focus one instead of opening it again | `IRunicWindowService.FindOrOpenAsync<TWindow, TParameter>(key, parameter)` |
| A rebuilt menu bar (`SetMenuBar`) to move a check mark | `IRunicMenuCheckedSource` on the root ViewModel, or `IDesktopMenuCommandTarget.IsChecked` |
| A theme switch that reloaded the page | `DesktopHost.SetColorSchemeAsync` or `IRunicWindowPresentation.SetColorSchemeAsync` |
| A CS-WebUI page with a `Content-Security-Policy` | Each CS-WebUI window now serves blobs and uploads from a loopback endpoint of its own. To use them, allow `http://localhost:*` for `img-src`, `media-src` and `connect-src` |
| A native server library from `RunicDesktopNativeServerLibraryDirectory` or Nix `runicServer` | Build it from 0.16: the C ABI is version 3, and an older library fails at startup with `native-server-unavailable`. Applications that reference `Runic.Desktop.NativeServer` get the matching library |

Details: 0.16.0 [Window presentation and color schemes](../eng/release/notes/0.16.0.md#window-presentation-and-color-schemes-w),
[Window management](../eng/release/notes/0.16.0.md#window-management-wm),
[Platform](../eng/release/notes/0.16.0.md#platform-menu-check-marks-power-events-and-recent-documents-p),
[Blobs and uploads](../eng/release/notes/0.16.0.md#blobs-and-uploads-bl-c6).

### Tests

| 0.15 | 0.16 |
| --- | --- |
| A serve-only test harness that read every line of the application's standard output strictly | Accept `RUNIC_APPLICATION_WINDOW=<url> <Window type>` after each `RUNIC_APPLICATION_URL=` line; read its first two space-separated fields |
| A test that compared the messages of the in-memory test transport exactly | Its `hello` names a `session` and lists `view-requests/1`, `region-collections/1`, `query-collections/1`, `field-paths/1` and `navigation-path/1` |
| A fake file dialog, message box or clipboard of the application's own | `services.AddRunicTestPlatform()` and `RunicWindowTestHost.Platform` |
| A test that opened a second Window through a fake window service | `RunicWindowTestHost.CreateWindowAsync<TWindow>(services)` and `WaitForOpenedWindowAsync<TWindow>()` |

Details: 0.16.0 [Testing and page errors](../eng/release/notes/0.16.0.md#testing-and-page-errors-t).

## From 0.16 to 0.17

0.17.0 only adds APIs. Its new wire members are Views protocol 4 features negotiated in `hello` (`client-languages/1`,
`appearance/1`), so a 0.16 page and a 0.17 host, or the reverse, connect and behave as in 0.16. Update every Runic NuGet
and npm package to 0.17.0 together and rebuild so that the generated clients are regenerated;
`Runic.Application.Views.CsWebUi` is `0.17.0-preview.1`. An application that uses Runic Translations moves every
Translations package to 0.9.1. The tables below list what an application must check (behaviour that changed) and what it
may replace with a new API.

### Language and Runic's own text

| 0.16 | 0.17 |
| --- | --- |
| Runic Translations 0.9.0 or 0.8 packages | 0.9.1 of every Translations package; `Runic.Translations` and `Runic.Translations.Build` 0.9.0 are deprecated on nuget.org |
| Code that set every Window's `IRunicWindowLocale.Locale` after a language switch | `IRunicApplicationLocale.SetLocaleAsync`; Windows that set none follow it. Save `IRunicWindowLocale.OwnLocale`, not `Locale`, to restore a Window's own language |
| Menu bar, status icon or notification text built once in English | Rebuild it in `IRunicApplicationLocale.LocaleChanged` |
| A `de-CH` window locale that the page's catalog lacked reported an error | The page falls back to `de` first; a parent in another script is skipped |
| Pages did not tell the host the browser's languages | They send them in `hello` (`client-languages/1`, `RunicConnection.Languages`). Don't log them; a page opts out with `configureClientLanguages({ send: false })` |
| English validation messages of `[Required]`, `[Range]` and the other built-in attributes, and English field errors | `RunicValidationOptions.TextFor` and `configureFieldErrorText`, or `Runic.Application.Views.Translations` / `@runic-artifex/views-translations` with `AddRunicViewsTranslations()` and `configureRunicViewsText()` |
| `ViewOutlet` and `RegionOutlets` showed the English "No web component is registered" alert in every build | Only in development builds; production renders nothing and reports the kind once. Pass `missing` for your own text |
| Windows shortcut labels were always `Ctrl+S` | They use the keyboard layout's names (`Strg+S`), or `DesktopPlatformTexts`' names when the application sets them |
| Runic Desktop's Resource Not Available and Access Denied pages were English | They take `DesktopPlatformTexts`; CS-WebUI's own pages stay English |

Details: 0.17.0 [The application's language and Runic's own text](../eng/release/notes/0.17.0.md#the-applications-language-and-runics-own-text),
[Runic Translations 0.9.1 and the translated template](../eng/release/notes/0.17.0.md#runic-translations-091-and-the-translated-template-sx).

### Windows, platform and packages

| 0.16 | 0.17 |
| --- | --- |
| A Runic Views Desktop window on Windows or Linux opened left-to-right with the platform's web view language | It opens with its window locale's direction and language and mirrors when the locale changes. `DesktopWindowOptions.LayoutDirection` and `Language` in `RunicDesktopHostOptions.WindowOptions` still win |
| On macOS, `DesktopAppearance.ColorScheme` reported the scheme the application set for every window | It reports the desktop's scheme |
| `DesktopAppearance.HighContrast` | Unchanged; `Contrast` adds "more contrast" and forced colours, `SystemColors` the palette |
| Page code that read `prefers-color-scheme` or `forced-colors` itself | The page appearance store (`appearance`, `useAppearance`, `injectAppearance`, `appearances()`) |
| A Linux `.desktop` file with `Name=Notes &amp; Co` | `Name=Notes & Co`; check tests or scripts that compared the escaped text |
| A manifest copied into `packaging/` | Unchanged until the application sets `RunicApplicationLocales`; then add the fields `RAPPPKG1006` names |
| The Linux spell checker read `LANGUAGE` with the messages locale `C` | It ignores `LANGUAGE` then, as gettext does |
| Several ViewModels with the same members and one hand-written union client | `[RunicSharedClient]` on their interface and `registryEntries(kinds, component)` |

Details: 0.17.0 [Upgrading from 0.16](../eng/release/notes/0.17.0.md#upgrading-from-016),
[Appearance](../eng/release/notes/0.17.0.md#appearance-beyond-light-and-dark-s10),
[Shared clients](../eng/release/notes/0.17.0.md#shared-clients-for-viewmodels-with-the-same-members-sc-839).

### CS-WebUI

| 0.16 | 0.17 |
| --- | --- |
| A CS-WebUI application on 0.16.0 that uses blobs or uploads | Update to 0.17.0 for the [security fix](../eng/release/notes/0.17.0.md#security-cs-webui-blob-endpoint); no code change |
| A request to the blob endpoint with `Host: 127.0.0.1:{port}` | 404 on Linux and macOS; use the endpoint's URLs, which name `localhost` |
| A window started without blobs and logged only 1207 | 2103 or 2104 first names the held or reserved address |

### Tests

| 0.16 | 0.17 |
| --- | --- |
| A test that compared the in-memory test transport's messages exactly | Its `hello` lists `client-languages/1` (with `"languages":[]`) and `appearance/1`, and an `appearance` push with every member `null` follows the `hello` |
| A test window from `RunicWindowTestHost.CreateWindowAsync` showed untranslated validation messages and the default upload limit | It uses the application's `RunicValidationOptions` and the Window's `MaximumUploadBytes` |
| A test that set the window locale through its own fake | `RunicWindowTestHostOptions.Locale` and `ApplicationLocale`, `InMemoryBridgeTransport.SetLanguages` |

### Hosted application windows

0.17.0 adds [hosted applications](../packages/dotnet/RunicArtifex.Application.Views.Desktop/README.md#hosted-applications):
a Runic Desktop application, the host, shows another one's Windows in native windows of its own, over the
[Runic host protocol](../specs/desktop/host-protocol.md). The
[hosted windows example](../examples/hosted-windows/README.md) has a shell and a counter. Nothing changes for an
application that does not opt in: an application without a guest code path cannot be hosted, and one that never calls
`StartAsync` hosts nothing. The API and the protocol are experimental through 1.0
([`RUNICDESK103`](experimental.md#raxdesk103)): code that uses them does not compile until it suppresses the ID.

| 0.16 | 0.17 |
| --- | --- |
| A launcher or suite that started its tools as separate applications, each with its own window | `IRunicHostedApplications.StartAsync(new RunicGuestStartInfo(path, ["hosted"]))` shows each tool's Windows in native windows of the launcher, with the tool's menu bar and dialogs and the launcher's language and theme. `IRunicHostedWindowPolicy` decides what the tool may do |
| A tool that should show inside such a launcher | A code path of its own, reached by a parameter it defines, that runs `RunicDesktopHost.Run` with `RunicDesktopHostOptions.Guest = RunicGuestOptions.FromStandardInput()`. Its ViewModels, menus, dialogs, clipboard and launcher need no change: hosted, they go to the host |
| Tests that drove such a tool through serve-only mode and `RunicServeOnlyApplication` | `RunicTestHost.StartGuestAsync` plays the host and answers its menus, dialogs and window services |
| A custom `IDesktopWindowHostFactory` | Unchanged for the application's own windows. To show hosted windows, its window host implements `IDesktopEphemeralDataStoreWindowHost` |

## From 0.17 to 0.18

0.18.0 adds APIs and changes some behaviour. Its new wire members are features negotiated in `hello` (`region/1`,
`region-component/1` and the Views protocol's `hosted-regions/1`), so a 0.17 page or guest and a 0.18 host connect and
behave as in 0.17. Update every Runic NuGet and npm package to 0.18.0 together and rebuild so that the generated
clients are regenerated. An application that uses Runic Translations moves every Translations package to 0.10.0, and
one that uses Runic Command Line to 0.12.0.

### Behaviour

| 0.17 | 0.18 |
| --- | --- |
| `Runic.Desktop.NativeServer` 0.17 (C ABI 3) | `Runic.Desktop` 0.18 binds ABI 5 only: an older native server fails at the first window with `native-server-unavailable`. Use the same version of every Runic package |
| `describeBridgeError` showed a `BridgeError`'s `message` when it had no reason | It shows Runic's sentence for the reason or the kind (in German too, with `configureRunicViewsText()`); application text comes through `FieldError` and other `Error`s |
| An empty `integer` field said "Enter a number." | "Enter a whole number.", as the catalog and `bigint` fields say |
| A GTK 4 window was titled "Runic Desktop" until the page had a title | `DesktopPlatformTexts.LoadingTitle` ("Loading…"), as on WebView2 |
| Every `PropertyChanged` read every bridged getter | A notification that names a bridged member refreshes that member; each getter is read about twice per publication unit. A getter with side effects runs less often; frames are unchanged |
| A collection or observed sub-object replaced under another member's notification published none of the new instance's later changes until its own member or every member was notified | They are published; in a unit after a named notification a list without keys is read once more, an observed sub-object once more |
| `Runic.Application.Views.Translations` required Runic Translations 0.9.x; `dotnet-runic`, `Runic.Create` and the `Runic.Assets` packer bundled Runic Command Line 0.11.0 | It requires Translations `[0.10.0, 0.11.0)`, and the tools bundle Command Line 0.12.0: move every Translations package to 0.10.0 and Runic Command Line to 0.12.0 |
| `dotnet runic doctor` failed with the .NET 11 SDK | It accepts SDK 11 for `net10.0` applications and checks the .NET 10 runtime (`dotnet-runtime`); `dotnet runic dev` stops with `RAPPDEV1013` when that runtime is missing |
| Generated union encoders typed the case value `any`, and a strict build of the generated folder failed for unions with list or dictionary members | Typed per case: regenerate |
| A test compared a host's or a guest's `hello` exactly | Runic's hosts and guests list `region/1`, and `region-component/1` where it applies |

Details: 0.18.0 [Upgrading from 0.17](../eng/release/notes/0.18.0.md#upgrading-from-017).

### Hosted applications

Nothing changes for an application that does not opt in. The API stays experimental
([`RUNICDESK103`](experimental.md#raxdesk103)); the [hosted regions guide](hosted-regions.md) covers the new
modes.

| 0.17 | 0.18 |
| --- | --- |
| An elevated host could not host anything: its guests ran elevated and refused (`guest-elevated`) | The elevated pair: `RunicGuestStartInfo.AllowElevatedGuest` in the host and `RunicGuestOptions.AllowElevatedHost` in the guest, which then checks its parent ([security](security.md#elevated-hosts-and-guests)) |
| A host placed a guest's window over its own and hid its window to show the guest as a step of its flow | `RunicHostedWindowDecision.Embed(region)` and `<runic-hosted-region>` in the host's page; `RunicHostedRegion.AsDepartureGuard()` asks the guest before the step departs ([hosted region example](../examples/hosted-region/README.md)) |
| A suite that wanted a tool's Views in its own page's theme and layout | `EmbedComponent` with `AllowComponentEmbedding` and the `component` build target, for applications of one vendor ([hosted components example](../examples/hosted-components/README.md)) |
| A serve-only application could not host | It hosts guests in regions of its pages; `RunicHostedWindowRequest.CanOpenWindow` is `false` |
| A host page with a Content-Security-Policy | Allows a region's frame with `frame-src http:`, and a component's origin with `script-src … http://127.0.0.1:*` and `connect-src … ws://127.0.0.1:*` |

## From 0.18 to 0.19

0.19.0 changes the generated-code support API, so every assembly with Bridges that a 0.18 generator wrote must be
rebuilt (below). Its other changes add APIs or are opt-in, and the side panel and the close drain are experimental.
Update every Runic NuGet and npm package to 0.19.0 together and rebuild, so that the generated clients and
Bridges are regenerated. An application that uses Runic Translations moves every Translations package to 0.11.0, and
one that uses Runic Command Line to 0.13.0.

### Rebuild every assembly with generated Bridges

The Bridge runtime and its descriptors are no longer generic over the ViewModel (#901). NativeAOT used to copy about
110 KiB of type descriptors into the executable for every bridged ViewModel; one shared runtime now serves them all.
The Views wire protocol and the generated TypeScript client do not change, so a 0.18 page connects as before.

Bridges that a 0.18 generator wrote do not run on 0.19: the types they derive from and construct are gone. When the
first Window or View attaches such a Bridge, the host reports the `TypeLoadException` or `MissingMethodException` as
[`RUNICBRIDGE038`](diagnostics.md#raxbridge038), a `RunicBridgeContractException` that names the assembly: "the
generated Runic Bridge for MyApp.MainViewModel in MyApp.ViewModels was built against another Runic release … Rebuild
this library against Runic 0.19.0." Rebuild every assembly that contains generated Bridges, including a separate
`RunicApplicationFrontendModelAssembly` and a library of ViewModels that another application references. The rebuild
regenerates them.

From 0.19 on, the generated `AddRunicBridges()` (and `AddRunicViews()`, which calls it) first checks the
generated-code contract version that its generator wrote, so a library whose Bridges another major release generated
fails there with the same error, before it registers a Bridge. Bridges that an earlier minor release of the same major
generated keep running. Code that catches the raw `TypeLoadException` of a stale Bridge catches
`RunicBridgeContractException` (an `InvalidOperationException`) instead; the original exception is its
`InnerException`.

| 0.18 | 0.19 |
| --- | --- |
| `ViewModelBridge<TViewModel>`, `PropertyDescriptor<T>`, `CheckedPropertyDescriptor<T>`, `CommandDescriptor<T>`, `BridgeCollectionDescriptor<T>`, `BridgeStateMember<T>`, `BridgeInteractionDescriptor<TModel>` (`Runic.Application.Views.Generated`) | The same names without the type parameter. Their delegates take the ViewModel as `object`; generated code casts it |
| The `ViewModelBridge<T>` constructor `(transport, vm, name, state, …)` | `(transport, vm, modelType, name, state, …)`: generated code passes `typeof` of its ViewModel |
| `ViewRequestDescriptor.Create<TModel, T>`, `ViewQuestionDescriptor.Create<TModel, TInput, TOutput>`, `ReactiveInteractionDescriptor.Create<TModel, TInput, TOutput>` | `Create<T>`, `Create<TInput, TOutput>`: the getter takes the ViewModel as `object` |
| `BridgeCollectionDescriptor<T>` was a record (value equality, `with`, positional parameters `Name`, `Get`, …) | A sealed class with reference equality; its constructor parameters are camelCase (`publishesChanges:`) |

These types are the [generated-code support API](../packages/dotnet/RunicArtifex.Application.Views/README.md#generated-code-support-api),
not application API. A hand-written Bridge, for example in a test, follows the generated shape: derive from
`ViewModelBridge`, pass `typeof(TViewModel)` after the ViewModel, and cast the ViewModel in each descriptor lambda
(`static vm => ((MyViewModel)vm).Title`). A file that imports both `System.ComponentModel` and
`Runic.Application.Views.Generated` now has two `PropertyDescriptor` types; qualify the name or add
`using PropertyDescriptor = Runic.Application.Views.Generated.PropertyDescriptor;`.

### Behaviour

| 0.18 | 0.19 |
| --- | --- |
| `Runic.Application.Views.Translations` required Runic Translations `[0.10.0, 0.11.0)`; `dotnet-runic`, `Runic.Create` and the `Runic.Assets` packer bundled Runic Command Line 0.12.0 | It requires Translations `[0.11.0, 0.12.0)`, and the tools bundle Command Line 0.13.0: move every Translations package to 0.11.0 and Runic Command Line to 0.13.0 ([Command Line 0.13.0 notes](https://github.com/Runic-Artifex/runic-cli-sdk/blob/v0.13.0/eng/release/notes/0.13.0.md)) |
| A script that read the argument's ID from `arguments` of the tools' `RCLI1005` usage diagnostic (`--format json`) | `arguments` holds the placeholder (`["<source-directory>"]`); read the new `binding` member. Help lists arguments by placeholder and no longer shows `[default: False]` |
| A WebView2 window with `DesktopColorScheme.NoPreference` had a light title bar on a dark Windows | The title bar follows the system's app mode; set `Light` for a light title bar, which also pins the page's `prefers-color-scheme` |
| A WPF window after `IRunicWindowPresentation.SetColorSchemeAsync(NoPreference)` kept a light title bar | It follows the system's app mode, as a WebView2 window does |
| A test compared `RunicTestWindowPresentation.Features` or `AllFeatures` with a list of its own | `AllFeatures` also has `SidePanel`, `Maximize` and `Placement` |

Details: 0.19.0 [Upgrading from 0.18](../eng/release/notes/0.19.0.md#upgrading-from-018).

### Windows the application opened itself

Nothing has to change. This row is optional:

| 0.18 | 0.19 |
| --- | --- |
| A `DesktopWindow` opened with `DesktopSurface.OpenWindowAsync` had no `IRunicWindowPresentation`, locale or connections for its ViewModels | `DesktopPlatformServices.AttachWindowServices(window, scope.ServiceProvider, content)` gives it a DI scope's per-window services; without a scope, `DesktopPlatformServices.ForWindowPresentation(window)` |

### Maximize, restore and placement

Nothing has to change. These rows are optional:

| 0.18 | 0.19 |
| --- | --- |
| `DesktopWindow.ToggleMaximizedAsync`, or `ToggleMaximizedAsync` after reading `State.IsMaximized`, to maximize or restore | `DesktopWindow.MaximizeAsync` and `RestoreAsync`, which change nothing when the window is already in that state |
| A ViewModel that reached its `DesktopWindow` (through `DesktopPlatformServices.GetDesktopWindow`) to maximize or place its Window | `IRunicWindowPresentation.MaximizeAsync`, `RestoreAsync`, `SetPlacementAsync(RunicWindowPlacement)` and `Placement`, which also work in WPF and hosted windows. Convert a saved `DesktopWindowPlacement` with `ToRunicPlacement()` |
| A placement restored only at open (`DesktopWindowOptions.Placement`) | `SetPlacementAsync` places an open window too, also a maximized, minimized or hidden one |
| A custom `IRunicWindowPresentation` | Compiles unchanged; the new members report `BackendUnavailable` until it implements them |
| A custom Runic Desktop window host | Implement `IDesktopShowStateWindowHost` and report `DesktopWindowCapabilities.Placement` to support them |
| A host application's `IRunicHostedWindowPolicy` that switches over `RunicHostedPresentationKind` | Decide `Maximize`, `Restore` and `SetPlacement` too, or let the default allow them; clamp a placement through `RunicHostedPresentationRequest.Placement` |

On Windows, maximizing a window or bringing it back from minimized activates it, as when the user does so.

### Side panel

| 0.18 | 0.19 |
| --- | --- |
| A panel drawn by the page as an overlay, or a window widened by hand with `MoveAsync` and `ResizeAsync`, which widened the page's viewport too | `IRunicWindowPresentation.OpenSidePanelAsync` shows the panel's own page beside the window's page and grows the window; keep the overlay as the fallback for a refusal. Experimental ([`RUNICDESK104`](experimental.md#raxdesk104)); see the [side panel guide](side-panel.md) |

### Close drain (#900, experimental)

Nothing changes for existing code: operations without `[RunicOperationClose]` and Windows without
`RunicWindowOptions.CloseDrain` close as in 0.18. An application that built the close-drain workaround of sdk#900 can
replace it:

| 0.18 | 0.19 |
| --- | --- |
| `await acceptedWork.DrainAsync(cancellationToken)` inside `CanCloseAsync` or `ConfirmCloseAsync`, which closed the scope's admission before a later guard could keep the Window open | `IRunicWindowContext.DrainOnClose(acceptedWork)` and `RunicWindowOptions.CloseDrain = RunicCloseDrain.UntilDrained`; a guard that must wait without committing uses `acceptedWork.WaitForAcceptedAsync(cancellationToken)` |
| A long `CloseAsync` timeout that also kept read-only queries running | `[RunicOperationClose(RunicOperationClose.Cancel)]` on read-only operations and `[RunicOperationClose(RunicOperationClose.Durable)]` on durable ones |
| Draining inside `DesktopWindowOptions.ConfirmCloseAsync` of a window the application opened itself | `DesktopWindowOptions.CloseDrainAsync = (_, ct) => new(work.WaitForAcceptedAsync(ct))`, which runs only after every guard agreed |
| Draining before `window.CloseAsync(timeout)` in the application's own Ctrl+C or SIGTERM handling | `RunicDesktopHostOptions.CloseDrain` (or `CloseDrainAsync`): the shutdown drains the windows visibly for up to `DesktopHostOptions.ShutdownDrainTimeout` |

Runic Desktop's shutdown changes only for an application with a window that drains: `DesktopHost.ShutdownRequested`
is then cancelled after the drains rather than at the start of the shutdown. Work that observes `ShutdownRequested`
and should stop early, such as polling, observes the new `DesktopHost.ShutdownStarting` instead. The
`ConfirmQuitAsync` callback's token and the quit's close guards follow `ShutdownStarting`.

The API is experimental (`RUNICDESK105`, [experimental APIs](experimental.md#raxdesk105)): suppress the ID in the
project that uses it. `WaitForAcceptedAsync` is stable. A `[RunicOperationClose]` declaration that reaches no operation
is reported by the new generator warning [`RUNICBRIDGE039`](diagnostics.md#raxbridge039), which fails a build with
`TreatWarningsAsErrors`; move the declaration to an asynchronous Bridge command or remove it.

### Hosted applications

Nothing changes for a host that does not opt in. The API stays experimental
([`RUNICDESK103`](experimental.md#raxdesk103)).

| 0.18 | 0.19 |
| --- | --- |
| A guest's window in a region always showed the desktop's appearance, also when the host's page used another design | `RunicHostedRegionOptions.Appearance` and `RunicHostedRegion.SetAppearanceAsync` give it an appearance of its own (`region-appearance/1`). For a 0.18 guest, `RunicHostedWindowRequest.CanOverrideAppearance` is `false` and the region keeps the desktop's appearance |
| A test compared a host's or a guest's `hello` exactly | Runic's hosts and guests also list `region-appearance/1` |

Details: 0.19.0 [An appearance override per hosted region](../eng/release/notes/0.19.0.md#an-appearance-override-per-hosted-region-917-experimental).

## From 0.19 to 0.20

0.20.0 adds development tools and removes no application API. Two changes can fail a build or change a release: every
`RUNICBRIDGE` warning now fails a build with `TreatWarningsAsErrors`, and on Linux a release no longer opens WebKit's
remote inspector. Update every Runic NuGet and npm package to 0.20.0 together and rebuild, so that the generated
clients are regenerated. An application that uses Runic Translations moves every Translations package, NuGet and npm,
to 0.12.0; Runic Command Line stays at 0.13.0. The new Views protocol features `trace-context/1` and
`handler-timing/1` are negotiated in `hello` and used only in development, so a 0.19 page and a 0.20 host connect.

### Behaviour

| 0.19 | 0.20 |
| --- | --- |
| `Runic.Application.Views.Translations` required Runic Translations `[0.11.0, 0.12.0)` | It requires `[0.12.0, 0.13.0)`: move every Translations package, NuGet and npm, to 0.12.0 ([Translations 0.12.0 notes](https://github.com/Runic-Artifex/runic-translations-sdk/blob/v0.12.0/eng/release/notes/0.12.0.md#upgrading-from-011)). The tools still bundle Command Line 0.13.0 |
| A `RUNICBRIDGE` warning never failed a build with `TreatWarningsAsErrors`: the generator's and the Views targets' warnings are MSBuild warnings | Every `RUNICBRIDGE` warning fails it. `013`, `028`, `031`, `032`, `034`, `039` and `053` now come from the analyzer as compiler warnings, which also follow `.editorconfig` and `#pragma warning disable`; the others become errors through `MSBuildWarningsAsErrors`. Fix the declaration, or name the ID in `WarningsNotAsErrors` (or `NoWarn`) |
| On Linux, `WEBKIT_INSPECTOR_SERVER` or `WEBKIT_INSPECTOR_HTTP_SERVER` opened WebKit's remote inspector in any build, also with `DevTools` off | Unless `DOTNET_ENVIRONMENT` (or else `ASPNETCORE_ENVIRONMENT`) is `Development`, the GTK 3 and GTK 4 hosts remove both variables before their first web view, and processes the application starts no longer inherit them. Run with `DOTNET_ENVIRONMENT=Development` to inspect remotely ([debugging](debugging.md#the-browsers-developer-tools-per-engine)) |
| A generated client was one file, `<view>.ts` | `<view>.ts` and `<view>.contract.d.ts` with `<view>.contract.d.ts.map`. Imports are unchanged; commit the new files, and a library that emits declarations with `tsc` copies the `.contract.d.ts` files beside them |
| `@runic-artifex/views` had one build | A development build (export condition `development`) and a production build. Bun's bundler takes the development build unless `--production` or `NODE_ENV=production`; the Views targets build the frontend of an optimized .NET build with `NODE_ENV=production` unless the environment sets it. For Node.js, esbuild and Rollup, add the `development` condition to get the development tools |
| `dotnet runic doctor --format json` checks had no `helpUri` | Each check has one. A validator that holds the 0.19 copy of the `runic.application.tool.doctor/1` schema, which allows no other properties, rejects it: update the copy |
| `dev-session.json` listed WebView2's endpoint under `debugEndpoints` also when `dev` ran elevated, where it never opens | It lists it under `unavailableDebugEndpoints` with `"reason": "elevated"`. The file also gains `processStartedAt` and `sourceMap`; check `processId` with `processStartedAt` before treating a session as running |
| `DesktopWindow.ActivityChanged` coalesced changes, so a change undone before the handlers ran (hide and show) raised nothing | One event per change of `Activity`, in order, with that change's activity |
| `DesktopWindow.OwnedWindows` could list an owned window that had closed but whose `Closed` event had not run | It lists open windows only |

Details: 0.20.0 [Upgrading from 0.19](../eng/release/notes/0.20.0.md#upgrading-from-019).

### Templates

Nothing has to change: applications created from the 0.19 template keep working. These rows bring one up to the 0.20
template:

| 0.19 | 0.20 |
| --- | --- |
| A Vite page with `--translations` imported `../.runic/translations/messages.js`, `runtime.js` and `transport.js` that the .NET build wrote (`RunicTranslationsEmitEsm`, `RunicApplicationFrontendTranslations`) | `runicTranslations()` from `@runic-artifex/vite-plugin-runic-translations` 0.12.0 in `vite.config.ts`, imports of `virtual:runic-translations/app`, `/runtime` and `/transport`, and `/// <reference path="../.runic/translations/virtual.d.ts" />` in `src/translations.ts`; remove the two properties. An edited message then updates in place ([details](../eng/release/notes/0.20.0.md#the-templates-vite-pages-compile-their-catalog-with-the-translations-vite-plugin-944)) |
| No Vite DevTools dock | `"@vitejs/devtools": "0.7.6"` in `devDependencies` and `DevTools()` from `@vitejs/devtools` in the Vite plugins ([details](../eng/release/notes/0.20.0.md#the-docks-bridge-call-timeline-and-the-dock-on-by-default-in-the-template-954)) |
| No launch profiles; `dotnet run` ran outside Development | `Properties/launchSettings.json` with a Development profile first, and on Windows a WebView2 script-debugging profile ([details](../eng/release/notes/0.20.0.md#an-ide-ready-runic-app-template-961)) |
| An Angular frontend built with the Angular CLI only | `--angular-build vite` builds it with Vite and the Analog plugin, with the dock, in-place message updates and component mode ([details](../eng/release/notes/0.20.0.md#the-angular-template-can-build-with-vite-946)) |

### Hosted applications

Nothing changes for a host that does not opt in. The API stays experimental
([`RUNICDESK103`](experimental.md#raxdesk103)), and the side panel ([`RUNICDESK104`](experimental.md#raxdesk104))
and the close drain ([`RUNICDESK105`](experimental.md#raxdesk105)) stay experimental unchanged.

| 0.19 | 0.20 |
| --- | --- |
| An Angular guest could not be shown in trusted component mode | Build it with Vite and the Analog plugin and export `runicComponentMount(Component)` from `@runic-artifex/angular/experimental` as the component build's entry; `@angular/platform-browser` is a new optional peer of `@runic-artifex/angular` ([details](../eng/release/notes/0.20.0.md#trusted-component-mode-for-angular-guests-947-experimental)) |

Details: 0.20.0 [Trusted component mode for Angular guests](../eng/release/notes/0.20.0.md#trusted-component-mode-for-angular-guests-947-experimental).

## From 0.20 to 0.21

0.21.0 adds development tools and makes the changes of the API review before 1.0: .NET members added since 0.12 are
renamed, so code that uses them fails to compile until it is renamed, and trusted component mode's npm side moves to
`./experimental`. Update every Runic NuGet and npm package to 0.21.0 together and rebuild, so that the generated clients
are regenerated. An application that uses Runic Translations moves every Translations package, NuGet and npm, to 0.13.0;
Runic Command Line stays at 0.13.0. The Views protocol is unchanged, so a 0.20 page and a 0.21 host connect. Update
Runic's editor extensions to 0.21.0 too: 0.20's VS Code extension does not read 0.21's development source map.

### Renamed APIs

Rename the calls; nothing else changes. Saved navigation paths still load: `NavigationPath.ToJson` and
`NavigationSelectionPath.ToJson` still write a selection's index as `"selected"`.

| 0.20 | 0.21 |
| --- | --- |
| `IDesktopWindowBoundsHost`, `IDesktopWindowShowStateHost` (`Runic.Desktop`, for a custom window host) | `IDesktopBoundsWindowHost`, `IDesktopShowStateWindowHost` |
| `DesktopWindowCapabilities.WindowPlacement` | `DesktopWindowCapabilities.Placement` (same value) |
| `DesktopHost.NoteRecentDocumentAsync(path)` | `DesktopHost.AddRecentDocumentAsync(path)` |
| `NavigationSelectionPath.Selected`, `RunicRegionCollectionState.Selected` | `SelectedIndex` |
| `RunicWindowOptions.MaximumWindowUploadBytes`, `WindowContentSessionOptions.MaximumWindowUploadBytes` | `MaximumPendingUploadBytes`, which `RunicDesktopHostOptions`, `RunicCsWebUiHostOptions` and `RunicWindowTestHostOptions` now also have as the host-wide default |
| `RunicWindowsChangedEventArgs.Opened` (`bool`) and the `bool opened` constructor parameter | `RunicWindowsChangedEventArgs.Change`, an open enum `RunicWindowsChange` (`Opened`, `Closed`): `args.Opened` becomes `args.Change == RunicWindowsChange.Opened` |
| `RunicUpload.SaveAsAsync(path, overwrite)` | `RunicUpload.SaveToFileAsync(path, overwrite)` |
| `RunicServeOnlyTestPlatform.EnqueueOpenFile`, `EnqueueSaveFile`, `EnqueueOpenDirectory`, `EnqueueFileDialogDismissed`, `EnqueueFileDialogUnavailable`, `EnqueueFileDialogFailed` | `platform.FileDialogs.EnqueueOpen`, `EnqueueSave`, `EnqueueOpenDirectory`, `EnqueueDismissed`, `EnqueueUnavailable`, `EnqueueFailed`, as on `RunicTestPlatform` |
| `RunicServeOnlyTestPlatform.EnqueueMessageBoxAnswer` | `platform.MessageBoxes.EnqueueAnswer` |
| `RunicServeOnlyTestPlatform.EnqueueContextMenuChoice`, `EnqueueContextMenuDismissed` | `platform.ContextMenus.EnqueueChoice`, `EnqueueDismissed` |
| `RunicServeOnlyTestPlatform.SetClipboard`, `SetClipboardText` | `platform.Clipboard.SetContent`, `SetText` |
| A project target hooked with `BeforeTargets` or `AfterTargets` onto a Runic package target such as `RunicDesktopValidateServer`, or a project that read a property such as `RunicDesktopKestrelReferenced` | The twelve internal names start with `_Runic` (`_RunicDesktopValidateServer`). Only `RunicViewsGenerateBridge`, `RunicViewsBuildFrontend` and `RunicViewsCopyFrontend` are extension points; hook other targets onto an MSBuild target ([MSBuild properties and items](msbuild.md)). No documented setting changed |

Details: 0.21.0 [Breaking changes](../eng/release/notes/0.21.0.md#breaking-changes).

### Behaviour

| 0.20 | 0.21 |
| --- | --- |
| `Runic.Application.Views.Translations` required Runic Translations `[0.12.0, 0.13.0)` | It requires `[0.13.0, 0.14.0)`: move every Translations package, NuGet and npm, to 0.13.0, and replace `.Add(` with `.AddCatalog(` where a `TranslationContext.CreateBuilder()` chain registers a catalog. In-page editing reads only `RUNIC_DEV_ALLOW`; rename a `RUNIC_TRANSLATIONS_EDIT_ALLOW` ([Translations 0.13.0 notes](https://github.com/Runic-Artifex/runic-translations-sdk/blob/v0.13.0/eng/release/notes/0.13.0.md#upgrading-from-012)). The tools still bundle Command Line 0.13.0 |
| The development source map's `format` was `runic-bridge-sources/1`, and `/__runic/handlers` answered `runic-handlers/1` | `runic.views.bridge-sources/1` and `runic.vite.handlers/1`, with the same content. A tool of your own that reads `sources.json` or `/__runic/sources` accepts the new name; vite-plugin-runic still reads an old map through 0.21 |
| `/__runic/state` and `/__runic/diagnostics` answered any client the Vite server admitted, and any client could send Runic's HMR events | They answer loopback and the hosts and networks of `runic({ allow })` or `RUNIC_DEV_ALLOW`, `/__runic/state` refuses pages of another origin, and HMR events from other clients are ignored. With `server.allowedHosts: true` Runic checks `Host` itself. A tool that reads the state from another machine needs that machine in the allow list. On Linux, open-in-editor admits only the dev server's user |
| On Windows, `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS` with `--remote-debugging-port` opened a DevTools Protocol endpoint in any build, also with `DevTools` off | Unless `DOTNET_ENVIRONMENT` (or else `ASPNETCORE_ENVIRONMENT`) is `Development`, the WebView2 host removes the variable before it creates its environment, and processes the application starts no longer inherit it. `DesktopWindowOptions.BrowserArguments` is not changed. Run with `DOTNET_ENVIRONMENT=Development` to debug a build this way ([debugging](debugging.md#the-browsers-developer-tools-per-engine)) |
| A client that a binding kept for its `keepAlive` period was taken over by the next binding of the same View, also after a new mock Bridge | It is taken over only on its own Bridge; `installMockBridge` releases the kept clients at once, and a suite with one Bridge calls `releaseKeptViews()` from `@runic-artifex/views/mock` after each test ([Client lifetime](../packages/web/views/README.md#client-lifetime)) |

Details: 0.21.0 [Upgrading from 0.20](../eng/release/notes/0.21.0.md#upgrading-from-020).

### Templates

Nothing has to change: applications created from the 0.20 template keep working. These rows bring one up to the 0.21
template:

| 0.20 | 0.21 |
| --- | --- |
| `.vscode/launch.json`'s `Attach to WebView2 (Windows)` | `Attach to the page (JavaScript)`, the same attach on port 9222 for Windows and Linux, a `Window with JavaScript debugging (Linux)` configuration and a `Window + WebKitGTK (Linux)` compound ([details](../eng/release/notes/0.21.0.md#javascript-debuggers-attach-to-the-window-on-linux-1029-preview)) |
| No IDE JavaScript debugging on macOS | A `Window in Chrome` launch configuration and a `runic: dev --browser` task in `.vscode/tasks.json` ([details](../eng/release/notes/0.21.0.md#debug-the-page-in-chrome-on-every-os-dotnet-runic-dev---browser-1053)) |
| SvelteKit: `@sveltejs/kit` 3.0.0 and `@sveltejs/adapter-static` 4.0.0 | `@sveltejs/kit` 3.1.1 and `@sveltejs/adapter-static` 4.0.1, which fix [GHSA-mw6w-2fmv-pvw3](https://github.com/advisories/GHSA-mw6w-2fmv-pvw3) and [GHSA-jf9x-2fg2-hx4w](https://github.com/advisories/GHSA-jf9x-2fg2-hx4w); the template's static output was not affected |

### Hosted applications

Nothing changes for a host that does not opt in. Hosted applications ([`RUNICDESK103`](experimental.md#raxdesk103)),
the side panel ([`RUNICDESK104`](experimental.md#raxdesk104)) and the close drain
([`RUNICDESK105`](experimental.md#raxdesk105)) stay experimental, with these changes:

| 0.20 | 0.21 |
| --- | --- |
| Trusted component mode from `@runic-artifex/views/component`, and `runic({ component })` from `@runic-artifex/vite-plugin-runic` | Import `defineRunicComponent`, `connectComponentBridge` and the `RunicComponent*` types from `@runic-artifex/views/experimental`, and `runic` from `@runic-artifex/vite-plugin-runic/experimental` for the `component` option. `./component` is removed, and the root entry's `runic` throws for `component` |
| `RunicHostedDialogKind.OpenFolder`, `OpenFolders` (also on `RunicTestDialogKind`) | `OpenDirectory`, `OpenDirectories` |
| `RunicHostedWindow.Presentation` | `RunicHostedWindow.DesktopWindow` |
| `RunicHostedRegion.DetachAsync`, `MoveToAsync` returned `Task`, `SetAppearanceAsync` `Task<bool>` | `ValueTask` and `ValueTask<bool>`; a caller that stores the task calls `.AsTask()` |
| `RunicHostedRegionEventArgs.Reason` was a `string` | An open enum `RunicHostedRegionDetachReason` (`Removed`, `Reload`, `Crashed`, `Host`, `Closed`) |
| `RunicTestDialogRequest.Kind` was the wire kind (`string`), beside `DialogKind`; `RunicTestPresentationRequest.Kind` a `string` | `RunicTestDialogRequest.Kind` is the `RunicTestDialogKind` and `DialogKind` is removed; `RunicTestPresentationRequest.Kind` is an open enum `RunicTestPresentationKind` (`SetFullScreen`) |
| A window or panel that closed while `OpenSidePanelAsync` ran threw `ObjectDisposedException` (`RUNICDESK104`) | `OpenSidePanelAsync`, `MoveToEdgeAsync` and `SetWidthAsync` refuse with the new `DesktopSidePanelRefusal.Closed` |
| `RunicCloseDrain.KeepsWindow` (`RUNICDESK105`) | `RunicCloseDrain.KeepWindow` |
| On Linux, a guest that held capabilities without running as root counted as not elevated | It runs elevated: it refuses hosted mode with `guest-elevated`, or with both opt-ins `guest-elevated-host-not-elevated`. In a root elevated pair the parent must hold every capability the guest holds |

The host protocol's wire tokens are unchanged.

Details: 0.21.0 [Experimental features and how to opt in](../eng/release/notes/0.21.0.md#experimental-features-and-how-to-opt-in).

## From 0.21 to 0.22

0.22.0 makes published applications smaller and adds Visual Studio debugging through Runic DevKit. It deprecates two
things for removal in 0.23 and graduates the side panel and the close drain. Update every Runic NuGet and npm package
to 0.22.0 together and rebuild, so that the generated clients and Bridges are regenerated. The Views protocol and the
generated TypeScript are unchanged, so a 0.21 page and a 0.22 host connect. An application that uses Runic Translations
moves every Translations package, NuGet and npm, to 0.14.0. Runic Command Line stays at 0.13.0. Update Runic's editor
extensions to 0.22.0 too.

### Deprecated in 0.22, removed in 0.23

| 0.21 | 0.22 |
| --- | --- |
| A page loads the host-named copy of the Views client, `runic-desktop-views.js` (Runic Desktop) or `runic-cswebui.js` (CS-WebUI) | Load `runic-views.js` (`<script src="runic-views.js"></script>` after `webui.js`), as the templates already do. The host-named copy still works in 0.22 but logs one console warning; 0.23 removes it. A project that references more than one host, such as Runic Desktop and CS-WebUI, sets `RunicApplicationHost` (`desktop` or `cswebui`), or the build copies no `runic-views.js` (`RUNICBRIDGE019`). Rename a copy of your own under the old name to `runic-views.js` |
| `import { onBridgeDraining } from "@runic-artifex/views/experimental"` | `import { onBridgeDraining } from "@runic-artifex/views"`. The `./experimental` re-export still works in 0.22, marked `@deprecated`; 0.23 removes it |

Details: 0.22.0 [Upgrading from 0.21](../eng/release/notes/0.22.0.md#upgrading-from-021).

### Graduated

The side panel ([`RUNICDESK104`](experimental.md#retired)) and the close drain ([`RUNICDESK105`](experimental.md#retired))
are stable, and their API is unchanged since 0.21. Remove `RUNICDESK104` and `RUNICDESK105` from `<NoWarn>` and their
`#pragma warning disable`/`restore` lines; a leftover suppression is harmless.

Details: 0.22.0 [The side panel and the close drain are stable](../eng/release/notes/0.22.0.md#the-side-panel-and-the-close-drain-are-stable).

### Behaviour

| 0.21 | 0.22 |
| --- | --- |
| `Runic.Application.Views.Translations` required Runic Translations `[0.13.0, 0.14.0)` | It requires `[0.14.0, 0.15.0)`: move every Translations package, NuGet and npm, to 0.14.0, and keep `Runic.Translations` and `Runic.Translations.Build` at the same version, since the 0.14 catalog needs the 0.14 runtime. `dotnet runic doctor` checks for 0.14.0 ([Translations 0.14.0 notes](https://github.com/Runic-Artifex/runic-translations-sdk/blob/v0.14.0/eng/release/notes/0.14.0.md#upgrading-from-013)) |
| `dotnet publish -r <rid>` of a Runic Desktop application (framework-dependent, or self-contained without trimming) shipped every operating system's `Runic.Platform` assemblies | It ships only its own operating system's. Code of your own that calls another operating system's `Runic.Platform` API from a method that also runs on this one, even behind `OperatingSystem.IsWindows()`, now throws `FileNotFoundException`: move the call into a method of its own (`[MethodImpl(MethodImplOptions.NoInlining)]`), or set `<RunicPublishAllPlatformAssemblies>true</RunicPublishAllPlatformAssemblies>`. Builds, `dotnet run`, publishes without `-r`, trimmed and NativeAOT publishes and every `dotnet runic package` output are unchanged |
| `RunicDesktopServer=None` in a project that also referenced `Runic.Desktop.Kestrel` still served windows through Kestrel | `None` turns the presentation server off, as documented: a trimmed or NativeAOT build keeps neither server, and a window fails with `presentation-server-unavailable`. Build warning [`RUNICDESK007`](diagnostics.md#raxdesk007) reports the combination; remove `RunicDesktopServer` to use the referenced server |
| `RunicAssetsDist` and `AssetArchive.Write*` stored each path's content separately | A frontend with identical files stores them once (archive schema `runic.assets.archive/2`). An archive packed with 0.22 needs Runic.Assets 0.22 to read it: update an application that embeds such an archive through `RunicAssetsEmbeddedArchive` with an older Runic.Assets. Archives without duplicate content are unchanged |
| On Linux and macOS, a CS-WebUI window served blobs and uploads through `HttpListener` | Through Runic's own loopback HTTP/1.1 server, with the same URLs and checks. It answers `400` to ambiguous body framing, bare CR or LF line ends, dot segments and repeated `Host`, `Origin` or upload headers, and limits request heads, connections and idle time ([security guide](security.md)). Windows keeps http.sys |
| `vite dev` source maps named `sources` relative to the module | `runic()` makes them absolute file paths, so Visual Studio's JavaScript debugger binds breakpoints in `Frontend/src`. A tool of your own that reads the development server's source maps accepts absolute paths. `vite build` output is unchanged |
| `dotnet runic doctor`'s `compatibility-set` check failed on packages outside the train whose IDs start with `Runic` | It checks exactly the train's packages, and warns when a Runic Command Line or Runic Translations package is older than the train's version or of another minor version. `package-manager` accepts npm 11.12.1 or later with a warning |
| Generated Bridges created their descriptors per instance, one codec class per member | Each assembly gets `RunicShared.*.Bridge.g.cs` files with shared codecs, command runners and a descriptor table reader. Only the generated C# in `obj/` changes. `ToolkitCommandInspector.DescriptorFor` keeps its signature, but the Runic generator no longer calls it |

Details: 0.22.0 [Behaviour and output changes](../eng/release/notes/0.22.0.md#behaviour-and-output-changes).

### Templates

Nothing has to change: applications created from the 0.21 template keep working. These rows bring one up to the 0.22
template:

| 0.21 | 0.22 |
| --- | --- |
| Runic Desktop: a `<Project> (WebView2 script debugging)` launch profile in `Properties/launchSettings.json` | Removed: it does not work in Visual Studio 2026. Delete the entry with `"jsWebView2Debugging": true` and use Debug the Window of [Runic DevKit for Visual Studio](https://github.com/Runic-Artifex/runic-editors/blob/main/visualstudio/README.md) ([Visual Studio](debugging.md#visual-studio)) |
| No `.vsconfig` | A `.vsconfig` naming the .NET desktop development workload and JavaScript diagnostics, which Visual Studio offers to install; copy it from a new project into the directory of your solution |
| CS-WebUI: no JavaScript debugging launch profile | A `(CS-WebUI script debugging)` launch profile that opens the Chromium debugging port 9225 in Development ([CS-WebUI pages in a JavaScript debugger](debugging.md#cs-webui-pages-in-a-javascript-debugger)) |
| `.vscode/extensions.json` recommends `runic-artifex.runic` | `runic-artifex.runic-devkit`, the VS Code extension's new ID |
| Angular CLI build: `@angular/build` and `@angular/cli` 22.2.4 with a `vite` override (and for pnpm a `pnpm-workspace.yaml`) | 22.2.7 without the override: `@angular/build` now depends on Vite 8.3.5. After moving to `@angular/build` 22.2.5 or later, remove the `vite` override from `package.json`, and for pnpm from `pnpm-workspace.yaml`. `--angular-build vite` projects are unchanged |

Details: 0.22.0 [Upgrading from 0.21](../eng/release/notes/0.22.0.md#upgrading-from-021).

## From 0.22 to 0.23

0.23.0 closes the open work before 1.0: it removes what 0.22.0 deprecated and adds no deprecations of its own. Update
every Runic NuGet and npm package to 0.23.0 together and rebuild, so that the generated clients and Bridges are
regenerated. Views protocol 4 is unchanged, so a 0.22 page and a 0.23 host connect. An application that uses Runic
Translations moves every Translations package, NuGet and npm, to 0.15.1; one that uses Runic Command Line itself moves
to 0.14.0. Update Runic's editor extensions to 0.23.0 once they are published.

### Removed in 0.23

| 0.22 | 0.23 |
| --- | --- |
| A page loads `runic-desktop-views.js` (Runic Desktop) or `runic-cswebui.js` (CS-WebUI), which logged a deprecation warning | Load `runic-views.js` (`<script src="runic-views.js"></script>` after `webui.js`). The build no longer copies the host-named copy, so such a page gets no Bridge, and the build reports warning `RUNICBRIDGE019` naming the page |
| `import { onBridgeDraining } from "@runic-artifex/views/experimental"`, deprecated | `import { onBridgeDraining } from "@runic-artifex/views"`, the same function. `./experimental` no longer exports it, so the old import fails to compile (TypeScript) or to bundle |
| Code that names a type removed in 0.9 or 0.13 failed with `CS0619`, whose message named the replacement: `RunicBridgeJsonIgnoreAttribute`, `IAsyncBridgeTransport`, `IBridgeUtf8Transport`, `IBridgeArguments` (`Runic.Application.Views`), `RunicReactiveSchedulerProvider`, `IRunicReactiveSchedulerProvider` (`Runic.Application.Views.ReactiveUI` and `.Reactive`), `BridgeTestArguments` (`Runic.Application.Testing`), `INativePickerOwner` (`Runic.Platform.Runtime`) | These error tombstones are gone, so such code fails with `CS0246`. The replacements are in [Removed types](#removed-types) |
| vite-plugin-runic read a development source map (`sources.json`) of the 0.20 name `runic-bridge-sources/1` as `runic.views.bridge-sources/1` | It reads only `runic.views.bridge-sources/1`; a map with the old name counts as none. Only a 0.20 generator writes it: rebuild, which regenerates the map |

Details: 0.23.0 [Upgrading from 0.22](../eng/release/notes/0.23.0.md#upgrading-from-022).

### Behaviour

| 0.22 | 0.23 |
| --- | --- |
| `Runic.Application.Views.Translations` required Runic Translations `[0.14.0, 0.15.0)`; the tools bundled Runic Command Line 0.13.0 | It requires `[0.15.1, 0.16.0)`: move every Translations package, NuGet and npm, to 0.15.1, and keep `Runic.Translations` and `Runic.Translations.Build` at the same version, since the 0.15 catalog (RMF2 runtime ABI 5) needs the 0.15 runtime. An application with ESM translations regenerates them with 0.15.1, which a build with the 0.15.1 Vite plugin or tool does. `dotnet-runic`, `Runic.Create` and the asset packer bundle Command Line 0.14.0; an application that uses Command Line itself moves to 0.14.0. `dotnet runic doctor` checks for both ([Translations 0.15.0 notes](https://github.com/Runic-Artifex/runic-translations-sdk/blob/v0.15.0/eng/release/notes/0.15.0.md#upgrading-from-014), [Translations 0.15.1 notes](https://github.com/Runic-Artifex/runic-translations-sdk/blob/v0.15.1/eng/release/notes/0.15.1.md)) |
| `dotnet runic dev --browser` served the Window at `http://127.0.0.1:9224/` | At `http://<label>.localhost:9224/`, with a random label for each `dev` run, for one browser admitted by a one-time code; `127.0.0.1:9224` and `localhost:9224` answer 403. Open the `[dev] Browser:` line's address or `obj/runic/dev-browser.html`, match the page by URL with `http://*.localhost:9224/*`, and read `browser.codeFile` from the session file, whose `browser.url` and `browser.windows[].url` are now patterns with `*` for the label. `dev` listens on 127.0.0.1 and `[::1]` and moves `--browser` to another port when either holds 9224 ([Debug the page in Chrome](../tools/RunicArtifex.Tool/README.md#debug-the-page-in-chrome---browser), [security guide](security.md#development-server)) |
| A bridged ReactiveUI `Interaction` always gave the page two minutes; `ViewQuestion` and `BridgeInteractionRouter` took at most ten minutes | `[RunicInteractionTimeout]` sets the lifetime, up to 24 hours or `Timeout.Infinite`. Without the attribute nothing changes. A page built before 0.23 still aborts its handler after ten minutes: rebuild the frontend with 0.23 for longer questions ([Interaction lifetime](../packages/dotnet/RunicArtifex.Application.Views.ReactiveUI/README.md#interaction-lifetime)) |
| A trimmed or NativeAOT publish kept the Bridge blob and upload machinery | It leaves it out when no Bridge of the application or its references uses `RunicBlob` or `RunicUpload`: the page gets no upload grant, and `client.upload` rejects with `unavailable`. Set `<RunicBridgeBlobs>true</RunicBridgeBlobs>` when only reflection reaches a `RunicBlob`. Builds, `dotnet run` and untrimmed publishes are unchanged |
| An application without `ApplicationIcon` had the .NET default executable icon and generic Runic Desktop window icons | The build derives the Windows executable's icon, the default window icon (Windows, and macOS outside a bundle) and the macOS development bundle's `icon.icns` from `icons/icon.png` or `RunicPackageIcon`. An icon that is not a square PNG of at least 256 px is warning `RUNICICON001` to `RUNICICON003`, which fails a build that treats warnings as errors: replace the icon, or set `<RunicApplicationIconGenerationEnabled>false</RunicApplicationIconGenerationEnabled>`. An application with its own `ApplicationIcon` keeps it, and its windows now show it ([the application icon](packaging.md#the-application-icon)) |
| `RunicDevelopmentOnlyViews` and `RunicBridgeBlobs` silently took another value, such as `false`, as `auto` | Such a value is warning `RUNICBRIDGE075`; the build still goes on as `auto` ([MSBuild properties](msbuild.md)) |
| CS-WebUI (preview): a guarded Window in a `UseWebView` window closed unguarded, and a close drain closed at once | `Runic.Application.Views.CsWebUi` needs CsWebUi 2.5.0-beta.4.10. On Windows and Linux a `UseWebView` window stays open while `CanCloseAsync` decides, and drains a closing Window with `RunicCsWebUiHostOptions.CloseDrain`. Serve-only mode drains on both hosts. The Development DevTools Protocol endpoint runs in a temporary browser profile of the run's own; a `WebUiWindow.SetCustomParameters` or `SetProfile` in `ConfigureWindow` replaces the endpoint or that profile ([CS-WebUI pages in a JavaScript debugger](debugging.md#cs-webui-pages-in-a-javascript-debugger)) |

Details: 0.23.0 [Behaviour and output changes](../eng/release/notes/0.23.0.md#behaviour-and-output-changes) and
[Fixes](../eng/release/notes/0.23.0.md#fixes).

### Templates

Nothing has to change beyond the `--browser` launch configuration: applications created from the 0.22 template keep
working. These rows bring one up to the 0.23 template:

| 0.22 | 0.23 |
| --- | --- |
| `.vscode/launch.json`: `Window in Chrome` opens `"url": "http://127.0.0.1:9224/"` | `"file": "${workspaceFolder}/obj/runic/dev-browser.html"`, the page that admits the browser and opens the session's address. The old URL answers 403 in 0.23 |
| `.vscode/launch.json`: `Attach to the page (JavaScript)` names no address | `"address": "127.0.0.1"`, since `dev`'s debugging endpoint now also listens on `[::1]` |
| `.vscode/tasks.json`: the `dotnet runic dev` tasks' `$msCompile` matcher | A pattern that skips the `[host] `, `[app] ` or `[vite] ` label, so a build error after an edit opens its file; copy the `problemMatcher` from a new project ([IDE contract](../tools/RunicArtifex.Tool/README.md#ide-contract)) |
| `icons/icon.ico` and an `ApplicationIcon` line in the project | Neither: the build derives the `.ico` from `icons/icon.png`. Delete both to use the derived icon |
| No developer tools menu item | View ▸ Developer Tools in Development on Windows and Linux, `DesktopMenuItem.OpenDevToolsCommandId` ([Runic.Desktop](../packages/dotnet/RunicArtifex.Desktop/README.md#the-webview2-devtools-window-and-devtools-extensions)) |
| Translations: `dotnet-runic-translations`, `Runic.Translations`, `.Build` and `@runic-artifex/vite-plugin-runic-translations` 0.14.0 | 0.15.1 |

Details: 0.23.0 [Upgrading from 0.22](../eng/release/notes/0.23.0.md#upgrading-from-022).

## From 0.23 to 0.24

0.24.0 adds library projects, split CI and the IDE run and debug work, and changes every generated Views contract
string once. Update every Runic NuGet and npm package to 0.24.0 together, rebuild, and commit the regenerated clients.
Views protocol 4 is unchanged, so a 0.23 page and a 0.24 host connect. A project that generates Views clients needs
Node.js or Bun when it builds, and the toolchain floor is .NET SDK 10.0.404 and Node 24.22.3. An application that uses
Runic Translations moves every Translations package, NuGet and npm, to 0.16.0; one that uses Runic Command Line itself
moves to 0.15.0. Update Runic's editor extensions to 0.24.0 once they are published.

### Views contracts

Rebuild after the upgrade and commit the regenerated clients: every contract string in them changes once.

| 0.23 | 0.24 |
| --- | --- |
| A View's contract `{ViewModel}:{fingerprint}` carried one hash of every View of the assembly (`runic-bridge-contract-v6`); a change to one View changed every View's contract | Each View has its own fingerprint, `runic.views.fingerprint/1`, a hash of the View's contract IR ([contract IR, Fingerprint](../specs/application/contract-ir.md#fingerprint)), and a change to one View changes only its contract. Every `bridgeContract`, mock `contract`, `runicClientContracts` entry and interaction or view request contract in generated clients changes once. Rebuild, commit the generated clients, and republish a client library's package with them, since an application compares its library's contracts at compile time (TS2344 in `runic-client-modules.ts`) |
| An operation started by 0.23 and recovered after the upgrade | `unknown`: its contract fingerprint changed. Start it again |
| Generated TypeScript escaped `+`, `&`, `'`, `<`, `>`, a backtick and non-ASCII characters in string literals as `\uXXXX`, as the .NET generator did | The emitter writes string literals with `JSON.stringify`: `"höhe"` instead of `"h\u00F6he"`. The values are the same; a committed client with such strings changes once when it is regenerated |
| A test that built an operation or interaction contract with `BridgeContractShape.Compute(typeof(TModel))` | That is now only Hot Reload's shape hash, which the generated Bridge carries as `ContractShape`. `RunicViewDriver<TModel>` and `RunicTestPresentation<TModel>` send the generated contracts themselves; read a contract from the generated client (`bridgeContract`) or the `open` reply of a connection that lists `view-contract/1` |
| Code that read a generated field descriptor's members: `EditorFields.title.constraints`, `.kind`, `.read`, `.write`, `.choices`, or spread a descriptor to override one (`{ ...EditorFields.title, write }`) | The members are under the `fieldMembers` symbol (sdk#1395), so a field below a member can be named `name`, `read` or `errors`: read `EditorFields.title[fieldMembers].constraints` or `fieldDefinition(EditorFields.title).constraints`, and spread `EditorFields.title[fieldMembers]`. A hand-written object typed `BridgeField` is a `FieldDefinition` (or `BridgeFieldMembers`). `useField`, `injectField`, `bindField` and `createFieldController` take the descriptors as before ([Fields](../packages/web/views/README.md#fields)) |

Details: 0.24.0 [Breaking changes](../eng/release/notes/0.24.0.md#breaking-changes).

### Build, tools and packages

| 0.23 | 0.24 |
| --- | --- |
| `Runic.Application.Views.Translations` required Runic Translations `[0.15.1, 0.16.0)`; the tools bundled Runic Command Line 0.14.0 | It requires `[0.16.0, 0.17.0)`: move every Translations package, NuGet and npm, to 0.16.0. Runic's catalog and the ESM output are those of 0.15, so pages and generated modules are unaffected. `dotnet-runic`, `Runic.Create` and the asset packer bundle Command Line 0.15.0, which leaves `--version` out of a command's help and changes some usage errors: update tests that compare such text. `dotnet runic doctor` checks for both ([Translations 0.16.0 notes](https://github.com/Runic-Artifex/runic-translations-sdk/blob/v0.16.0/eng/release/notes/0.16.0.md#upgrading-from-015), [Command Line 0.15.0 release](https://github.com/Runic-Artifex/runic-cli-sdk/releases/tag/v0.15.0)) |
| `doctor` accepted .NET SDK 10.0.403 and Node 24.22.1 | It fails below SDK 10.0.404 (runtime 10.0.15) and wants Node 24.22.3 or a later Node 24, or Node 26; `RUNICBRIDGE033` warns on an older SDK. Rebuild self-contained and NativeAOT packages, which embed the runtime |
| The .NET generator wrote the TypeScript clients | `@runic-artifex/views/codegen` writes them from the contract IR, run with Node.js or Bun, so a project with `RunicApplicationFrontendGenerationEnabled=true` needs `node` or `bun` on `PATH` (or `RunicApplicationFrontendCodegenRuntime`), also without a frontend; otherwise [`RUNICBRIDGE084`](diagnostics.md#raxbridge084). A frontend that declares `@runic-artifex/views` uses its own emitter, so it must be 0.24 or later; the build installs the frontend's packages before it generates the clients. A publish from a web bundle needs neither |
| `Runic.Desktop.NativeServer` shipped `librunic_server.*` and `runic_server.*`, C ABI 5 | `librax_server.*` and `rax_server.*`, C functions `rax_server_*`, ABI 6. A `RunicDesktopNativeServerLibraryDirectory` holds the new names; an application's own Rust library depends on `runic-artifex-server` at `v0.24.0` and names it with `use rax_server as _;` ([NativeAOT and an application's own Rust library](../packages/dotnet/RunicArtifex.Desktop.NativeServer/README.md#nativeaot-and-an-applications-own-rust-library)) |
| `AssetArchive` readers accepted Deflate64 entries, CRC-32 mismatches, a non-UTF-8 manifest, duplicate manifest members and numeric `cacheMode` values | They follow the [reader rules](../specs/assets/archive-v1.md#reader-rules) and reject such archives with `InvalidDataException`. Archives that the packer and `AssetArchive.Write*` write are unaffected; write another tool's Deflate64 archive again with the packer |
| `[RunicInclude]` was not read | With `[RunicPublication(RunicPublicationMode.Explicit)]` only marked members are published. `[RunicInclude]` with `[RunicIgnore]` is error `RUNICBRIDGE077`, on a field, static, non-public or inherited property or an indexer warning `RUNICBRIDGE078` ([Which members are published](../packages/dotnet/RunicArtifex.Application.Views/README.md#which-members-are-published)) |
| A client library's frontend package was not built (`RunicApplicationFrontendBuildEnabled` `false` in a library) | It is `auto`: a package with a `build` script builds, and installs its packages for that. Set `false` to keep building it yourself. A frontend in a Bun, npm or pnpm workspace installs once at the workspace root, with the root's lock file and package manager ([JavaScript workspaces](../packages/dotnet/RunicArtifex.Application.Views/README.md#javascript-workspaces)) |
| `dotnet runic dev` ran the Window without a launch profile | It uses the first `Project` profile of `Properties/launchSettings.json`, as `dotnet run` does, and passes both the project's `StartArguments` and the profile's `commandLineArgs` (`RAPPDEV1020`). `--no-launch-profile` restores 0.23's behaviour |
| `dotnet runic dev` turned the frontend build off for every project it built | It names its project in `RunicApplicationFrontendDevSessionProject`, and the build installs the frontend packages; with `--no-build` missing packages stop `dev` with `RAPPDEV1008`. Views targets older than the tool warn with `RAPPDEV1019` |
| `@runic-artifex/views` compared a `hello` reply's version only for `Runic.Application.Views` | It compares the reply's `release`, whatever the producer is called, and names the producer in the message. For the 0.25 rename window, routes that start with `rax.` are reserved, and the menu bar is also served as `rax.menu-bar` ([rename window](../specs/application/README.md#rename-window)) |

Details: 0.24.0 [Upgrading from 0.23](../eng/release/notes/0.24.0.md#upgrading-from-023) and
[Behaviour and output changes](../eng/release/notes/0.24.0.md#behaviour-and-output-changes).

### Templates

Applications created from the 0.23 template keep working. These rows bring one up to the 0.24 template:

| 0.23 | 0.24 |
| --- | --- |
| `.vscode/tasks.json`: the `dotnet runic dev` tasks' pattern files a copy of a failure under `dev`'s sentence "…, so dev did not start: …" | A file that holds no `": "` and a subcategory without a colon; copy the `problemMatcher` from a new project ([IDE contract](../tools/RunicArtifex.Tool/README.md#ide-contract)) |
| An argument for Debug builds only, such as `/mock`, in the launch profile's `commandLineArgs` | In `StartArguments` in a Debug-conditioned `PropertyGroup`, which `dotnet run`, `dev`, Visual Studio and Runic DevKit read ([Arguments for Debug builds](debugging.md#arguments-for-debug-builds)) |
| Translations: `dotnet-runic-translations`, `Runic.Translations`, `.Build` and `@runic-artifex/vite-plugin-runic-translations` 0.15.1 | 0.16.0 |
| One project | `--library <Name>` creates a solution with the application and a client library ([`dotnet new runic-app --library`](../eng/release/notes/0.24.0.md#a-solution-with-a-client-library-dotnet-new-runic-app---library)); an existing application adds one as [Share ViewModels and their clients through a library](../packages/dotnet/RunicArtifex.Application.Views/README.md#share-viewmodels-and-their-clients-through-a-library) describes |

Details: 0.24.0 [Upgrading from 0.23](../eng/release/notes/0.24.0.md#upgrading-from-023).

## From 0.24 to 0.25

0.25.0 is the Runic Artifex rename (D079), made once before 1.0 while the users are few. Every package, namespace,
assembly, type prefix, build name, diagnostic code, environment variable, file name, tool command, template and
protocol name moves from `Runic`: registry IDs, namespaces and assemblies take the long form `RunicArtifex`, and
commands, files, type prefixes, build names, diagnostic codes, variables and wire names take the short form `rax`,
`Rax` or `RAX`. Apart from the names, 0.25 changes no API; the one other change is Views protocol 5, below.

Move every NuGet and npm package to 0.25.0 together under its new name, rebuild, and commit the regenerated clients.
`RunicArtifex.Application.Views.CsWebUi` and `RunicArtifex.Spelling` are `0.25.0-preview.1`. An application that uses
Runic Artifex Translations moves every Translations package, NuGet and npm, to `RunicArtifex.Translations*` 0.17.0,
Translations' own rename release
([Translations 0.17.0 notes](https://github.com/Runic-Artifex/translations/blob/v0.17.0/eng/release/notes/0.17.0.md#upgrading-from-016));
one that uses Runic Artifex Command Line itself moves to `RunicArtifex.CommandLine` 0.16.0
([Command Line 0.16.0 release](https://github.com/Runic-Artifex/command-line/releases/tag/v0.16.0)). The tools bundle
Command Line 0.16.0. Update the editor extensions, Runic Artifex DevKit, to the release that follows 0.25 once it is
published. The GitHub repositories moved too: `Runic-Artifex/runic-sdk` is `Runic-Artifex/sdk`, and
`runic-cli-sdk`, `runic-translations-sdk`, `runic-editors` and `runic-site` are `command-line`, `translations`,
`editors` and `site`; GitHub redirects the old addresses.

### Move a project with `rax migrate`

`migrate`, a command of the core tool, makes the rename in a project. The tool's README describes every file kind it
rewrites, its options and its report, in
[Migrate a project to the Runic Artifex names](../tools/RunicArtifex.Tool/README.md#migrate-a-project-to-the-runic-artifex-names). The steps:

1. Commit your work first. `migrate` refuses a Git working tree with uncommitted changes, and a folder outside Git,
   unless you pass `--force` (`RAXTOOL1015`, `RAXTOOL1016`); `--dry-run` refuses them too, so use `--force --dry-run`
   to preview a dirty tree. It moves files with `git mv`, so the diff shows each move.
2. From the solution or project root, run it through `dnx`, since the tool manifest still names `dotnet-runic`:

   ```sh
   dnx RunicArtifex.Tool@0.25.0 migrate --dry-run   # prints the plan, line by line
   dnx RunicArtifex.Tool@0.25.0 migrate
   ```

   Add `--include-scripts` to rewrite scripts as well (below). Once the manifest names `RunicArtifex.Tool`, the same
   command is `dotnet rax migrate`, or `rax migrate` with the tool installed globally; a second run has nothing to do.
3. `migrate` rewrites the names that 0.25 renamed and only those:
   - package references and versions, which it sets to this release's (0.25.0, Command Line 0.16.0, Translations
     0.17.0), and the tool manifest (`dotnet-runic` becomes `RunicArtifex.Tool` with the command `rax`, and
     `dotnet-runic-translations` becomes `RunicArtifex.Translations.Tool` with `rax-translations`);
   - `using` directives and qualified names, the packages' public types and members, build properties, items and
     targets, and diagnostic codes in `NoWarn`, `WarningsAsErrors`, `#pragma` and `.editorconfig`;
   - Translations' catalogs (`runic.json` to `rax.json`, `*.rmf2` to `*.ramf2`, the `runic:` markup and function
     names; it never changes message text), the `.runic` folders and `.gitignore`;
   - `package.json` (the Vite plugins, and every `@runic-artifex/*` version raised to this release's), the Vite
     configuration (`rax()`), and the names your TypeScript, Svelte, Vue and HTML files import from the packages;
   - with `--include-scripts`, also scripts, CI workflows, `.env`, `launchSettings.json`, `package.json` scripts and
     `.vscode/*.json`: `dotnet runic`, `RUNIC_*` variables, task labels, `dnx` and `dotnet new` lines.

   It deletes a `packages.lock.json` that locks a former ID, which the next restore writes again.
4. **Review its report.** It lists what it rewrote, moved and deleted, and what it found but only reports, because a
   rewrite could be wrong: scripts without `--include-scripts`, environment variable names inside C# and TypeScript
   code (such as the template's `RUNIC_LOCALE`), versions that come from an MSBuild property, `.nix` files, upper-case
   `RUNIC.` and `RUNIC-`, names split inside a regular expression (`Runic(Window|View)`), a bare `dotnet-runic` that
   could be the command or the package, `nuget.config` package source mappings, Dependabot and Renovate groups,
   `Runic*` names it does not know, a `runic:` left in a catalog, and the variables 0.25 removed. It neither rewrites
   nor scans Markdown. It exits with code 0 when it rewrote everything, 2 when something is only reported, and 1 when
   it refused to run.
5. Restore, build and commit: `dotnet tool restore`, `dotnet restore --force-evaluate` and `dotnet build`, then commit
   the regenerated clients and the new lock files with the rewritten sources.

Then take the steps that `migrate` leaves to you; its report ends with them too:

- **Microsoft.Extensions.DependencyInjection.** The 0.24 template pins it at 10.0.14, and 0.25's packages need
  10.0.15 or later, so the restore fails with `NU1605` until you raise the reference that the error names. `migrate`
  doesn't change third-party versions.
- **npm lock files.** After `migrate` changed `package.json`, install once without a frozen lock file (`npm install`,
  `pnpm install` or `bun install`, not `npm ci`), so `package-lock.json`, `pnpm-lock.yaml` or `bun.lock` names the
  renamed packages, and commit it.
- **Templates and global tools.** `dotnet new uninstall Runic.Application.Templates`, then
  `dotnet new install RunicArtifex.Application.Templates::0.25.0`; the short names are `rax-app` and `rax-view`, and
  the creator is `dnx RunicArtifex.Create`. For a global tool, `dotnet tool uninstall --global dotnet-runic`, then
  `dotnet tool install --global RunicArtifex.Tool`.
- **What the report lists.** Rename what it found in scripts and CI (`dotnet runic` is now `dotnet rax`, `RUNIC_*`
  variables are `RAX_*`, `dnx Runic.Create` is `dnx RunicArtifex.Create`, `dotnet new runic-app` is
  `dotnet new rax-app`), and move CI caches whose keys name former paths or files. A `nuget.config` mapping for
  `Runic.*`, and Dependabot or Renovate groups, need `RunicArtifex.*`.
- **Variables outside the project.** 0.25 reads only the `RAX_*` spellings. A `RUNIC_*` variable that 0.24 read and
  that a shell profile, the machine or a CI secret still sets is [`RAXBRIDGE086`](diagnostics.md#raxbridge086) while
  its new name is unset: the build fails, `rax` exits 2 for every command but `migrate`, and the application logs it as
  an error at startup and runs without it. Set the new name and remove the former one
  ([former names](environment.md#former-names)). Five variables of `dotnet runic dev` had no reader and are gone with
  no successor (the 0.25.0 notes list them); nothing reports them.
- **Nix (D079.32).** `buildRunicApplication` is `buildRunicArtifexApplication`, its `runicServer` argument is
  `runicArtifexServer`, the modules are `nixosModules.runic-artifex-applications` and
  `homeManagerModules.runic-artifex-applications`, their options are under `programs.runic-artifex.applications`, and
  the package `runic-server` is `runic-artifex-server`. 0.24's names still evaluate, with a warning, for one minor. Point
  the flake input at `github:Runic-Artifex/sdk/v0.25.0`; the template names it `runic-artifex-sdk`
  ([Nix](../nix/README.md)).
- **Runic Artifex DevKit's settings** in VS Code and Visual Studio follow its release after 0.25.
- **Your own names.** `migrate` changes only the names the packages declared: your own types, namespaces and
  properties that start with `Runic` stay yours, and it reports a `Runic*` name it does not know.
- **Tests and scripts that match the text the software shows (D100).** Labels and messages name the products as
  Runic Artifex: the Vite DevTools dock's button and panel (`aria-label="Runic Artifex"`), the DevTools extension
  (Runic Artifex DevTools) with its panel and Elements pane, the Vue DevTools inspector and timeline layer
  (`Runic Artifex Views`, `Runic Artifex Bridge calls`), the Performance track group and the async stack segments
  (`Runic Artifex command …`), Inspect's bar and card (`Runic Artifex Inspect`), the new templates' page heading and
  greeting, and the diagnostics, log messages and `rax` output. A UI test, log filter or script that finds them by
  the 0.24 text needs the new one; `migrate` does not rewrite them.

### What was renamed

| 0.24 | 0.25 |
| --- | --- |
| Package IDs, namespaces and assemblies `Runic.*` (`Runic.Application.Views`, `Runic.Desktop`, …) | `RunicArtifex.*` (`RunicArtifex.Application.Views`, `RunicArtifex.Desktop`, …) |
| The tool `dotnet-runic`, command `dotnet runic` | `RunicArtifex.Tool`, command `dotnet rax` from a tool manifest, `rax` installed globally |
| `dnx Runic.Create`, templates `Runic.Application.Templates` with `runic-app` and `runic-view` | `dnx RunicArtifex.Create`, `RunicArtifex.Application.Templates` with `rax-app` and `rax-view` |
| C# types and members with `Runic` (`IRunicView`, `RunicWindow<T>`, `RunicBlob`, `AddRunicViews()`) | `Rax` (`IRaxView`, `RaxWindow<T>`, `RaxBlob`, `AddRaxViews()`) |
| Build properties, items and targets `Runic*` and `_Runic*` | `Rax*` and `_Rax*` (`RaxApplicationFrontendDirectory`) |
| Diagnostic codes: `RUNICBRIDGE`, `RUNICDESK`, `RUNICPA`, `RUNICDBUS`, `RUNICNAV`, `RUNICEL`, `RUNICICON`, `RUNICWPF`, `RUNICPLAT`, `RUNICASSETS`, `RAPPDEV`, `RAPPPKG`, `RAPPSIZE`, `RAPPSUP`, `RAPPBUNDLE`, `RCREATE`, `RTKSIZE` | `RAXBRIDGE`, `RAXDESK`, `RAXPA`, `RAXDBUS`, `RAXNAV`, `RAXEL`, `RAXICON`, `RAXWPF`, `RAXPLAT`, `RAXASSETS`, `RAXDEV`, `RAXPKG`, `RAXSIZE`, `RAXSUP`, `RAXBUNDLE`, `RAXCREATE`, `RAXTKSIZE`, with the same numbers ([diagnostics](diagnostics.md)) |
| `RUNICP` (Vite plugin), `RAPPCLI` (the tool), `RAS` (the asset packer), `RAV` (the administration verifier) | `RAXVITE`, `RAXTOOL`, `RAXAS`, `RAXVIEWS`, with the same numbers |
| Environment variables `RUNIC_*` | `RAX_*` ([environment](environment.md)) |
| Files and folders `.runic/`, `.runic-*`, `obj/runic/` | `.rax/`, `.rax-*`, `obj/rax/` |
| npm `@runic-artifex/vite-plugin-runic` with `runic()` | `@runic-artifex/vite-plugin-rax` with `rax()`; the other npm packages keep their names |
| TypeScript names with `runic` or `Runic` (`createRunicInstance`, `runicClientContracts`, `RunicBridgeClient`) | `rax` or `Rax` (`createRaxInstance`, `raxClientContracts`, `RaxBridgeClient`) |
| The page's host bridge `__runicBridge`, host-service routes `runic.*`, routes `/_runic/…`, headers `X-Runic-*` | `__raxBridge`, `rax.*`, `/_rax/…`, `X-Rax-*` |
| Views protocol 4, producer `Runic.Application.Views`, the interaction member `ownerEpoch` | Views protocol 5, producer `RunicArtifex.Application.Views`, `ownerSequence` ([Versions and compatibility](../specs/application/README.md#versions-and-compatibility)) |
| JSON contracts `runic.*/n` (`runic.application.tool.doctor/1`, `runic.create/2`, …) | `rax.*/n` (`rax.application.tool.doctor/1`, …), with the same versions |
| Linux entry markers `X-Runic-Registered`, `X-Runic-Application` | `X-Rax-Registered`, `X-Rax-Application` |
| Nix `buildRunicApplication` (`runicServer`), `nixosModules.runic-applications`, `homeManagerModules.runic-applications`, `programs.runic`, `packages.<system>.runic-server` | `buildRunicArtifexApplication` (`runicArtifexServer`), `nixosModules.runic-artifex-applications`, `homeManagerModules.runic-artifex-applications`, `programs.runic-artifex`, `runic-artifex-server`; the former names warn for one minor |

Views protocol 5 is the protocol's one change: the producer's name, the `rax.` routes and `ownerSequence`. A client and a
producer of different protocol versions don't connect, as before, so the page's npm packages and the host's NuGet
packages move together. A test or tool that writes Views messages itself, such as a hand-written `hello`, sends
`"protocol":5` and reads `ownerSequence`.

### What keeps working through 1.0.x

- **Old-name guards (D079.11).** A package of a former ID in the package graph is error
  [`RAXBRIDGE085`](diagnostics.md#raxbridge085), and a former public build property or item that the project still
  sets is [`RAXBRIDGE017`](diagnostics.md#raxbridge017). Each message names the replacement, and the package error
  names `rax migrate`. The guards are reported through 1.0.x and removed in 2.0. A former environment variable is
  [`RAXBRIDGE086`](diagnostics.md#raxbridge086) for one minor (D079.25; see above).
- **Desktop and autostart entries that 0.24 wrote on Linux (D098.1).** A 0.25 application writes the `X-Rax-*`
  markers and still recognises an entry that a 0.24 application marked `X-Runic-Registered` or `X-Runic-Application`
  as its own: registering or enabling again replaces it, and unregistering or disabling removes it
  ([Login startup](../packages/dotnet/RunicArtifex.Platform.Linux.Portal/README.md#login-startup),
  [Registration and D-Bus activation](../packages/dotnet/RunicArtifex.Platform.Linux.Portal/README.md#registration-and-d-bus-activation)).
  The Windows open registration keeps its registry value's name.
- **The rename window of the Views protocol.** Through 1.0.x a client treats `Runic.Application.Views` and
  `RunicArtifex.Application.Views` as the same producer, both route prefixes `runic.` and `rax.` are reserved for
  host services, a host serves the menu bar page under `runic.menu-bar` and `rax.menu-bar`, and it takes the shortcut
  lease value `"runic"` as well as `"rax"` ([rename window](../specs/application/README.md#rename-window)). An
  implementation in another language sends only the new names.
- **Translations data (D096).** Contract fingerprints are the ones 0.16 computed, review files and XLIFF documents
  from 0.16 import, and the language server answers DevKit 0.24 in its former names. The
  [Translations 0.17.0 notes](https://github.com/Runic-Artifex/translations/blob/v0.17.0/eng/release/notes/0.17.0.md#data-from-016-keeps-working-d096)
  list what library authors rebuild.
- **Unaffected.** Secrets that the platform stores (the application names them), the spelling dictionaries' folder,
  WebView2 profiles, the hidden `--output` alias and `dotnet rax support`, both kept until 2.0, and CS-WebUI's own
  packages `CsWebUi` and `CsWebUi.Native`, which keep their names.

### Mixed versions

- **NuGet and npm packages of different releases.** Views protocol 5 is a strict match, so a page built with 0.24's npm
  packages doesn't connect to a 0.25 host (`BridgeError` kind `failed` with one `protocol` diagnostic). Under
  `dotnet rax dev` the development session's names differ too: the session header (`X-Rax-Dev-Session`), the
  WebSocket subprotocol and the `__rax/state` route. `dotnet rax doctor` reports packages of different releases.
  Move `@runic-artifex/vite-plugin-runic` to `@runic-artifex/vite-plugin-rax` 0.25.0 with the NuGet packages, which
  `migrate` does.
- **Old and new IDs in one graph.** A library that still references a `Runic.*` package brings it into the graph
  beside the `RunicArtifex.*` ones, which is `RAXBRIDGE085`. Rebuild such a library against 0.25 and publish it
  again; Runic Artifex packages reference each other at their exact release, as before.
- **Translations and Command Line.** `RunicArtifex.Application.Views.Translations` 0.25.0 requires
  `RunicArtifex.Translations` 0.17; the 0.16 packages of the `Runic.Translations*` IDs are a former family in the
  graph. Command Line is a private dependency of the tools, so an application may use another Command Line version
  itself.
- **Runic Artifex DevKit 0.24** finds a 0.25 project's development session in either spelling. Its release after 0.25
  knows the `rax` names throughout.
