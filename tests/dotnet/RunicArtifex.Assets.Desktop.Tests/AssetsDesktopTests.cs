using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using RunicArtifex.Assets.AspNetCore;
using RunicArtifex.Desktop;
using RunicArtifex.Assets.Desktop;
using TUnit.Core;

namespace RunicArtifex.Assets.Desktop.Tests;

internal sealed class AssetsDesktopTests
{
    [Test, DisplayName("Desktop delivery preserves asset streams, cache metadata, ranges, and HEAD")]
    public async Task DesktopDelivery()
    {
        byte[] content = "hello"u8.ToArray();
        var source = new MemorySource(content);
        await using var host = await DesktopHost.StartAsync().ConfigureAwait(false);
        await using var surface = await host.CreateSurfaceAsync(new DesktopSurfaceOptions
        {
            Content = new DesktopContent.Handler(source.ToDesktopContentHandler()),
        }).ConfigureAwait(false);
        using var client = new HttpClient();

        using HttpResponseMessage full = await client.GetAsync(surface.Url).ConfigureAwait(false);
        Equal(HttpStatusCode.OK, full.StatusCode);
        Equal("hello", await full.Content.ReadAsStringAsync().ConfigureAwait(false));
        Equal(source.Manifest.EntryPoint.EntityTag, full.Headers.ETag!.Tag);
        Equal("no-cache", full.Headers.CacheControl!.ToString());

        using var rangeRequest = new HttpRequestMessage(HttpMethod.Get, surface.Url);
        rangeRequest.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(1, 3);
        using HttpResponseMessage range = await client.SendAsync(rangeRequest).ConfigureAwait(false);
        Equal(HttpStatusCode.PartialContent, range.StatusCode);
        Equal("ell", await range.Content.ReadAsStringAsync().ConfigureAwait(false));
        Equal("bytes 1-3/5", range.Content.Headers.ContentRange!.ToString());

        using var cachedRequest = new HttpRequestMessage(HttpMethod.Get, surface.Url);
        cachedRequest.Headers.TryAddWithoutValidation("If-None-Match", source.Manifest.EntryPoint.EntityTag);
        using HttpResponseMessage cached = await client.SendAsync(cachedRequest).ConfigureAwait(false);
        Equal(HttpStatusCode.NotModified, cached.StatusCode);

        using var head = new HttpRequestMessage(HttpMethod.Head, surface.Url);
        using HttpResponseMessage headResponse = await client.SendAsync(head).ConfigureAwait(false);
        Equal(HttpStatusCode.OK, headResponse.StatusCode);
        Equal(5L, headResponse.Content.Headers.ContentLength);

        // Only bodies that Desktop opens and owns acquire a snapshot.
        Equal(2, source.Opened);
        Equal(source.Opened, source.Disposed);

        source.ReplaceContent = true;
        using HttpResponseMessage replaced = await client.GetAsync(surface.Url).ConfigureAwait(false);
        Equal(HttpStatusCode.InternalServerError, replaced.StatusCode);
        Equal(source.Opened, source.Disposed);
    }

