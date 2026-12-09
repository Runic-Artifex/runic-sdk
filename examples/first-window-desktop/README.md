# First Window on Runic Artifex Desktop

The counter from [First Window](../first-window/README.md) hosted by Runic Artifex
Desktop instead of CS-WebUI, with a ReactiveUI ViewModel. Use this host when an
application needs a native window, an embedded WebView, or the platform
services described in the
[host selection guide](https://docs.runic-artifex.eu/guides/desktop/host-selection/).

| File | What it does |
| --- | --- |
| [`CounterViewModel.cs`](CounterViewModel.cs) | A ReactiveUI ViewModel with a count and an increment command. |
| [`CounterWindow.cs`](CounterWindow.cs) | The partial Window that selects the ViewModel. The same declaration opens on CS-WebUI. |
| [`Program.cs`](Program.cs) | Runs `RaxDesktopHost.Run`, opens the Window with `OpenWindowAsync<CounterWindow>()`, and awaits `WaitForCloseAsync()`. |
| [`Frontend/src/app.ts`](Frontend/src/app.ts) | Uses the same generated client contract as the CS-WebUI examples. |

The Desktop surface serves `webui.js`, and `RunicArtifex.Application.Views.Desktop` copies
its Views client into `www` as `rax-views.js`; `Frontend/index.html` loads both
before the generated client. The page names no host, so it is the same page
that CS-WebUI serves in [First Window](../first-window/README.md). The
[RunicArtifex.Desktop guide](../../packages/dotnet/RunicArtifex.Desktop/README.md) lists the
native prerequisites for each platform and the embedded WebView choices.

```sh
dotnet run --project examples/first-window-desktop -c Release
```

`RAX_APPLICATION_SERVE_ONLY=1` makes `RaxDesktopHost` start the
authenticated surface without opening a window and print
`RAX_APPLICATION_URL=<url>`, so an external browser test
(`browser-smoke.mjs`) can drive the unchanged application; `--probe-owner`
checks that closing the Window releases its ViewModel scope. CI runs both. The
example builds the Runic Artifex packages from source; replace its `ProjectReference`
and `Import` lines with `RunicArtifex.Application.Views.Desktop` and
`RunicArtifex.Application.Views.ReactiveUI` package references to copy it out.
