# macOS selected-file access fixture

The native CI job retains an ad-hoc signed sandboxed NativeAOT app. Signing is
preparation for a manual test; it does not count as a user permission grant.
CI also runs it with `--bookmark-probe <file outside the container>`, which
checks security-scoped bookmarks of a file in the container
(`com.apple.security.files.bookmarks.app-scope`) and that the file outside the
container, which the user never chose, gets none.

Extract the retained tarball to preserve executable permissions.
On Apple Silicon macOS, create a small text file outside the application's
container, then run the retained app from Terminal:

```sh
RaxPlatform.app/Contents/MacOS/RunicArtifex.Platform.Runtime.Tests --treenode-filter "/*/*/*/*[Category=NativeSelect]"
```

Select that file in the owned open sheet. The test reads at most 4096 bytes without
printing content, then releases the acquired lease. Cancellation/dismissal of the
manual selection fails the evidence run; it is not recorded as granted access.
The native watchdog permits five minutes for this manual run.

Record the OS version, binary commit/hash, codesign entitlement output, selection
location relative to the sandbox, and complete test log. Repeat with a revoked or
inaccessible resource and record the typed permission failure. Confirm the sheet
is attached to the app window and focus returns after cancellation. Do not record
private file content. The provider balances only security access it starts; it
makes no retained-bookmark or general filesystem permission promise.

The Runtime test uses a `RunicArtifex.Desktop` embedded WebView as the native window
owner, with the provider selected directly from `RunicArtifex.Platform`. For an ordinary
desktop-session selection test, the same `NativeSelect` category works with the
Windows/Linux/macOS executable outside a sandbox. Linux Wayland/portal evidence
additionally needs a supported compositor and portal; Xvfb cancellation is not a
substitute.