    [Test, DisplayName("Desktop and ASP.NET Core route one manifest identically")]
    public async Task RoutingParity()
    {
        var source = new RoutingSource(
            ("index.html", "entry", true),
            ("app.js", "script", false),
            ("assets/logo.svg", "logo", false),
            ("docs/guide", "guide", false),
            ("my file.txt", "spaced", false),
            ("assets/app.css", "style", false));
        var exact = new AssetRoutingOptions
        {
            ServeEntryPointAtRoot = false,
            EnableSinglePageApplicationFallback = false,
        };
        var noFallback = new AssetRoutingOptions { EnableSinglePageApplicationFallback = false };

        // Expected body, or null for 404, per routing policy: default, no fallback, exact.
        (string Path, string? Default, string? NoFallback, string? Exact)[] cases =
        [
            ("/", "entry", "entry", null),
            ("/index.html", "entry", "entry", "entry"),
            ("/app.js", "script", "script", "script"),
            ("/assets/logo.svg", "logo", "logo", "logo"),
            ("/docs/guide", "guide", "guide", "guide"),
            ("/settings", "entry", null, null),
            ("/settings/profile", "entry", null, null),
            ("/missing.js", null, null, null),
            ("/assets/missing.css", null, null, null),
            ("/Index.html", null, null, null),
            ("/settings/", null, null, null),
            ("/bad:name", null, null, null),
            ("/my%20file.txt", "spaced", "spaced", "spaced"),
            ("/assets/app.css", "style", "style", "style"),
        ];

        foreach ((AssetRoutingOptions? routing, int column) in new (AssetRoutingOptions?, int)[]
        {
            (null, 0), (noFallback, 1), (exact, 2),
        })
        {
            await using var desktopHost = await DesktopHost.StartAsync().ConfigureAwait(false);
            await using var surface = await desktopHost.CreateSurfaceAsync(new DesktopSurfaceOptions
            {
                Content = new DesktopContent.Handler(source.ToDesktopContentHandler(routing)),
            }).ConfigureAwait(false);

            foreach (string prefix in new[] { "", "ui" })
            {
                await using WebApplication web = await StartAspNetCoreAsync(source, prefix, routing).ConfigureAwait(false);
                var aspNetBase = new Uri(web.Urls.Single() + "/" + (prefix.Length == 0 ? "" : prefix + "/"));
                using var client = new HttpClient();
                foreach (var testCase in cases)
                {
                    string? expected = column switch { 0 => testCase.Default, 1 => testCase.NoFallback, _ => testCase.Exact };
                    string label = $"{testCase.Path} (policy {column}, prefix '{prefix}')";
                    var desktop = await SendAsync(client, HttpMethod.Get, surface.Url, testCase.Path).ConfigureAwait(false);
                    var aspNet = await SendAsync(client, HttpMethod.Get, aspNetBase, testCase.Path).ConfigureAwait(false);
                    Equal(expected is null ? HttpStatusCode.NotFound : HttpStatusCode.OK, desktop.Status, $"Desktop GET {label}");
                    Equal(desktop.Status, aspNet.Status, $"ASP.NET Core GET {label}");
                    if (expected is not null)
                    {
                        Equal(expected, desktop.Body, $"Desktop GET {label}");
                        Equal(expected, aspNet.Body, $"ASP.NET Core GET {label}");
                        // One archive gets one Content-Type on both hosts; text types say UTF-8.
                        Equal(aspNet.ContentType, desktop.ContentType, $"Content-Type {label}");
                        Equal(desktop.ContentType!.StartsWith("text/", StringComparison.Ordinal), desktop.ContentType.EndsWith("; charset=utf-8", StringComparison.Ordinal),
                            $"text charset {label}: {desktop.ContentType}");
                    }

                    var desktopHead = await SendAsync(client, HttpMethod.Head, surface.Url, testCase.Path).ConfigureAwait(false);
                    var aspNetHead = await SendAsync(client, HttpMethod.Head, aspNetBase, testCase.Path).ConfigureAwait(false);
                    Equal(desktop.Status, desktopHead.Status, $"Desktop HEAD {label}");
                    Equal(desktop.Status, aspNetHead.Status, $"ASP.NET Core HEAD {label}");
                    Equal("", desktopHead.Body + aspNetHead.Body, $"HEAD body {label}");

                    // The Desktop host answers 405 to every other method before the content handler runs.
                    // ASP.NET Core claims only GET and HEAD, so other methods stay free for app endpoints.
                    Equal(HttpStatusCode.MethodNotAllowed, (await SendAsync(client, HttpMethod.Post, surface.Url, testCase.Path).ConfigureAwait(false)).Status, $"Desktop POST {label}");
                    Equal(HttpStatusCode.NotFound, (await SendAsync(client, HttpMethod.Post, aspNetBase, testCase.Path).ConfigureAwait(false)).Status, $"ASP.NET Core POST {label}");
                }

                // Hosts decode %2F differently: the Desktop host passes a decoded path, while ASP.NET
                // Core keeps %2F, which is not a valid asset path. Both reject %2F traversal.
                if (prefix.Length == 0)
                {
                    Equal(HttpStatusCode.OK, (await SendAsync(client, HttpMethod.Get, surface.Url, "/assets%2Flogo.svg").ConfigureAwait(false)).Status, "Desktop %2F");
                    Equal(HttpStatusCode.NotFound, (await SendAsync(client, HttpMethod.Get, aspNetBase, "/assets%2Flogo.svg").ConfigureAwait(false)).Status, "ASP.NET Core %2F");
                    Equal(HttpStatusCode.NotFound, (await SendAsync(client, HttpMethod.Get, surface.Url, "/assets/..%2Fapp.js").ConfigureAwait(false)).Status, "Desktop %2F traversal");
                    Equal(HttpStatusCode.NotFound, (await SendAsync(client, HttpMethod.Get, aspNetBase, "/assets/..%2Fapp.js").ConfigureAwait(false)).Status, "ASP.NET Core %2F traversal");
                }

                if (prefix.Length != 0)
                {
                    // The bare prefix resolves like its root.
                    var bare = await SendAsync(client, HttpMethod.Get, new Uri(web.Urls.Single() + "/"), prefix).ConfigureAwait(false);
                    Equal(column == 2 ? HttpStatusCode.NotFound : HttpStatusCode.OK, bare.Status, $"ASP.NET Core bare /{prefix} (policy {column})");
                }
            }
        }
    }

