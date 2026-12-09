using System.Net;
using RunicArtifex.Application.Testing;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Application.Views.Desktop.Hosting;
using RunicArtifex.Desktop;
using TUnit.Core;

// region/1 on the host, end to end: Runic Artifex's host embeds the window of Runic Artifex's guest in a region of a host page that the test plays
// (HostedRegionTestPage), and loads the frame launch address the guest answers without a browser.
internal sealed class HostedRegionHostTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private sealed class EmbedPolicy(string region) : IRaxHostedWindowPolicy
    {
        public ValueTask<RaxHostedWindowDecision> OpenWindowAsync(RaxHostedWindowRequest request, CancellationToken cancellationToken) =>
            ValueTask.FromResult(request.CanEmbed ? RaxHostedWindowDecision.Embed(region) : RaxHostedWindowDecision.Refuse("Region mode only."));
    }

    // RaxDesktopRegionHost=false turns the region host off (build/RunicArtifex.Application.Views.Desktop.targets); by default,
    // as in this build, it is on.
    [Test]
    public void TheRegionHostIsOnByDefault()
    {
        if (!RaxDesktopHost.IsRegionHostSupported) throw new InvalidOperationException("The region host is off in a default build.");
    }

    [Test, NotInParallel(Order = 50)]
    public async Task EmbedsTheGuestsWindowInARegionAndAttachesItAgainByName()
    {
        await using var fixture = await HostFixture.StartAsync();
        await fixture.RequireHostableAsync();
        await using var surface = await fixture.Desktop.CreateSurfaceAsync();
        var hostWindow = await surface.OpenWindowAsync(RaxDesktopHost.DefaultWindowOptions);
        var page = new HostedRegionTestPage(fixture.Host.RegionDirectory, hostWindow);
        var region = page.Declare("check");
        Check(region.Shows == "waiting", $"The page shows {region.Shows} before a window.");

        var opened = fixture.Next(opened: true);
        var attached = new TaskCompletionSource<RaxHostedRegionEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Applications.RegionAttached += (_, e) => attached.TrySetResult(e);
        var application = await fixture.Applications.StartAsync(HostedGuestProgram.Guest("main"),
            new RaxHostedApplicationOptions { Policy = new EmbedPolicy("check") });
        var window = await opened.WaitScaledAsync(Timeout);
        Check(window.PresentationKind == RaxHostedWindowPresentationKind.Region && window.Region is { Name: "check" } && window.IsOpen,
            "The window does not show in the region.");
        Check(Throws<InvalidOperationException>(() => _ = window.DesktopWindow), "A region window reports a native window of its own.");
        Check(fixture.Factory.Hosts.Count == 1, "The host opened a native window for the region window.");
        var hosted = window.Region!;
        Check((await attached.Task.WaitScaledAsync(Timeout)).Region == hosted, "RegionAttached named another region.");

        // The page loads the frame launch address: the guest redirects to its page with the frame token in the fragment.
        var first = await WaitForSourceAsync(page, "check", null);
        Check(Uri.TryCreate(first, UriKind.Absolute, out var frame) && frame.AbsolutePath.Contains("/_rax_frame/", StringComparison.Ordinal),
            $"The frame launch address is {first}.");
        Check(hosted.State == RaxHostedRegionState.Loading, $"The region is {hosted.State} before its page connected.");
        using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        using (var launch = await client.GetAsync(frame))
        {
            Check(launch.StatusCode == HttpStatusCode.SeeOther && launch.Headers.Location?.OriginalString.Contains("#rax-frame=", StringComparison.Ordinal) == true,
                $"The frame launch answered {(int)launch.StatusCode} {launch.Headers.Location}.");
        }

        // A second load of the spent code revokes the token: the host detaches and attaches again with a new code.
        using (var again = await client.GetAsync(frame)) Check(again.StatusCode == HttpStatusCode.Forbidden, $"A spent code answered {(int)again.StatusCode}.");
        var second = await WaitForSourceAsync(page, "check", first);

        // The page removes the region: the window stays open and detached, and its code no longer loads. Until then the guest
        // lets the host page frame it.
        var framing = await FramingAsync(client, second);
        Check(framing.Contains("frame-ancestors http", StringComparison.Ordinal), $"The attached guest answers with {framing}.");
        var detached = new TaskCompletionSource<RaxHostedRegionDetachReason?>(TaskCreationOptions.RunContinuationsAsynchronously);
        hosted.Detached += (_, e) => detached.TrySetResult(e.Reason);
        page.Remove("check");
        Check(await detached.Task.WaitScaledAsync(Timeout) == RaxHostedRegionDetachReason.Removed, "The region did not detach as removed.");
        Check(window.IsOpen && hosted.State == RaxHostedRegionState.Detached, $"The window is {hosted.State} after the page removed the region.");
        // region-detach is a push without a reply (host-protocol.md): Detached says that the host sent it, not that the guest
        // has applied it in its own process. Loading the code at once would race with the guest and spend the code (sdk#1487).
        // Once the guest's answers let no page frame it, it has ended the attachment, and the unused code shows whether the
        // detach revoked it.
        Check(await TestTimeouts.UntilAsync(async () => (await FramingAsync(client, second)).Contains("frame-ancestors 'none'", StringComparison.Ordinal), Timeout),
            $"The guest still lets a page frame it after the detach: {await FramingAsync(client, second)}.");
        using (var revoked = await client.GetAsync(new Uri(second)))
            Check(revoked.StatusCode == HttpStatusCode.Forbidden, $"A detached window's code answered {(int)revoked.StatusCode}.");

        // The region of the same name comes back in the same host window: the window attaches again.
        page.Declare("check");
        var third = await WaitForSourceAsync(page, "check", second);
        Check(third != first && third != second, "The window attached again with a code it had used.");

        // The host's departure asks the guest, whose main Window does not guard its close: the window closes.
        Check(await hosted.AsDepartureGuard().CanDepartAsync(null!, CancellationToken.None).AsTask().WaitScaledAsync(Timeout), "The guest refused the departure.");
        await window.Closed.WaitScaledAsync(Timeout);
        Check(await TestTimeouts.UntilAsync(() => hosted.State == RaxHostedRegionState.Ended && page.Get("check").Shows == "ended", Timeout),
            $"The region is {hosted.State} and the page shows {page.Find("check")?.Shows} after the window closed.");
        Check(await application.Exited.WaitScaledAsync(Timeout) == 0, "The guest did not exit cleanly after its Window closed.");
    }

    // A host Window's page as the host sees it (DesktopHostedRegionPage): the regions its Views connections declare through
    // hosted-regions/1, also those declared before the host followed it, reach the region directory, which answers the
    // page through the same connection; the page's origin is the embedder.
    [Test]
    public async Task AHostWindowsPageReachesTheRegionDirectoryThroughItsViewsConnection()
    {
        await using var fixture = await HostFixture.StartAsync();
        await using var surface = await fixture.Desktop.CreateSurfaceAsync();
        var hostWindow = await surface.OpenWindowAsync(RaxDesktopHost.DefaultWindowOptions);
        using var transport = new InMemoryBridgeTransport();
        using var session = new WindowContentSession(transport, new WindowContentSessionOptions());
        var regions = BridgeDispatcher.For(transport).HostedRegions;
        var hello = transport.Request("""{"kind":"hello","protocol":5,"session":"s1","client":{"name":"test-client","version":"1.0.0"},"features":["hosted-regions/1"]}""", "c1");
        Check(hello.StartsWith("""{"ok":true""", StringComparison.Ordinal), $"The hello was answered {hello}.");
        Check(transport.Request("""{"kind":"hosted-region-declare","name":"check"}""", "c1") == """{"ok":true}""", "The declaration failed.");

        var directory = new HostedRegionDirectory();
        var page = DesktopHostedRegionPage.Follow(directory, regions, new HostedMenuWindow(), hostWindow, new Uri("http://127.0.0.1:38200/index.html"));
        Check(page.Embedder == "http://127.0.0.1:38200" && page.AllowsSameSite && ReferenceEquals(page.NativeWindow, hostWindow),
            $"The page's embedder is {page.Embedder}.");
        Check(transport.Request("""{"kind":"hosted-region-declare","name":"other","sizing":"content-height"}""", "c1") == """{"ok":true}""", "The declaration failed.");
        await regions.WhenRaised();
        await BridgeTargetedPushes.For(transport).WhenSent();
        // No window waits for either region: the directory empties both as waiting, the earlier one too.
        var pushes = transport.TakeMessages().Select(static message => message.Json).ToArray();
        Check(pushes.SequenceEqual([
            """{"kind":"hosted-region-empty","name":"check","reason":"waiting"}""",
            """{"kind":"hosted-region-empty","name":"other","reason":"waiting"}""",
        ]), $"The page received [{string.Join(", ", pushes)}].");
        Check(DesktopHostedRegionPage.Origin(new Uri("http://[::1]:40117/a/b")) == "http://[::1]:40117", "An IPv6 origin is not serialized as browsers do.");
        await hostWindow.CloseAsync();
    }

    // The frame launch address the page shows, once it is another than previous.
    private static async Task<string> WaitForSourceAsync(HostedRegionTestPage page, string name, string? previous)
    {
        string? Source() => page.Find(name) is { Shows: "content", Src: { } src } && src != previous ? src : null;
        Check(await TestTimeouts.UntilAsync(() => Source() is not null, Timeout), $"The page shows {page.Find(name)?.Shows} {page.Find(name)?.Src}.");
        return Source()!;
    }

    // The Content-Security-Policy, with its frame-ancestors, of the guest's listener behind a frame launch address, as it
    // answers a code that is not one: that answer spends and revokes nothing.
    private static async Task<string> FramingAsync(HttpClient client, string frame)
    {
        using var answer = await client.GetAsync(new Uri(new Uri(frame), "not-a-code"));
        return answer.Headers.TryGetValues("Content-Security-Policy", out var policies) ? string.Join("; ", policies) : $"no Content-Security-Policy ({(int)answer.StatusCode})";
    }

    private static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return true; }
        return false;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
