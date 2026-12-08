# Runic host protocol conformance scenarios

Portable scenarios for the [Runic host protocol](../host-protocol.md), `runic-host` version 1, and for the host side of a
desktop application ([application scenarios](#application-scenarios)). They are normative test inputs. An
implementation checks itself with a runner that plays the other side, and reports, for each scenario id, its own
implementation identity and one outcome: pass, fail, unsupported (an optional feature it does not implement) or
excluded (a role it does not implement).

| Role | The implementation under test | The runner plays |
| --- | --- | --- |
| `guest` | A guest application in hosted mode, with the [test application](#test-application)'s Windows | The host: it starts the guest, writes the offer, reads its lines and connects |
| `host` | A host starting a guest | The guest: it reads the offer, writes lines and accepts the host's connection |
| `application` | A desktop host running an application of its own, neither hosted nor hosting, with the [application's test application](#the-applications-test-application) | The development tool, the window's page and the development server ([application scenarios](#application-scenarios)) |

The repository checks the corpus itself in `eng/host-conformance.test.mjs` (`bun run test eng/host-conformance.test.mjs`,
and in the engineering job): every scenario against [`scenario.schema.json`](scenario.schema.json), its id against its
path, and that it is self-contained.

The language-neutral [conformance driver](../../../eng/conformance/README.md) runs the corpus as `host/1`: it plays the
host for the `guest` role and the guest for the `host` role, and talks to the implementation through a small adapter
([`rax.conformance-adapter/1`](../../../eng/conformance/PROTOCOL.md#host-protocol-host1)). For the `host` role, the
host starts a relay guest that relays its standard input and output to the driver, which listens on its own channel.
`bun run conformance dotnet-desktop` runs Runic's .NET guest and host (`IRunicHostedApplications`) and its desktop host
as an application of its own (`RunicDesktopHost`); [`cases.json`](cases.json)
is the case list and [`status/dotnet-desktop.json`](status/dotnet-desktop.json) the expected outcomes
([outcomes](#outcomes-and-statuses)).

### Outcomes and statuses

A case is one scenario. Its outcome for an implementation is:

- `excluded`, for a scenario of a role the implementation does not have (reason `role:guest`, `role:host` or
  `role:application`);
- `unsupported`, when its `requires` names a feature that the implementation does not list: a guest's features are those
  its `hello` reply lists when its application opts in to everything the corpus uses (`allowComponentEmbedding`), and a
  host's those its `hello` lists, which the adapter reports in `describe`. A scenario that needs a [page
  transport](#page-transport) the driver does not know is `unsupported` too. An application scenario's `requires`
  names runner capabilities the adapter lists (`webview`) and Views features, which its `connect` step finds in the
  window's `hello` reply;
- otherwise `pass` or `fail`.

The status file records each case's expected outcome and the comparison follows the driver's rules
([status files](../../../eng/conformance/README.md#status-files)). `runic-host/1` is experimental, so an implementation of
it is at most `preview`.

### Page transport

The [region scenarios](#region-scenarios) make requests of a frame surface or a component as a host page would. The
driver checks them at the HTTP and WebSocket upgrade level only: statuses, the redirect and its fragment, the
`Content-Security-Policy`, `Referrer-Policy`, CORS and cookie headers, and the subprotocol `runic-desktop.<token>`. What a
page sends after the upgrade so that the guest counts it, the bootstrap script's path and the page WebSocket's path belong
to the surface's own page transport, which this corpus does not define. The adapter names its profile in `describe`
(`pageTransport`). The driver knows one:

| Profile | Bootstrap | Page WebSocket | After `101` |
| --- | --- | --- | --- |
| `webui-compat/52f9e75` ([wire profile](../wire-profile.md), private to `Runic.Desktop`) | `webui.js`; a bootstrap with `const SESSION_CREDENTIAL="` carries a credential | `_webui_ws_connect` | The token check: a binary message of 9 bytes, `0xDD`, the bootstrap's `const TOKEN=<n>;` as a little-endian 32-bit number (0 for a component), two zero bytes, `0xF5` and a zero byte |

A guest without a profile the driver knows reports the `frame` and `component` requests, and the `component-url` secret,
`unsupported`. A Runic-owned page transport for regions would be a new profile with its own vectors
([wire profile](../wire-profile.md)).

The [application scenarios](#application-scenarios) speak the Views protocol over the window's page transport, as its
page does ([host bridge](../../application/README.md#host-bridge-page)). The driver knows two profiles for them:

| Profile | Bootstrap and credential | Page WebSocket | Requests, replies and pushes |
| --- | --- | --- | --- |
| `webui-compat/52f9e75` (Runic.Desktop) | `webui.js` in the page's folder or the nearest parent that serves it; its `TOKEN` and `SESSION_CREDENTIAL` | `_webui_ws_connect` beside the bootstrap, after the token check | A call of `__runicViews` with the request as its one argument, and its reply; a raw send to `__runicViewsPush` is a push |
| `native-bridge/1` (the Rust and C++ hosts, [native hosts' bridge wire](../native-bridge-wire.md)) | The adapter's credential for a window; in serve-only the secret that `/_runic/bridge.js` lists for the page's path | `/_runic/bridge` with `rax-bridge.1` and `rax-secret.<secret>` (`/_rax/` after the 0.25 rename) | `<tag> <request>`, `r<tag> <reply>`, `p <push>` |

### Runner seams

A runner drives an implementation only through these seams. An adapter gives the driver each one that its
implementation has (the ops of [`host/1`](../../../eng/conformance/PROTOCOL.md#host-protocol-host1)); in .NET they are
`RunicGuestOptions` members and the test suite's fakes.

| Seam | Role | What the runner needs | In .NET |
| --- | --- | --- | --- |
| Standard input and output | guest | Write the offer line to the guest's standard input, close it, and read its output line by line | `RunicGuestOptions.FromStreams`: the guest runs in the adapter's process on two pipes |
| Process exit | guest | See that the guest ends its process, without ending the runner | `RunicGuestOptions.ExitProcess` records the code |
| Limits | guest, host | Configure the `arrange.limits` of the scenario | `RunicGuestOptions` (`StartTimeout`, `UnauthenticatedTimeout`, `HelloTimeout`, `RequestTimeout`, `MaximumWaitingRequests`) and `RunicHostedApplicationOptions` with `RunicHostedLimits` |
| Privileges | guest | Play a standard user, or an elevated guest without running elevated | `ReadPrivileges`, `RunsElevated` |
| Test application | guest | The Windows, actions and results of the [test application](#test-application), without loading pages | `HostConformanceAdapter` and `ConformanceMenus`, `ConformanceGuardedWindow`, `ConformanceDropWindow` |
| Guest process | host | A guest the host starts that relays its standard input and output to the runner, which listens on its own channel | The driver's relay guest ([PROTOCOL](../../../eng/conformance/PROTOCOL.md#host-protocol-host1)): `--puppet-guest`, with the driver's relay port in `RUNIC_TEST_PUPPET_PORT` |
| Headless windows and the user | host | Windows without a screen, their native menu bars, and the user's clicks, shortcuts, dialogs and context menus ([the host's user](#the-hosts-user)) | `ConformanceHost` with `HostFixture`, `HostedWindowHost`, `FakeHostDialogs`, `HostUser`, `ScenarioPolicy`, `HostedRegionTestPage` |
| Clipboard, monitors and launches | host | Fakes whose content a step sets and an `expect` reads | `RunicTestPlatform` |
| Application process | application | The [application's test application](#the-applications-test-application) as a process of its own, started with the scenario's environment, its standard input and output relayed, its log reported, the address of a window it shows without a screen, and the desktop appearance it reads | `ApplicationConformanceProgram` (the test executable with `--conformance-application`), started by `ConformanceApplication` with a control channel; `HostAppearanceSettings`; a headless `IDesktopWindowHostFactory` |
| Time | guest, host, application | Real time: `advance` waits the named limit; the host role waits at least `guestActivation` | The driver waits the limit and 500 ms, for `guestActivation` at least the adapter's `guestActivationMs`, `RunicHostedWindow.GuestActivationWindow` (2,000 ms) for .NET |
| Timeouts | guest, host | The runner's own wait for a message, a line or a result | The driver: twice its receive timeout (2 × 5 s, scaled by `RAX_TEST_TIMEOUT_SCALE`) |

## Scenarios

A scenario file follows [`scenario.schema.json`](scenario.schema.json) (format `runic.host.scenario/1`). Its `id` is
`{set}.{file}.v{n}` for the file `scenarios/{set}/{file}.json`. `roles` names the role it checks, `requires` the
features it needs, `arrange` the limits and application of the implementation under test, `ids` every identifier it
uses, and `steps` what happens, in order.

### Arrange

- `limits`: `startTimeout`, `stopTimeout`, `unauthenticatedTimeout` (the upgrade's limit), `helloTimeout` and
  `requestTimeout`, in milliseconds, and `waitingRequests`, a count, that the runner configures the implementation
  under test with; for the `host` role also `menuRequests`, a window's menu requests per second, `guestMenuRequests`,
  the guest's menu requests per second across its windows, `dialogs`, the dialogs a guest shows at once, and
  `dialogRate`, the dialogs a guest shows per ten seconds, `serviceRate`, the guest's clipboard and monitor requests per
  second, `launchRate`, its launches per ten seconds, `presentRate`, its requests that can activate a window
  (`present`, `minimize`, `set-visible`, `set-full-screen`, `toggle-maximized`, `maximize`, `restore` and
  `set-placement`) per second, and `announcementRate`,
  its announcements per second (each rate also its burst), which are the host's defaults when absent. Also for the
  `host` role, `guestActivation`: how long after the guest's last request that can activate one of its windows the host
  counts an activation as the guest's; a host that fixes it, as Runic's does at 2,000, is not configured with it, and its
  runner waits at least the host's own value. Rates are the host's policy, not the protocol's: a host may choose others, and a scenario
  that checks one names it. The protocol's own values are in its [limits](../host-protocol.md#limits). A scenario that waits for
  a limit names it in an [`advance`](#steps) step; a runner waits the configured time, so scenarios use small values.
- `application`: for the `guest` role, the guest application's `name`, `version` and `applicationId`, which its
  successful `hello` reply carries.
- `host`: for the `host` role, the host's `name` and `version`, which its offer carries, and optionally its `policy`:
  `"fails-services"`, a window policy that fails (in .NET, throws) for every window service request, or
  `"prompts-launches"`, a policy that asks the user in a prompt of its own (dialog kind `host-prompt`) before each
  launch, and follows the defaults when the user presses `allow`, or `"limits-placement"`, a policy that refuses
  `maximize` and clamps the size of a `set-placement` to at most 1,200 by 900. With `windowPlacement: true`, the host's
  windows maximize, restore and take a placement, and report their placement, at 100, 100 with 800 by 600 when they
  open: the host lists `maximize` and `placement` for them. With `userStarted: true`, the host starts the guest
  as one the user started directly (in .NET, `RunicGuestStartInfo.UserStarted`).

### Steps

Each step has one action. `connection` names the connection of a `send`, `sendRaw`, `receive`, `receiveAll`, `closed`
or `disconnect` step; `note` is a comment.

| Step | Guest runner (plays the host) | Host runner (plays the guest) |
| --- | --- | --- |
| `start` | Starts the guest with `offer` written to its standard input as the offer line, `offerLine` as raw text, or nothing (`"none"`) | Asks the host to start the guest |
| `line` | Requires the guest's next line with a launch prefix: `channel` (and its members), `refused` (and its members), or `"none"`, no such line before the guest exits | Writes the line: the channel line for its own listener, a refusal, or raw text |
| `offer` | — | Requires the host's offer line to match |
| `connect` | Opens a WebSocket to the channel line's `url`, with `headers` added and the `Host` header or the path replaced by `host` or `path` (`{port}` in them is the listener's port), and requires the upgrade's `status` (101 by default), or with `refused`, that the connection is refused or closed before an upgrade response | — |
| `accept` | — | Accepts the host's connection on its listener |
| `send` | Sends the message to the guest | Sends the message to the host |
| `sendRaw` | Sends a WebSocket message that breaks the profile: `binary`, that many zero bytes in a binary message; `text`, that text in a text message; `textBytes`, a text message of that many bytes, `{}` followed by spaces | The same, to the host |
| `receive` | Requires the guest's next message on the connection to equal it | Requires the host's next message on the connection to equal it |
| `receiveAll` | Requires the guest's next messages, as many as listed, to equal them in any order | The same, for the host |
| `closed` | Requires that the guest closes the connection, with `status` when given, without sending another message | The same, for the host |
| `disconnect` | Closes the connection | Closes the connection |
| `closeInput` | Closes the guest's standard input | — |
| `exit` | — | Ends its own process with `code` |
| `advance` | Waits for the named limit of `arrange.limits` to pass | The same |
| `guest` | Makes the test application do one [action](#test-application) | — |
| `user` | — | Makes the host's user do one [action](#the-hosts-user) in a window of the host |
| `expect` | Checks the outcome of the guest application: an action's result, the guest's start failure, its exit | Checks the host's outcome: its start, or its start failure code, a window's menu bar or its close |

A `receive` step waits until a message arrives, up to the runner's own timeout; time in a scenario passes only through
`advance` and the work the implementation does on its own. When the scenario ends, each open connection must have no
unmatched messages left.

### Values in messages

Messages are compared by JSON value, never by bytes or member order.

- **`{"$any": type}`** matches any value of that JSON type (`string`, `number`, `integer`, `boolean`, `object`,
  `array`, `null`), or of one of an array of types. Where the runner writes a message, it writes `default`, which the
  scenario then provides.
- **`{"$id": name}`** is an identifier from `ids`. A `request` id is a request's `id`: the runner binds the value the
  first time a message it receives carries it, and chooses a new value for a message it sends. A `window` id is a
  window id that the guest chooses and the runner binds the same way. An `item` id is a menu item id that the guest
  chooses ([`menus/1`](../host-protocol.md#menu-entries)), such as in `set-menu-bar` or `show-context-menu`: the runner
  binds it from the first message it receives that carries it, and a message the runner sends, such as `menu-invoke`
  or a context menu's reply, carries only an item id it bound. A `wire` id has a fixed `value`. In the `host` role the
  runner is the guest, so its window and item ids are literal values of the scenario.
- **`{"$file": name}`** and **`{"$directory": name}`** are the absolute path of a file or directory `name` (a plain name,
  no separators) in a temporary directory of the runner, which creates it on first use with some content and removes
  it after the scenario: the paths a dialog returns (`dialogs/1`) are real and absolute on every platform. With `then`,
  a list of path segments (`.`, `..`, a plain name, or `""` for a doubled separator), the path continues with them,
  joined by the platform's separator and not normalized, such as `{"$file": "a.txt", "then": ["..", "b.txt"]}`.
- **`{"$secret": name}`** is a secret of the launch, which the runner computes:

| `name` | Value |
| --- | --- |
| `nonce` | The offer's nonce, which the runner chooses at random for each scenario (guest runner) or reads from the offer (host runner) |
| `key` | The channel line's key |
| `other-key` | A random key that is not the channel line's |
| `host-proof` | The host proof for the nonce and the key ([proofs](../host-protocol.md#proofs)) |
| `host-proof-other-nonce` | A host proof computed with another random nonce |
| `guest-proof` | The guest proof for the nonce and the key |
| `guest-proof-other-nonce` | A guest proof computed with another random nonce |
| `launch-url` | Matches a launch address of the [`window-open`](../host-protocol.md#window-open) form |
| `frame-url` | Matches a new frame launch address of the [`region-attach`](../host-protocol.md#region-attach) form, on the loopback family that the embedder of the latest `region-attach` the runner sent does not use, and binds it for `frame` steps |
| `frame-token` | The frame token of the latest `frame` `launch` (only written, as a `frame` step's `token`) |
| `component-module` | Matches the module address of a component attach ([`region-component/1`](../host-protocol.md#component-mode-region-component1)): `http://`, a loopback literal and a port, ending in `/_runic_component/component.js`, on `127.0.0.1`, or on `[::1]` when the latest `region-attach` the runner sent named a `127.0.0.1` embedder without `allowSameSite`, or with `browser: true` named an embedder other than `[::1]`; it binds it for `component` steps |
| `component-url` | Matches the component's WebSocket address, `ws://` on the module's authority ending in the page WebSocket's path of the [page transport](#page-transport) (`/_webui_ws_connect`), and binds it |
| `component-token` | Matches a new component token, 43 characters of base64url, and binds it; written as a `component` step's `token` |

## Test application

A guest runner starts a guest application with these Windows and actions. The Windows' pages are not loaded: the
runner checks the protocol, not the page. A guest application under test opens no Window on its own.

For [`region-component/1`](../host-protocol.md#component-mode-region-component1), `arrange.application` has two optional
members: `allowComponentEmbedding: true` makes the application allow component embedding for every host, and
`componentBuild: true` gives its content a component build, `_runic_component/runic-component.json`
(`{"version":1,"name":"conformance-guest","module":"component.js","tag":"conformance-guest-00000000"}`) and the module
`_runic_component/component.js`.

| Window type | Guards its close |
| --- | --- |
| `Main` | no |
| `Guarded` | yes: its guard answers what the last `answerGuard` action said, `true` before any; after `holdGuard` it waits for the next `answerGuard` |
| `Drop` | no; its root ViewModel takes dropped files (`IRunicFileDropTarget`) and records their file names |

The test application has an application locale (`IRunicApplicationLocale`), which follows the host's
([appearance and locale](../host-protocol.md#appearance-and-locale)); it sets none of its own until a `setLocale`
action.

| Action | Members | Result for `expect` |
| --- | --- | --- |
| `open` | `window` (a `window` id it binds), `type`, optional `owner` (a `window` id), `modality` | `opened`, `failed` with a code, or `cancelled` |
| `cancelOpen` | `window` | — (it cancels the window's `open` action through its cancellation token) |
| `close` | `window` | — |
| `requestClose` | `window` | `closed`: `true` or `false` |
| `present`, `minimize` | `window` | A platform outcome: `success`, `unavailable` with `reason`, `failed` with `code` |
| `setVisible`, `setFullScreen`, `setDocumentEdited` | `window`, `value` | A platform outcome |
| `setColorScheme` | `window`, `value` | A platform outcome |
| `answerGuard` | `allow` | — |
| `holdGuard` | — | — |
| `activity` | `window` | The Window's `IRunicWindowPresentation.Activity`, `{active, minimized, visible}` |
| `setMenuBar` | `menu`: `"test"`, `"german"` or `"none"` | — (the application declares that [menu bar](#menus-and-dialogs), or none) |
| `setCommandEnabled` | `command`, one of the bar's command ids; `value`: boolean | — (the application's command can run, or no longer) |
| `holdCommand` | `command`, one of the bar's command ids; `value`: `"blocking"` or `"running"` | — (the command's next run holds until `releaseCommand`: `"blocking"` waits in its `Execute`, as a long synchronous command, and is recorded when it returns; `"running"` is recorded and returns at once, and the command cannot run until released, as an asynchronous command that allows one run at a time) |
| `releaseCommand` | `command` | — (the held run ends: a blocking `Execute` returns, a running command can run again) |
| `invoked` | — | `invoked`: the command ids of the bar that the application ran, in order, since the start; the runner waits until they are the expected ones |
| `contextMenu` | `window`, optional `point` `{x, y}` | The Window's context menu (`IWindowPlatformServices.ShowContextMenuAsync`, at `point` or the pointer): `chosen`, the command id of the item the user chose or `null`, or an `outcome` |
| `openFile`, `openFiles`, `saveFile`, `openFolder` | `window` | The Window's file dialog (`IFileDialogs`: `OpenFileAsync`, `OpenFilesAsync`, `SaveFileAsync`, `OpenDirectoryAsync`): `selected`, the file or directory names of the selection, in order; `dismissed: true`; or an `outcome` |
| `messageBox` | `window` | The Window's message box (`IDesktopMessageBoxes`): `button`, the id of the button the user chose or `null`, or an `outcome` |
| `cancelDialog` | `window` | — (it cancels the window's pending `contextMenu` and dialog actions through their cancellation token) |
| `locale` | — | `locale`: the application's locale, a tag or `null`; the runner waits until it is the expected one |
| `setLocale` | `value`: a tag, or `null` | — (the application sets a locale of its own, or gives it up) |
| `appearance` | `window` | `appearance`: the appearance the Window's pages receive, as the members of the [`appearance` push](../host-protocol.md#appearance-and-locale), or `null`; the runner waits until it is the expected one |
| `readClipboard` | `window` | The Window's clipboard's text, read with a bound of 1,024 characters (`ITextClipboard.ReadTextAsync`): `text`, a string or `null`, or an `outcome` |
| `writeClipboard` | `window`, `value`: the text | A platform outcome (`ITextClipboard.WriteTextAsync`) |
| `monitors` | `window` | The Window's monitors (`IDesktopMonitors.ListAsync`): `monitors`, their ids in order, or an `outcome` |
| `launch` | `window`, `value`: an absolute URI, or a `$file` path | A platform outcome: `IDesktopFileLauncher.LaunchUriAsync` for a URI, `LaunchAsync` with `reveal` for a path |
| `drops` | `window` | `dropped`: the file names of the files dropped onto the application's `Drop` Windows, in order; the runner waits until they are the expected ones |
| `setTitle` | `window`, `value`: the title | — (the title of the Window's page changes, as its page reports it in a [region](../host-protocol.md#set-title)) |
| `maximize`, `restore` | `window` | A platform outcome (`IRunicWindowPresentation.MaximizeAsync`, `RestoreAsync`) |
| `setPlacement` | `window`, `value`: a placement, `{x, y, width, height, maximized, fullScreen}` with `x` and `y` optional | A platform outcome (`IRunicWindowPresentation.SetPlacementAsync`) |
| `placement` | `window` | `placement`: the Window's `IRunicWindowPresentation.Placement` as `{x, y, width, height, maximized, fullScreen}`, or `null`; the runner waits until it is the expected one |

`expect` names the action by the step's `as`, or checks `startFailure` (the guest's hosted start, or the host's start
of the guest, failed with a code), `exited` (the guest process exited; a code when given), `running` (the guest still
runs) or `started` (the host's start of the guest succeeded). An action that did not end as expected, such as one still
waiting, fails the step after the runner's own timeout. `cancelled: true` expects an action that ended cancelled, such as
after `cancelOpen` or `cancelDialog`. The `outcome` of a dialog or context menu is the platform's
(`unavailable` with a reason or `failed` with a code, in kebab case): a dialog request that the host refused reports
`failed` with `permission-denied`, a second dialog of a window `failed` with `resource-busy`, and a Window whose host
does not use the feature `unavailable` with `owner-unavailable`.

### Menus and dialogs

The test application's menu bar is declared for the application (`DesktopHost.SetMenuBar`) when it starts, before any
Window opens, and runs the application's commands (`RunicDesktopHost.UseApplicationMenu`): `file.open`, `file.save`,
`file.recent` and `view.grid`, each recorded for `invoked` when it runs and able to run until `setCommandEnabled` says
otherwise. Its Windows' root ViewModels take no part in the bar. `"test"` is the bar in English, `"german"` the same
bar in German (the titles in brackets); the shortcuts use the [shortcut text](../fixtures/shortcuts.json):

| Menu | Entries |
| --- | --- |
| `File` (Datei), role `file` | `Open` (Öffnen), `file.open`, `Primary+O`; `Save` (Sichern), `file.save`, `Primary+S`; a separator; the submenu `Recent` (Zuletzt geöffnet) with `notes.txt`, `file.recent` |
| `View` (Ansicht) | `Grid` (Raster), `view.grid`, a check item, not checked |

Its context menu has the items `Cut` (`edit.cut`), `Copy` (`edit.copy`, `Primary+C`), a separator and `Paste`
(`edit.paste`), which is disabled.

Its dialogs: `openFile` and `openFiles` with the title `Open` and one filter `Text` (`txt`); `saveFile` with the title
`Save` and the suggested name `notes.txt`; `openFolder` with the title `Choose a folder`; `messageBox` a warning with the
message `Save changes?`, the title `Conformance` and the buttons `save` (Save, default), `discard` (Don't Save,
destructive) and `cancel` (Cancel, cancel).

## The host's user

A host runner plays the user of the host application too. Its host shows each window without a screen, as the window
`window-open` named: a `user` step or an `expect` names it by that id. Each context menu and dialog the host shows waits
for a `user` step that answers it, or until the host closes it.

| Action | Members | What the user does |
| --- | --- | --- |
| `chooseMenuItem` | `window`, `titles`: the path of titles to an item of the window's menu bar; optional `bar: "previous"`; optional `by`: `"click"`, the default, or `"shortcut"` | Chooses the item, with a click in its native bar or, with `by: "shortcut"`, with its shortcut, a key the page left unhandled; the step fails when the bar has no such enabled item. With `bar: "previous"`, an item of the bar the window showed before its current one, as a click on the native bar while the guest's new bar arrived: the host decides whether it runs |
| `awaitContextMenu` | — | Waits until the host shows a context menu, and leaves it open |
| `chooseContextItem` | `title`, or `dismiss: true` | Chooses the item of that title in the oldest open context menu, or dismisses it |
| `awaitDialog` | optional `dialog` | Waits until the host shows a dialog (of that kind), and leaves it open |
| `answerDialog` | optional `dialog`; `paths` (`$file` or `$directory` values), `button`, or `dismiss: true` | Answers the oldest open dialog (of that kind): selects the paths, presses the button, or closes the dialog without either |
| `awaitDialogClosed` | optional `dialog` | Waits until the host closes the oldest dialog (of that kind) that an `awaitDialog` step left open |
| `closeWindow` | `window` | Presses the window's close button, which asks the guest (`close-request`) |
| `deactivateWindow`, `activateWindow` | `window` | Gives the keyboard focus to another window, or back to this one, as the user switching windows does; each window is active when it opens, and a window gets the focus when the host presents it |
| `deactivateHost`, `activateHost` | — | Switches to another application, which makes the host's active window inactive, or back to the host application, which activates the window the host asked to activate meanwhile, else the one active before. While the host application is not active, a request to activate a window, also a new window, does not activate it, as on macOS: it becomes the window activated when the user switches back |
| `copyText` | `text`, optional `repeat` | Copies the text, repeated that many times, in another application: the host's clipboard has it |
| `changeMonitors` | — | Changes the host's monitors, such as a monitor unplugged |
| `dropFiles` | `window`, `paths` (`$file` or `$directory` values) | Drops the files onto the window |
| `setLocale` | `locale`: a tag or `null` | Changes the host application's locale (`IRunicApplicationLocale`) |
| `setAppearance` | `appearance`: `{colorScheme, contrast}`, `colorScheme` `light` or `dark`, `contrast` `no-preference`, `more` or `forced-colors` | Changes the host's desktop appearance, with no reduced motion, a text scale of 1 and no accent colour |

The host starts with no application locale and the appearance `{"colorScheme":"light","contrast":"no-preference",
"reducedMotion":false,"textScale":1,"accentColor":null,"systemColors":null}`, and its windows' monitors are the host
runner's: their ids are not part of a scenario.

`dialog` is a kind of `file-dialog` (`open`, `open-multiple`, `save`, `folder`, `folder-multiple`), `message-box`, or
`host-prompt`, the prompt of the `prompts-launches` policy.
`expect` with `window` checks the host's window: `menuBar`, the entries its native menu bar shows, as menu entries
without their `id` members (the host's own items are part of it), waiting until they match; or `closed: true`, that the
window closed. `expect` with `clipboard` checks the text on the host's clipboard, and with `launched` the links and
files the host opened for the guest, in order (a link's absolute URI, a file's path), each waiting until they match.

## Region scenarios

The scenarios of [`region/1`](../host-protocol.md#regions-region1) are in `scenarios/region/`, with `requires:
["region/1"]`. The host role's are named `region.host-*`. A host scenario's `arrange.host.embed` names the region in which
the host's policy shows each window of the guest that can show in a region and has no owner, and `embedOptions` its
`focusOnAttach` and `reattachOnReload`; with `embedComponent: true` the policy decides `EmbedComponent` instead of `Embed`,
also for a guest that does not allow it. The scenarios of component mode (`region-component/1`) are `region.component-*`
and `region.host-component*`, and require it as well, except those that check its absence. `arrange.host.browser`
makes the host a browser (serve-only) host, whose pages no native window shows, and a guest scenario's
`arrange.application.elevated` plays a guest that runs elevated.

| Scenario | Roles | Checks |
| --- | --- | --- |
| `region.open-without-a-page` | guest | A `window-open` answered `presentation: "region"` completes the Window's open without a page connection, and its launch address is revoked |
| `region.attach` | guest | `region-attach` answers a `frame.url` of the frame form on the loopback family the `embedder` does not use, with `sameSite: false` |
| `region.attach-not-a-region` | guest | `region-attach` for a window shown in a window is `rejected` with `invalid-request` |
| `region.embedding-unsupported` | guest | `embedding: "component"` without `region-component/1` is `rejected` with `embedding-unsupported` |
| `region.embedder-invalid` | guest | An `embedder` with a path, another scheme, a host other than a loopback literal or `localhost`, no port, or over 256 characters, is `rejected` with `invalid-request` |
| `region.detach-revokes` | guest | After `region-detach`, the window's code and token are refused, `activity` of the Window reports `visible: false`, and a new `region-attach` answers a new code |
| `region.reattach-replaces` | guest | A `region-attach` for an attached window revokes the earlier code |
| `region.set-title` | guest | The Window's page title changes are sent as `set-title`; a `capacity` rejection is followed by the latest title |
| `region.presentation-mapping` | guest | Each presentation request of a region window gets its reply from [presentation in a region](../host-protocol.md#presentation-in-a-region): `minimize`, `set-visible`, `set-full-screen`, `set-color-scheme` `unavailable` with `backend-unavailable` without being sent, `toggle-maximized`, `move`, `set-represented-file` `unavailable` with `embedded` |
| `region.host-lifecycle` | host | A region window opens without a page, attaches when a page declares its region, detaches with `removed` or `reload` and attaches again by name with a new code; its close empties the region |
| `region.host-presentation-mapping` | host | The host's replies of [presentation in a region](../host-protocol.md#presentation-in-a-region), `resize` while the region's height follows the page included |
| `region.host-content-height` | host | With `sizing: "content-height"`, the region takes the height of the guest's `resize` |
| `region.host-window-mode-title` | host | `set-title` for a window shown in a window is `rejected` with `invalid-request` |
| `region.host-set-title-rate` | host | `set-title` names the region's frame; the 11th within a second after a burst of 10 is `rejected` with `capacity` |
| `region.host-bounds-coalesced` | host | Several size changes of the region within one frame reach the guest as one `region-bounds` with the latest size |
| `region.host-activity` | host | `activity` follows the region: `visible` with the region shown and in view, `active` with the host window active and the focus in the region; Tab and Shift+Tab into it push `region-focus` |
| `region.host-present-keeps-host-focus` | host | `present` while the host page has a focused element answers `success` and leaves the focus; with no focused element it pushes `region-focus` `programmatic` |
| `region.host-menus-embedded` | host | `set-menu-bar` and `update-menu-items` are answered `unavailable` with `embedded`; context menus show while the focus is in the region |
| `region.host-dialog-owned-by-host-window` | host | A region window's dialog is owned by its host window; while no region shows it, it is `unavailable` with `owner-unavailable` |
| `region.host-services-guest-focus` | host | Clipboard reads are refused while the focus entered the region by `present` or script, also after a click into a frame that had it, and allowed after the user's Tab into it |
| `region.host-page-revoked` | host | `region-page` `revoked` makes the host detach the window and attach it again with a new code |
| `region.host-region-ambiguous` | host | A name-only embed fails the open with `region-ambiguous` while two host windows declare the region |
| `region.host-attach-refused` | host | A refused or failed `region-attach` leaves the window open and detached, and the page shows its fallback |
| `region.host-departure` | host | A departure the host decides asks the guest with `close-request` first |
| `region.host-host-window-closes` | host | The host window's close detaches the region window and closes it with a forced `close-request` |
| `region.host-move` | host | The host moves a region window to another host window's region, and detaches it |
| `region.host-embed-options` | host | Focus on attach, and no re-attach on reload |
| `region.browser-attach` | guest | A `region-attach` with `browser: true` and `allowSameSite: false` answers a frame launch address cross-site to the embedder; a `browser` that is not a boolean is `rejected` with `invalid-request` |
| `region.browser-elevated` | guest | An elevated guest refuses a `region-attach` with `browser: true` with `rejected` and `guest-elevated`, and its Window stays open |
| `region.host-browser` | host | A [browser host](../host-protocol.md#browser-hosts) lists only `region/1`, `region-component/1` and `region-appearance/1`, opens region windows without `present` and `owned-windows`, attaches them with `browser: true` and `allowSameSite: false`, answers `present` and `announce` `unavailable` with `backend-unavailable`, and refuses a window of the guest's own |
| `region.component-attach` | guest | With both opt-ins, a component attach answers the module, the WebSocket address and a new token, from the guest's own `127.0.0.1` listener for an embedder of that site that allows it; the module is served to the embedder alone with CORS; the WebSocket is admitted only from the embedder's `Origin` with the token, one page at a time; after `region-detach` both are refused |
| `region.component-cross-site` | guest | A component attach that does not allow the embedder's own site is served from `[::1]` with `sameSite: false` |
| `region.component-browser` | guest | A component attach with `browser: true` for a `localhost` host page is served from `[::1]` with `sameSite: false` |
| `region.component-not-allowed` | guest | Without the application's opt-in, the guest does not list `region-component/1` even when the host does, and refuses a component attach with `embedding-unsupported` |
| `region.component-no-build` | guest | A guest without a component build refuses a component attach with `embedding-unsupported`; a frame attach still works |
| `region.host-component` | host | `EmbedComponent` sends `embedding: "component"` and pushes the reply's module, address and token to the page; `region-page` drives the state |
| `region.host-component-invalid-reply` | host | A component reply out of form is a failed attach: the window stays detached and the page shows its fallback |
| `region.host-component-not-allowed` | host | `EmbedComponent` for a guest without `region-component/1` fails its open |

New steps and actions the runners need:

- **Test application (guest runner).** The action `setTitle` ([test application](#test-application)), and the step
  `frame`, which makes one request of the frame surface of the latest bound `frame-url` (with `url: "previous"`, the one
  bound before it) and expects its `status`, or with `refused: true` any 4xx status, so a scenario checks the one-time
  code, the fragment redirect, one page per token and revocation without a browser:

  | `request` | The request |
  | --- | --- |
  | `launch` | `GET` of the frame launch address, without following the redirect or sending a cookie. A `303` must redirect to the frame surface with `#runic-frame=<token>`, which binds `frame-token`, and carry `Content-Security-Policy: frame-ancestors <embedder>`, `Referrer-Policy: no-referrer` and no `X-Frame-Options` or `Set-Cookie` |
  | `bootstrap` | `GET` of the frame surface's bootstrap script ([page transport](#page-transport)), which must carry no session credential |
  | `upgrade` | The page WebSocket upgrade from the frame surface's origin, with `runic-desktop.<token>` as its subprotocol when the step names a `token` (a string, or `{"$secret": "frame-token"}`). After `101` the runner admits the page as its [page transport](#page-transport) says, so the guest counts the page, and keeps the connection until the scenario ends |
  | `closed` | No request: waits until the guest closes the page connection that the latest `101` kept, as a `region-detach` does, and fails after the runner's timeout. It takes no `status` or `refused` |

  For [`region-component/1`](../host-protocol.md#component-mode-region-component1), the step `component` makes one
  request of the latest component attach, with `origin` as its `Origin`: `"embedder"`, the default, for the latest
  `region-attach`'s embedder, or another origin. It expects its `status`, or with `refused: true` any 4xx status:

  | `request` | The request |
  | --- | --- |
  | `module` | `GET` of the bound `component-module`, without a cookie. A `200` must carry `Access-Control-Allow-Origin` with exactly the request's `Origin` and no `Set-Cookie` |
  | `upgrade` | The WebSocket upgrade of the bound `component-url`, with `runic-desktop.<token>` as its subprotocol when the step names a `token` (a string, or `{"$secret": "component-token"}`). After `101` the runner admits the page as its [page transport](#page-transport) says for a component, so the guest counts the page, and keeps the connection until the scenario ends |
  | `closed` | As for `frame`: waits until the guest closes the page that the latest `101` kept |

  `region-detach` is a push without a reply, which the guest applies in its own time. A scenario checks a frame or
  component request after one only once the guest showed that it applied it: after a `closed` step, or after a message
  it received on the connection that sent the detach, since the guest handles its messages in order (#1224). The
  corpus check (`eng/host-conformance.test.mjs`) rejects a scenario that does not.
- **The host's user and the host application (host runner).** Actions that play the host page's
  [`hosted-regions/1`](../../application/README.md#hosted-regions) reports, with `window` naming a host window, which the
  runner opens with the page's first region: `declareRegion` (`name`, `sizing`), `removeRegion` (`name`, and `reason`
  `reload` for a page that reloads), `resizeRegion` (`name`, `width`, `height`, `scale`, optional `visible`),
  `focusRegion` (`name`, `source`: `tab`, `shift-tab`, `pointer` or `script`) and `focusHost` (`focused: false` for a page
  that holds no focus). The page moves the focus into a region at the host's request only while it holds none, and then
  reports it as the script's. Actions of the host application, with `window` naming the guest's window:
  `departRegion` (the region's departure guard), `detachRegion` and `moveRegion` (`to`: a host window, `name`). `expect`
  with `window` and `region` checks the region's `state`, `title`, `focused` and `documentEdited`; with `window` (a host
  window) and `page` what the host shows in the page's region `name` (`shows`, `src`, `title`, `allow`, `height`, and for
  a component `module` and `token`, with `src` its WebSocket address); with
  `dialogOwner` the host window that owns the latest dialogs; with `departure` whether the oldest departure went ahead.

## Region appearance scenarios

The scenarios of [`region-appearance/1`](../host-protocol.md#appearance-in-a-region-region-appearance1) are in
`scenarios/region/`, with `requires: ["region/1", "region-appearance/1"]` (a scenario of the feature's absence requires
`region/1` alone, and one of component mode `region-component/1` too). Runic's guest and host, its browser host
included (`region.host-browser`), list the feature from 0.19.

| # | Scenario | Roles | Checks |
| --- | --- | --- | --- |
| RA1 | `region.appearance-first-push` | guest | A region window opened with the override `contrast: "more"`, then attached: the page's first `appearance` push after its `hello` with `appearance/1` carries `contrast: "more"`, the other members the desktop's, and `override: ["contrast"]` |
| RA2 | `region.appearance-member-removed` | guest | Attached; a `region-appearance` with `contrast: null`: the page's next push carries the desktop's contrast, and its `override` no longer lists it |
| RA3 | `region.appearance-detached` | guest | Detached; a `region-appearance` with an override, then a new `region-attach`: no page receives a push while detached, and the new page's first push carries the override |
| RA4 | `region.appearance-desktop-change` | guest | With an override, the host's `appearance` push changes `accentColor`: the region window's page receives the new accent colour with the override kept; a window-mode Window's page receives the desktop's appearance |
| RA5 | `region.appearance-forced-colors-without-palette` | guest | The override `contrast: "forced-colors"` without `systemColors`, on a desktop that does not force colours: `contrast: "forced-colors"`, `systemColors: null` |
| RA6 | `region.appearance-more-on-forced-desktop` | guest | The override `contrast: "more"` on a desktop that forces colours: `systemColors: null` |
| RA7 | `region.appearance-out-of-range` | guest | An override with `textScale: 9` and `accentColor: "red"`: both read as `null`, the desktop's values, and the other members apply |
| RA8 | `region.appearance-invalid` | guest | A `region-appearance` with `appearance: 3` is ignored, and the previous override stays; a `window-open` reply whose `appearance` is not an object or `null` opens the window without an override |
| RA9 | `region.appearance-not-in-use`, `region.host-appearance-not-in-use` | guest, host | Without the feature in use, the host sends no `appearance` reply member and no `region-appearance` push, and still shows a window that its policy embeds with an override; a guest ignores both, and the unknown push kind |
| RA10 | `region.appearance-owned-window` | guest | A Window that a region window with an override owns opens in window mode, and its page receives the desktop's appearance |
| RA11 | `region.appearance-not-a-region` | guest | A `region-appearance` for a window shown in a window, or for an unknown id, is ignored |
| RA12 | `region.appearance-component`, `region.host-appearance-component` | guest, host | A component attach with the override `colorScheme: "dark"`: the component connection's first push carries it, with `override: ["colorScheme"]`; the host's `hosted-region-content` to its page carries `colorScheme: "dark"`, and an override's change of scheme a `hosted-region-update` with the new one |

What the runners do for them:

- **Guest runner.** The `appearance` action's result also carries the push's `override` member when it lists one. A
  region window's override comes in a `send` of the `window-open` reply and of `region-appearance`, so the guest runner
  needs no other step. A detached window has no page, so RA3 checks the first push of the page that the next attach
  admits.
- **Host runner.** `arrange.host.embedOptions.appearance`, the override of the regions the host's policy embeds (in
  .NET, `RunicHostedRegionOptions.Appearance`); the host application's action `setRegionAppearance` (`window`, the
  guest's window, and `appearance`, an override or `null`), whose result, the `bool` of
  `RunicHostedRegion.SetAppearanceAsync`, an `expect` with `applied` checks, one per action in their order; and `expect`
  with `window` (a host window) and `page` also checks the region's `colorScheme`.

## Application scenarios

The `application` role checks the host side of a desktop application: what the window's host serves and answers over
HTTP, what reaches its pages and its log, and the [development host profile](../development-host-profile.md), for any
host, embedded or native (D089.11, D089.12). Its scenarios are in `scenarios/uploads/`, `scenarios/page/` and
`scenarios/dev-profile/`, with the contract `{"id":"desktop-application","version":1}`, and each names the sections of
the specifications it checks in `spec`. The runner plays three parts:

- **The development tool.** It starts the application's process with the environment the scenario arranges, reads its
  standard output line by line, and writes to and closes its standard input.
- **The window's page.** It loads the page as a browser does, opens its [page transport](#page-transport) and speaks the
  Views protocol over it, and sends HTTP requests of its own, with the page's cookies, over a plain connection whose
  every header it controls.
- **The development server.** An HTTP server on `127.0.0.1` that answers the paths the scenario arranges, 404 others, and
  records each request it receives.

### The application's test application

The test application opens one Main Window, of the [test application](#test-application)'s Main type, when it starts,
and keeps running after it closed until the runner stops it, so a check after a close sees what the host serves then.
Its web root has `index.html` and `served.txt` (the text `served by the web root` and a line feed) at its root and in
`app/`; the Main Window's start page is `arrange.process.startPage`, `index.html` or `app/index.html` (by default
`index.html`), which decides the window's path. Its pages load nothing, so no page connects on its own. The application
chooses no surface options of its own, logs every record of its host and its Views to the runner, and reads the
desktop's appearance from the host's fake, which starts as the [host role's](#the-hosts-user) and which the `user`
action `setAppearance` changes.

`arrange.process`:

- `presentation`: `headless` (the default), windows the host shows without a screen, which load no page, so the runner
  is the page and the adapter reports the address each window would load; or `webview`, the platform's own windows
  and web engine (the capability `webview`), for the inspector variables. Serve-only is a variable of `environment`.
- `environment`: the [development variables](../development-host-profile.md#development-variables) and others, by
  name, a text or `null` (removed), or `{"$devServer": "/"}`, the development server's address with that path. A
  scenario names Runic's variables by their 0.25 names: the runner sets each `RAX_` name also as its `RUNIC_` name, and <!-- rax-rename: keep -->
  `RAX_ENVIRONMENT` also as `DOTNET_ENVIRONMENT`, as the development tool does, so a host for 0.24 and one for 0.25 read
  the same environment; every variable of the profile that the scenario does not set is removed.
- `devServer`: the development server's answers by path: `status`, and optionally `type`, `body` and `headers`.

### Steps of the application role

| Step | The runner |
| --- | --- |
| `start` `{"application": true}` | Starts the application's process |
| `line` `{"application": kind}` | Requires the application's next line with a prefix of the profile's [lines](../development-host-profile.md#lines-on-standard-output), in either spelling of the rename, to be of that kind: `URL`, whose first field is an `http` address that the page's address is from then; `WINDOW`, whose first field is the latest `URL` line's and whose second names a type; `OPENED`, with a field |
| `input` | Writes the text and a line feed to the application's standard input |
| `closeInput` | Closes the application's standard input |
| `advance` | Waits the named limit: `uploadIdleTimeout`, the 30 seconds after which an upload's idle body is refused, or `quiet`, a time the scenario names |
| `load` | Loads the Main Window's page as the page `name`: a `GET` of the page's address (the latest `URL` line's, else the address the adapter reports for the window), following redirects within its origin with the cookies they set; requires a `200`, or with `"served": false` that a load is refused, ends without an answer or answers 400 or above within the runner's wait |
| `connect` | Opens the page transport of `page` as the connection `name` and sends `hello` with `features`; requires `ok: true`, and the scenario is `unsupported` when the reply lists none of `features` |
| `send` | Sends a Views request on the connection; `reply`, when given, must equal its reply |
| `receive` | Requires the connection's next push of the expected one's `kind` to equal it; pushes of other kinds are skipped |
| `request` | Sends one HTTP request, described below, and checks its `answer`, or with `hold` keeps it open under that name |
| `answer` | Sends `send` on the held `request`, as more of its body, and checks its answer |
| `user` | `setAppearance`: changes the desktop's appearance, as for the host role |
| `application` | `close`: the application closes its Main Window |
| `expect` | `running: true`, the process runs; `log`, a record at `level` whose text contains each of `contains` and no record of the run that contains one of `excludes` or has a line that starts, after its indentation, with one of `notAtLineStart`; `devServer`, the requests the development server received since the last such check, in order (`method`, `target`, and `headers`, each a value or `null` for absent, a name ending in `*` for every header that starts with it); `inspectorVariables`, `removed` or `kept`, the inspector variables of the adapter's `engine` in the application's process |

A `request` names its `method`, its `target`, `"upload"` (the upload URL of its `connection`'s `hello` reply), `{"page":
path}` (relative to the page's document) or `{"origin": path}` (on the page's origin), its `page` or `connection`,
whose page's cookies it carries unless `cookies` is `false`, `host` (the `Host` header, `{port}` the page's port), and
`headers`, each a text, `{"$page": "origin"}` or `"other-origin"` (the page's origin, or the same host with another
port), `{"$upload": "token"}` or `"other-token"` (its connection's upload token, or a random one). `body` is its whole
body; `contentLength`, a number or `"above-maximum"` (the connection's `maximumBytes` and one), with `send`, the body's
first bytes, makes the head declare more than the runner sends. An `answer` requires `status`, `json` (the body as JSON,
compared by value with `$any`), `body` (the exact text), `excludes` (a text the body does not contain), `headers` (each
a text, `null` for absent, `{"$any": "string"}`, `{"$prefix": text}`, `{"$contains": text}` or `{"$devServer": path}`;
repeated fields are joined with `, `), and with `closed: true` that the host stops reading the body and ends the
connection after its answer: the runner then keeps sending more of the body, as a peer that keeps sending, and requires
the connection to end within a fifth of its receive timeout (1 second).

### Application scenarios by set

| Scenario | Checks |
| --- | --- |
| `uploads.accepted` | An upload from the page's origin with its connection's token is `201` with `{"ok":true,"upload":{id,name,type,size}}` as JSON, with the surface's `frame-ancestors 'self'` and `X-Frame-Options: SAMEORIGIN` ([uploads](../../application/README.md#uploads), [security policy](../presentation-host.md#security-policy)) |
| `uploads.origin-missing` | An upload without `Origin` is `403`, its body may be empty, before the body ended; the connection ends after the answer, which has the framing headers (D089.5, D089.6) |
| `uploads.origin-foreign` | An upload from another origin of the page's host is `403` before the body ended, and the connection ends |
| `uploads.token` | An upload without a token, or with another token, is `403` `forbidden`, and the connection ends |
| `uploads.too-large-before-body` | A `Content-Length` above `maximumBytes` is `413` `too-large` before the runner sends any of the body, and the connection ends |
| `uploads.idle-timeout` | A body that sends nothing for 30 seconds is `408` `timeout`, and the connection ends |
| `uploads.window-closed` | A window that closes while the host reads the body makes the upload `410` `released`, and the connection ends |
| `page.appearance-change` | A connected page of a window that only this computer reaches receives the desktop's appearance after its `hello`, and a push with every member when it changes ([appearance](../../application/README.md#appearance)) |
| `page.error-logged` | A `client-error` report is answered `{"ok":true}` and reaches the host's log as an error, with its name and message, its `url` without query and fragment, no control characters, and its stack lines marked ([page errors](../../application/README.md#page-errors)) |
| `dev-profile.serve-only-lines` | Serve-only writes the `URL` line and then the `WINDOW` line with the same URL and the window's type, and serves the page |
| `dev-profile.stop-by-line` | A line on standard input ends serving |
| `dev-profile.end-of-input` | The end of standard input is not a stop request |
| `dev-profile.close-after-open` | Close after open writes the `OPENED` line and closes the window |
| `dev-profile.forwarding` | A `GET` or `HEAD` of a document-relative path that the web root does not answer is forwarded without cookies, credentials, `Origin` or `Sec-Fetch-*`, and the server's successful answer comes back; a file of the web root is not forwarded |
| `dev-profile.forwarding-refused` | No other method, no fetch of another site or same-site origin, no `Host` that is not loopback, and no first segment that starts with `__` or `@` is forwarded |
| `dev-profile.forwarding-redirects` | With the start page in a folder, a root-relative path outside the window's path and the root endpoints `__devtools` and `__devtools-assets` are redirected to the server with `307` |
| `dev-profile.forwarding-failures` | The server's `404` and redirect do not come back, and the host does not follow the redirect |
| `dev-profile.outside-development` | Outside Development the server variable is ignored: nothing is forwarded or redirected |
| `dev-profile.inspector-removed`, `dev-profile.inspector-kept` | Outside Development a host whose window shows a page in the platform's web engine has removed that engine's inspector variables from its process environment; in Development it keeps them (`webview`) |

The inspector variables of an engine are WebKitGTK's `WEBKIT_INSPECTOR_SERVER` and `WEBKIT_INSPECTOR_HTTP_SERVER`, and
WebView2's `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS`; WKWebView has none. The scenarios set all three. A `webview` run
opens real windows, so a runner on a desktop runs it on a display of its own, such as `xvfb-run -a` with
`GDK_BACKEND=x11` and without `WAYLAND_DISPLAY` on Linux.
