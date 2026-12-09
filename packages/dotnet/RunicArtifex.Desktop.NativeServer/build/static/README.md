# RunicArtifex.Desktop.NativeServer.Static.<rid>

The static library of the native Runic Artifex Desktop server for one runtime identifier, which a NativeAOT publish links
into the executable. Do not reference it: `RunicArtifex.Desktop.NativeServer` brings it through its `runtime.json` when
NuGet restores for that runtime identifier, and its build targets link it and keep it out of every output. See the
[RunicArtifex.Desktop.NativeServer README](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Desktop.NativeServer/README.md).
