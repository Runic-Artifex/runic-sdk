// The extension's DevTools page: adds the "Runic Artifex" panel and the "Runic Artifex" pane of the Elements panel. Both read the
// inspected page's Runic Artifex Inspect API (page.js), which exists only under vite-plugin-rax's development client.
chrome.devtools.panels.create("Runic Artifex", "", "panel.html");
chrome.devtools.panels.elements.createSidebarPane("Runic Artifex", (pane) => pane.setPage("sidebar.html"));
