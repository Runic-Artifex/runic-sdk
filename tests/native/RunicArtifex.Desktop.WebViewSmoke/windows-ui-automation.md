# Windows UI Automation smoke

`windows-ui-automation.ps1` must run in the user's interactive Windows session.
It starts the supplied JIT or NativeAOT `RunicArtifex.Desktop.WebViewSmoke.exe` with
`--ui-automation`, finds its WebView2 controls through UI Automation, writes the
edit value with `ValuePattern`, verifies the initial native edit focus, invokes
controls with `InvokePattern`, and requires the resulting live output to appear
in the native accessibility tree. It then invokes a visible Finish button, so
the fixture only exits after the automation client has observed the output.

```powershell
./windows-ui-automation.ps1 `
  -Executable C:\path\to\RunicArtifex.Desktop.WebViewSmoke.exe `
  -ReceiptPath C:\path\to\uia-receipt.json
```

SSH runs in Session 0 and cannot observe desktop UI. When the test user is
already signed in, `run-windows-ui-automation.ps1` starts the driver through a
unique Scheduled Task with an `Interactive` logon type, waits for the receipt,
and removes that task. It can therefore be called from Session 0 without
pretending that Session 0 itself has a desktop:

```powershell
./run-windows-ui-automation.ps1 `
  -Executable C:\path\to\RunicArtifex.Desktop.WebViewSmoke.exe `
  -AutomationScript .\windows-ui-automation.ps1 `
  -ReceiptPath C:\path\to\uia-receipt.json
```

The scripts do not install software. Optional Narrator checks start Narrator and
normal completion and failure restore the clipboard. They create
and remove receipt-specific input/output files. The native open-file dialog
returns a real `IDocumentFileLease` (`OpenDocumentAsync`), which reads the selection twice and
reopens it from its bookmark without writing it; open and save cancellation must return `Dismissed`.
The save path acquires an `IDocumentFileLease` (`SaveDocumentAsync`), stages and commits three
`RequireAtomicReplace` writes on the same lease, reads each back, and reopens the document from its bookmark. It tests a new destination, then declines and accepts native overwrite confirmation for an existing destination, checking that declining preserves its original bytes. The driver independently verifies the saved bytes and unchanged
input file. Both open/save selectors use native control IDs, including the save
dialog's `FileNameControlHost` and child `Edit`, rather than localized labels. The pointer check uses a UIA
clickable point for the named target rather than a hard-coded screen coordinate.
Add `-RequireExecutableOnly` for NativeAOT. The task runner then requires the
executable to be the only file in its directory. Copying only the NativeAOT
`.exe` to an empty test directory therefore proves that its linked loader can
start the installed WebView2 runtime. A JIT publish uses its packaged loader and
runs without that switch.

This smoke covers semantic WebView2 accessibility, programmatic editable focus,
value and invoke patterns, actual `SendKeys` text entry, Tab/Shift+Tab/Enter
behavior, a UIA-point mouse click, native open-file selection, open/save dismissal,
atomic save, live output, and clean fixture lifecycle. Forward and reverse Tab
navigation covers every form control and requires both `HasKeyboardFocus` and
matching `AutomationElement.FocusedElement` identity. An accessible DOM focus
output supplements these native checks. Escaped text is submitted as one keyboard
sequence and consumed before navigation; the earlier button-focus limitation no
longer reproduces with this sequencing.

Use `-DisplayScale 125` (also 100, 150, 175 or 200, when offered by the display)
to select a standard scale through Windows Settings, assert the host DPI, and
restore the original scale in `finally`. Keep `windows-display-scaling.ps1` beside
the driver. Close Settings first; use an unlocked dedicated desktop, and do not
run these tests concurrently. The helper does not change resolution or custom
scaling. A hard process kill cannot restore Settings; restore the original scale
manually if interrupted. `-ExpectedDpi 144` only asserts the existing scale.

Add `-TransitionScale 150` to `-DisplayScale 125` to change scale while the host is
open. The test requires the window dimensions to follow the DPI ratio before
checking pointer input and dialogs. Receipts record both DPI values and window
sizes. The host uses per-monitor V2 awareness on its own UI thread, scales window
sizes, and handles `WM_DPICHANGED` without changing the application's process DPI
policy. UIA pointer input uses physical screen coordinates.

Physical keyboard devices, candidate-popup placement, independent speech
recognition, movement between separate monitors, and visual rendering judgments
remain outside this smoke. Native inhibition is covered separately: the
maintained `--system-only` test runs from SSH, while full display and system
acquisition requires an interactive desktop; `powercfg /requests` observation
also requires elevation.

## Narrator

Add `-Narrator` to either command above. Narrator can run independently. Run in an unlocked, dedicated test
session with an English (US/UK) or German keyboard, no existing Narrator process,
and a working default audio output. Keep the helper files `windows-accessibility.ps1`
and `windows-loopback.cs` alongside the driver. Narrator role assertions currently
recognize English and German speech; another locale needs equivalent role words.

Narrator runs after keyboard and picker checks. The driver focuses the edit
and button, requests Narrator's read-current-item command, and checks the labels
and roles in Narrator's own copied speech text. A test-only WASAPI helper records
the default render endpoint into PCM WAV files and rejects silence or less than
one second of audio. It never opens a microphone. These checks establish native
speech text and non-silent output; they do not independently transcribe the WAVs
or judge pronunciation. Narrator's exit shortcut is followed by a process-exit
check. The task runner can also terminate the exact owned Narrator PID/start time
if the driver is interrupted. Existing Narrator sessions are rejected untouched.

Receipts have an `accessibility` section; sibling `.narrator.json`,
`.narrator-*.txt` and `.narrator-*.wav` files retain diagnostics. A hard process kill
cannot execute the driver's language/clipboard restoration; use the dedicated
test account and restore its original input settings after such an interruption.
The normal bounded error paths run restoration. Do not run interactive suites
concurrently in the same desktop.
