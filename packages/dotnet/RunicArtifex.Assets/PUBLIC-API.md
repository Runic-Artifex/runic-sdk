# Public API

Namespace: `RunicArtifex.Assets`

- `AssetPath`
- `AssetMediaTypes`
- `AssetCacheMode`
- `AssetDescriptor`
- `AssetManifest`
- `AssetRoutingOptions`
- `IAssetSource`
- `AssetReadSnapshot`
- `AssetArchive`
- `AssetArchiveReadOptions`
- `AssetArchiveDirectoryOptions`
- `AssetArchiveSource`
- `AssetArchiveInspection`
- `EmbeddedAssetRegistration`
- `EmbeddedAssetSource`
- `DevelopmentDirectoryAssetSource` (Linux, Windows and macOS)
- `IAssetSourceChangeNotifier`
- `AssetWatchOptions`
- `AssetSourceChangedEventArgs`

No API lets an environment variable replace an application's content. The
Runic Artifex Desktop Views host reads the directory that `dotnet rax dev` passes
(`RAX_APPLICATION_DEVELOPMENT_ASSETS`, an internal contract) only in a
`Development` environment and only when the application sets no surface
options of its own.

The API is transport-neutral and depends only on the .NET base class library.
