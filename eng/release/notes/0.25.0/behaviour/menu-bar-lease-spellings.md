- **The in-page menu bar accepts `"rax"` as well as `"runic"` to return a shortcut lease.** For the <!-- rax-rename: keep -->
  [rename window](../../../specs/application/README.md#rename-window), Runic Artifex Desktop and CS-WebUI hosts accept both
  spellings of `menu-bar-shortcuts`'s value that returns the `"app"` lease, under either name of the route, so a page
  on either side of the rename keeps its shortcuts. Other values are still refused with `invalid-request`. The page
  still sends `"runic"`; a 0.24 host accepts only `"runic"`. See the <!-- rax-rename: keep -->
  [shortcut lease](../../../specs/desktop/menu-bar-page.md#shortcut-lease).