    // SEC-06: AssetRoutingOptions.ContentSecurityPolicy reaches HTML only, on Desktop beside the framing policy and in
    // ASP.NET Core alone; the surface's own policy is not repeated when it is the same.
    [Test, DisplayName("Desktop and ASP.NET Core send the routing policy with HTML only")]
    public async Task PolicyOnHtmlOnly()
    {
        const string Policy = "default-src 'self'; object-src 'none'";
        var source = new RoutingSource(("index.html", "entry", true), ("app.js", "script", false));
        var routing = new AssetRoutingOptions { ContentSecurityPolicy = Policy };
        await using var desktopHost = await DesktopHost.StartAsync().ConfigureAwait(false);
        await using var surface = await desktopHost.CreateSurfaceAsync(new DesktopSurfaceOptions
        {
            Content = new DesktopContent.Handler(source.ToDesktopContentHandler(routing)),
        }).ConfigureAwait(false);
        await using var both = await desktopHost.CreateSurfaceAsync(new DesktopSurfaceOptions
        {
            Content = new DesktopContent.Handler(source.ToDesktopContentHandler(routing)),
            ContentSecurityPolicy = Policy,
        }).ConfigureAwait(false);
        await using WebApplication web = await StartAspNetCoreAsync(source, "", routing).ConfigureAwait(false);
        using var client = new HttpClient();

        async Task<string> PoliciesAsync(Uri url)
        {
            using HttpResponseMessage response = await client.GetAsync(url).ConfigureAwait(false);
            Equal(HttpStatusCode.OK, response.StatusCode, url.ToString());
            return response.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? values) ? string.Join(" | ", values) : "";
        }

        foreach (string path in new[] { "", "index.html", "settings" })
        {
            Equal($"frame-ancestors 'self' | {Policy}", await PoliciesAsync(new Uri(surface.Url, path)).ConfigureAwait(false), $"Desktop /{path}");
            Equal($"frame-ancestors 'self' | {Policy}", await PoliciesAsync(new Uri(both.Url, path)).ConfigureAwait(false), $"Desktop with surface policy /{path}");
            Equal(Policy, await PoliciesAsync(new Uri(new Uri(web.Urls.Single() + "/"), path)).ConfigureAwait(false), $"ASP.NET Core /{path}");
        }

