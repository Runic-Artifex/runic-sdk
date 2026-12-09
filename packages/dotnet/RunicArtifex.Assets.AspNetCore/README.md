# RunicArtifex.Assets.AspNetCore

Serve a Runic Artifex Assets manifest through ASP.NET Core GET and HEAD endpoints without
recreating its media types, cache policy, content lengths, or entity tags.

## Install

```bash
dotnet add package RunicArtifex.Assets.AspNetCore --prerelease
```

The package targets **.NET 10**, uses the shared `Microsoft.AspNetCore.App`
framework, and brings `RunicArtifex.Assets` with it.
Choose this adapter for ASP.NET Core; choose the core package alone when you
only need an asset source or archive.

## Map an embedded Vite build

After configuring `RaxAssetsDist` in the web application's project and
building the Vite `dist` directory, map the source in `Program.cs`:

```csharp
using System.Reflection;
using RunicArtifex.Assets;
using RunicArtifex.Assets.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

AssetArchiveSource assets = AssetArchive.ReadEmbedded(
    Assembly.GetExecutingAssembly());

app.MapRaxAssetSource(assets);
app.Run();
```

This serves the Vite entry point at `/` and `/index.html`, every manifest path
at its exact URL, and the entry point for missing paths without a file extension
(such as `/settings/profile`), so client-side routes survive a reload. A path
with a trailing slash, such as `/settings/`, is not an asset path and is not
served.

The endpoint matches only `GET` and `HEAD` requests for paths that resolve this
way. It runs after the application's own endpoints, including controller routes,
and before `MapFallback`. Other requests reach static files, a fallback or a
`404`.

With the fallback on, an unknown extensionless `GET` below the mount, such as
`/api/typo`, returns the entry point with status `200`. If the same application
serves an API, mount the assets under a prefix or turn the fallback off. Add an
optional prefix when assets should live below a route:

```csharp
app.MapRaxAssetSource(assets, "ui");
```

`/ui` and `/ui/` both serve the entry point. Relative URLs in the document
resolve against `/` when it is requested as `/ui`, so build the frontend with an
absolute base, such as Vite's `base: "/ui/"`.

The Desktop adapter in `RunicArtifex.Assets.Desktop` resolves paths with the same
`AssetManifest.TryResolveRequestPath` rules and defaults, so one archive routes
identically on both hosts. The hosts differ outside the adapters: Runic Artifex Desktop
answers other methods with `405` and decodes `%2F` in request paths, while
ASP.NET Core leaves both to the application. Pass `AssetRoutingOptions` to
change the rules:

```csharp
// Only exact manifest paths; the root and unknown paths return 404.
app.MapRaxAssetSource(assets, routing: new AssetRoutingOptions
{
    ServeEntryPointAtRoot = false,
    EnableSinglePageApplicationFallback = false,
});
```

The adapter accepts any `IAssetSource`, which opens each asset's descriptor and
stream together: `AssetArchiveSource`, `EmbeddedAssetSource`,
`DevelopmentDirectoryAssetSource` or your own.

To serve an asset from your own endpoint, resolve it and call the
`HttpContext` extension `WriteAssetAsync`, which writes the same headers and
handles conditional and range requests:

```csharp
app.MapGet("/download/{name}", async (HttpContext context, string name) =>
{
    if (assets.Manifest.TryGetAsset("downloads/" + name, out AssetDescriptor? asset))
        await context.WriteAssetAsync(assets, asset);
    else
        context.Response.StatusCode = StatusCodes.Status404NotFound;
});
```

A minimal-API handler can return `RaxAssetResults.Asset` instead. The path
resolves with the same routing rules when the result runs, against the source's
current manifest, and a path that does not resolve is `404`:

```csharp
app.MapGet("/app/{**path}", (string? path) => RaxAssetResults.Asset(assets, path ?? ""));
```

## Content-Security-Policy

Set `AssetRoutingOptions.ContentSecurityPolicy` to send a policy with every
HTML asset; scripts, styles and other assets are sent without it. The archive
carries no policy, because only the application knows its script and connect
origins:

```csharp
app.MapRaxAssetSource(assets, routing: new AssetRoutingOptions
{
    ContentSecurityPolicy = "default-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'",
});
```

`MapRaxAssetSource`, `RaxAssetResults.Asset` and the Desktop adapter send
it; `WriteAssetAsync` does not. A value with a line break or another control
character throws `ArgumentException`.

## Static files middleware

`RaxAssetFileProvider` exposes a source as an `IFileProvider`, for
`UseStaticFiles`, `UseDefaultFiles`, `UseDirectoryBrowser` or another consumer
of file providers:

```csharp
var files = new RaxAssetFileProvider(assets);
app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
```

Its files are the declared assets and its directories are their parents. A
file has no physical path, and its last-modified time is the archive format's
fixed timestamp (1980-01-01). `CreateReadStream` waits for the source's
`OpenAsync`: archive, embedded and development-directory sources open at once,
and another source blocks the request thread. `Watch` fires on the next change
of a source that implements `IAssetSourceChangeNotifier`, such as
`DevelopmentDirectoryAssetSource`, whatever the filter.

The static files middleware computes its own entity tags from the length and
the timestamp, and applies neither the manifest's cache modes nor a
Content-Security-Policy. Prefer `MapRaxAssetSource` when nothing else needs a
file provider.

## HTTP behavior

Responses preserve the manifest-owned content type, length, cache-control
value, and strong `ETag`, and include `X-Content-Type-Options: nosniff`. `text/*`
content types without a charset are sent with `; charset=utf-8`, as the Desktop
adapter sends them, so one archive gets the same `Content-Type` on both hosts. `HEAD` returns the same
headers without a body.
Matching `If-None-Match` values receive `304 Not Modified`. Unknown and invalid
paths that the routing options do not send to the entry point return `404`; the
adapter never serves files outside the manifest.

## Documentation and support

- [Assets documentation](https://docs.runic-artifex.eu/products/runic-assets)
- [Vite archive consumer example](https://github.com/Runic-Artifex/sdk/tree/main/tests/fixtures/assets/RunicArtifex.Assets.PackageConsumer)
- [Issues and support](https://github.com/Runic-Artifex/sdk/issues)
- [MIT License](https://github.com/Runic-Artifex/sdk/blob/main/LICENSE)
