- **On Windows, editing keys in a text field no longer run a menu shortcut.** A key that a focused editable target
  acts on belongs to the page, as on Linux, where GTK runs a shortcut only after WebKit's handler left the key. In a
  text `input`, a `textarea`, a `contenteditable` element or a design-mode document, the WebView2 host no longer
  matches Backspace, Delete, the arrows, Home and End (alone or with Shift, Ctrl or both) or the reserved editing
  shortcuts Ctrl+Z, Ctrl+Y, Ctrl+Shift+Z, Ctrl+X, Ctrl+C, Ctrl+V and Ctrl+A against the menu bar, so a shortcut bound
  to Ctrl+Backspace no longer runs while the field erases a word. Keys without an editing meaning there, such as
  Ctrl+N, Ctrl+O or F2, still run their items from a field; a key the page cancels with `preventDefault` still runs
  none, and the `app` shortcut lease is unchanged.
