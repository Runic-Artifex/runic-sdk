# Migrate one WPF editor to the web

This companion to [WPF navigation](../wpf-navigation/README.md) keeps the shell,
notes list and confirmation dialogs in WPF. Only the note editor can switch to
an embedded Runic Artifex web View. Open a note, edit it, and select **Use web editor**
or **Use native editor**: the title, body, dirty state, validation and save command
and current navigation entry belong to the same `EditorViewModel` throughout.
**Reload web editor** reconnects that model through a fresh web session.

The frontend uses the same plain TypeScript client approach as
[CommunityToolkit Notes](../notes-view-first/README.md), without introducing a
frontend framework or a second command/state layer. This example stores notes
in memory; its delayed save makes pending work and cancellation visible.

## Run it

On Windows with the WebView2 Runtime installed, from the SDK root:

```sh
bun run bootstrap
bun run --cwd packages/web/views --bun build
dotnet run --project examples/wpf-hybrid-editor/App/HybridNotes.Wpf.csproj
```

WPF runs on Windows. The projects also compile on Linux and macOS, because
[Directory.Build.props](Directory.Build.props) sets `EnableWindowsTargeting`
there; without it the restore stops with `NETSDK1100`. Copy that line into your
own application's `Directory.Build.props`: it must be set before the restore,
so no package can set it for you. `dotnet rax doctor` reports a missing one as
its `windows-targeting` check. See
[Building a Windows application on Linux or macOS](../../docs/packaging.md#building-a-windows-application-on-linux-or-macos).

## Reuse the editor in an existing app

Keep application behavior in your existing Toolkit model. In
[EditorViewModel.cs](Model/EditorViewModel.cs), both native bindings and generated
web clients use `Title`, `Body`, `SaveCommand` and the save cancellation command.
The model owns title validation, error messages and storage. A
`RaxEditSession` (from `RunicArtifex.Navigation`) keeps the saved baseline and the
dirty comparison: `IsDirty` follows the edited values, a save `Accept`s what it
wrote, and the leave confirmation's discard `Revert`s. A save captures a draft before awaiting storage; changes
made during that wait remain dirty. Cancelled or failed saves keep the draft.
Both presentations receive the same status and error properties.

Declare a logical View for the model:

```csharp
public sealed partial class EditorWebView : RaxView<EditorViewModel>;
```

This is enough to generate the client and bridge registrations. The application
keeps its WPF `Window`; it does not need a Runic Artifex `Window`. Register the generated
`AddRaxViews()` with your application services and build the frontend with the
Views targets, as [HybridNotes.Model.csproj](Model/HybridNotes.Model.csproj) does.
The WPF application sets `RaxApplicationFrontendGenerationEnabled` to `false` and needs no copy
target of its own: the Views targets copy the model project's built frontend to
its `www/` folder.
The logical View describes the web presentation contract; WPF's
`MapView<EditorViewModel, EditorView>()` independently selects its native page.

[EditorView.xaml.cs](App/EditorView.xaml.cs) places a `RaxViewHost` in the
existing WPF page when the web editor is selected. It binds the host's `Model`
to the page's `DataContext` and passes the application services and the
dispatcher model context. The host opens the embedded presentation once it is
loaded, and owns its bridge, content session and desktop surface while
borrowing those application objects. The frontend connects with generated
`connectEditor()` and binds Title and Body with `bindField` from
`@runic-artifex/views` and the generated `EditorFields`, so typing never loses
characters while writes are on their way. Save waits for the fields' writes
(`commitFields`) and is skipped after a failed one; Cancel runs immediately so
it can interrupt a pending Save.

The host serializes presentation changes, closes the binding before its Desktop
host and native control, and closes it again on unload. Reload calls the host's
`ReloadAsync()`; native/web switching replaces the host. Both create fresh
presentation sessions. They do not push, replace or reset a navigation region,
initialize the editor again, run a departure guard or dispose the model. The
host's fallback content, a `NativeEditorView`, takes over with the same draft if
the embedded host fails to open.

A web session owns the operations it starts. Closing it cancels an unfinished
web Save while keeping the model and draft alive; a Save started natively
continues through presentation changes. The model's single cancellation token
and saved baseline govern both cases.

## Keep one lifetime owner

[App.xaml.cs](App/App.xaml.cs) owns one DI scope for the WPF window. The scoped
navigator uses the same dispatcher context as its web editor. Navigation creates
and owns each note editor on `PushAsync<EditorViewModel, int>(note.Id)`; the
typed initialization loads that note once for that entry. Back resumes the
native notes list, which refreshes its rows from the same store.

The editor's `LeaveConfirmation.InDialog` asks the native dialog region before
discarding unsaved work. The discard runs when the departure commits; rejecting
or cancelling the question preserves the draft. Back and closing the WPF window
use the same departure guard: [MainWindow.xaml](App/MainWindow.xaml) sets
`GuardWindowClose="True"` on the main `NavigationHost`, so closing the window
clears the region through its guards and closes only when that commits. In
[ConfirmView.xaml](App/ConfirmView.xaml), **Keep editing** is the dialog's
`IsDefault` and `IsCancel` button, so Enter and Esc keep the draft.
A running save rejects departure until it finishes or the user cancels it, so
saving cannot race disposal of the note editor.

If your app retains or borrows a model across fresh navigation entries, keep its
initialization separate from loading/resetting its draft. Navigation initializes
each new entry; that is not authorization to erase an existing model's edits.
This example instead creates a new owned model for each visit and never creates
a navigation entry when changing its presentation.

The portable model project has no WPF dependency. A standalone browser or another
native host can present the same `EditorWebView`, model and services. That host
owns the presentation session; the application still owns the model and
navigator. Do not introduce a second model, storage service or dirty-state
tracker for the browser.

## Verify it

[EditorTests.cs](Tests/EditorTests.cs) drives the real generated bridge with
`RaxWindowTestHost` and the real navigator. It checks native/web field parity,
validation, saving, edits during save, cancellation, retry after a storage error,
session recreation, and accepted, rejected and cancelled departures.

```sh
dotnet run --project examples/wpf-hybrid-editor/Tests/HybridNotes.Tests.csproj -c Release
dotnet build examples/wpf-hybrid-editor/App/HybridNotes.Wpf.csproj -c Release
dotnet run --project examples/wpf-hybrid-editor/WindowsSmoke/HybridNotes.WindowsSmoke.csproj -c Release
```

On Linux with Nix, prefix these commands with `direnv exec .`. The first check
runs without WPF or a browser. Embedded HWND/WebView2 behavior runs in the
[WPF host tests](../../tests/dotnet/RunicArtifex.Application.Views.Wpf.Windows.Tests/NativeChecks.cs) on
Windows. On a Windows desktop, open a note, switch both ways with unsaved text,
reload the web editor, cancel a pending save, and answer **Keep editing** then
**Discard** to exercise the visible migration flow.

[WindowsSmoke](WindowsSmoke/Program.cs) starts the actual WPF shell and embedded
frontend. It types through a native TextBox, switches presentation, edits and
saves through browser DOM events, then switches back, reloads and unloads the
editor. It then closes the window with a dirty draft, keeps it, and closes again
to discard it. It checks model and navigation identity, the shared store, fresh
web sessions and completed cleanup. CI runs it on Windows; other platforms build
the Windows target but cannot execute WPF.