        Equal("frame-ancestors 'self'", await PoliciesAsync(new Uri(surface.Url, "app.js")).ConfigureAwait(false), "Desktop script");
        Equal("", await PoliciesAsync(new Uri(new Uri(web.Urls.Single() + "/"), "app.js")).ConfigureAwait(false), "ASP.NET Core script");
    }

    private static async Task<WebApplication> StartAspNetCoreAsync(
        IAssetSource source,
        string prefix,
        AssetRoutingOptions? routing)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        WebApplication app = builder.Build();
        app.MapRaxAssetSource(source, prefix, routing);
        await app.StartAsync().ConfigureAwait(false);
        return app;
    }

    private static async Task<(HttpStatusCode Status, string Body, string? ContentType)> SendAsync(
        HttpClient client,
        HttpMethod method,
        Uri baseUrl,
        string path)
    {
        using var request = new HttpRequestMessage(method, new Uri(baseUrl.AbsoluteUri + path.TrimStart('/')));
        using HttpResponseMessage response = await client.SendAsync(request).ConfigureAwait(false);
        return (response.StatusCode, await response.Content.ReadAsStringAsync().ConfigureAwait(false), response.Content.Headers.ContentType?.ToString());
    }

    private static void Equal<T>(T expected, T actual, string? context = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{context}{(context is null ? "" : ": ")}Expected {expected}, received {actual}.");
    }
}

internal sealed class RoutingSource : IAssetSource
{
    private readonly Dictionary<string, byte[]> _contents = new(StringComparer.Ordinal);

    internal RoutingSource(params (string Path, string Content, bool EntryPoint)[] assets)
    {
        var descriptors = new List<AssetDescriptor>();
        foreach ((string path, string text, bool entryPoint) in assets)
        {
            byte[] content = Encoding.UTF8.GetBytes(text);
            _contents.Add(path, content);
            descriptors.Add(new AssetDescriptor(
                path,
                AssetMediaTypes.Resolve(path),
                content.Length,
                Convert.ToHexStringLower(SHA256.HashData(content)),
                entryPoint));
        }

        Manifest = new AssetManifest(descriptors);
    }

    public AssetManifest Manifest { get; }
    public ValueTask ValidateAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    public ValueTask<AssetReadSnapshot> OpenAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        Manifest.TryGetAsset(relativePath, out AssetDescriptor? descriptor);
        return ValueTask.FromResult(new AssetReadSnapshot(
            descriptor ?? throw new FileNotFoundException(relativePath),
            new MemoryStream(_contents[descriptor.RelativePath], writable: false)));
    }
}

internal sealed class MemorySource : IAssetSource
{
    private readonly byte[] _content;

    internal MemorySource(byte[] content)
    {
        _content = content;
        string digest = Convert.ToHexStringLower(SHA256.HashData(content));
        Manifest = new AssetManifest([
            new AssetDescriptor("index.html", "text/html; charset=utf-8", content.Length, digest, isEntryPoint: true),
        ]);
    }

    public AssetManifest Manifest { get; }
    internal int Opened;
    internal int Disposed;
    internal bool ReplaceContent { get; set; }
    public ValueTask ValidateAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    public ValueTask<AssetReadSnapshot> OpenAsync(
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref Opened);
        byte[] content = ReplaceContent ? "other"u8.ToArray() : _content;
        AssetDescriptor descriptor = ReplaceContent
            ? new AssetDescriptor("index.html", "text/html; charset=utf-8", content.Length,
                Convert.ToHexStringLower(SHA256.HashData(content)), isEntryPoint: true)
            : Manifest.EntryPoint;
        return ValueTask.FromResult(new AssetReadSnapshot(descriptor, new TrackedStream(content, this)));
    }

    private sealed class TrackedStream(byte[] content, MemorySource owner) : MemoryStream(content, writable: false)
    {
        private int _disposed;

        protected override void Dispose(bool disposing)
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) Interlocked.Increment(ref owner.Disposed);
            base.Dispose(disposing);
        }
    }
}
