using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Desktop;

// This suite's executable as a browser (serve-only) host (host-protocol.md, Browser hosts), for
// hosted-region-browser-smoke.mjs: it serves one Window whose page, from the folder it is given, holds
// <rax-hosted-region name="check">, and shows the window of a guest (HostedGuestProgram's region-page mode) there. It
// prints the page's address as any serve-only application does, and stops after a line on standard input.
internal static class RegionBrowserHostProgram
{
    internal const string Argument = "--region-browser-host";

    private sealed class EmbedPolicy : IRaxHostedWindowPolicy
    {
        public ValueTask<RaxHostedWindowDecision> OpenWindowAsync(RaxHostedWindowRequest request, CancellationToken cancellationToken) =>
            ValueTask.FromResult(request is { CanEmbed: true, CanOpenWindow: false }
                ? RaxHostedWindowDecision.Embed("check")
                : RaxHostedWindowDecision.Refuse("The browser host shows windows only in its region."));
    }

    public static int Run(string folder)
    {
        var services = new ServiceCollection();
        // The host Window's ViewModel and its Bridge, as the guest program's.
        services.AddScoped<OrderedCollectionModel>();
        services.AddScoped<Func<IBridgeTransport, OrderedCollectionModel, IDisposable>>(
            _ => (transport, model) => new OrderedCollectionBridge(transport, model));
        services.AddRaxWindowService();
        services.AddRaxHostedApplications();
        var provider = services.BuildServiceProvider();
        using var disposal = new AsyncDisposal(provider);
        return RaxDesktopHost.Run(provider, new DesktopHostOptions { WaitForConnection = false },
            new RaxDesktopHostOptions
            {
                ServeOnly = true,
                SurfaceOptions = new DesktopSurfaceOptions { Content = new DesktopContent.Directory(folder, "index.html") },
            },
            async host =>
            {
                await using var window = await host.OpenWindowAsync<ConformanceMainWindow>();
                await using var guest = await host.HostedApplications.StartAsync(HostedGuestProgram.Guest("region-page"),
                    new RaxHostedApplicationOptions { Policy = new EmbedPolicy() });
                Console.Out.WriteLine("RAX_TEST_GUEST_STARTED");
                Console.Out.Flush();
                await window.WaitForCloseAsync();
                return 0;
            });
    }
}
