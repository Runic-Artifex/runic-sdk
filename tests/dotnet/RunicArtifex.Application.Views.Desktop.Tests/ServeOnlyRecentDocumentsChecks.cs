using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Desktop;
using RunicArtifex.Platform;
using TUnit.Core;

// B5 review: AddRaxPlatformServices' recent documents decide on first use, so a host whose options alone make it
// serve-only never writes the desktop's recent documents.
internal sealed class ServeOnlyRecentDocumentsChecks
{
    [Test, NotInParallel(Order = 47)]
    public async Task OptionsOnlyServeOnlyMakesRecentDocumentsUnavailable()
    {
        if (RaxDesktopHost.ServeOnlyRequested) throw new InvalidOperationException("Run the case without RAX_APPLICATION_SERVE_ONLY.");
        foreach (var serveOnly in new[] { true, false })
        {
            await using var provider = new ServiceCollection().AddRaxPlatformServices().BuildServiceProvider();
            await using var desktop = await DesktopHost.StartAsync(new DesktopHostOptions { WindowHostFactory = new NativeDispatchFactory(), WaitForConnection = false });
            _ = new RaxDesktopHost(provider, desktop, new RaxDesktopHostOptions { ServeOnly = serveOnly });
            var recent = provider.GetRequiredService<IDesktopRecentDocuments>();
            var status = DesktopServiceStatus.Get(recent);
            if (serveOnly)
            {
                Require(status is CapabilityStatus.Unavailable(PlatformUnavailableReason.BackendUnavailable), $"A serve-only host's recent documents report {status}.");
                var added = await recent.AddAsync(Path.GetFullPath("/tmp/rax-serve-only.txt"));
                Require(added is PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.BackendUnavailable), $"A serve-only host noted a document: {added}.");
            }
            else
            {
                Require(status is CapabilityStatus.Available || !(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()),
                    $"A host that shows its Windows reports {status}.");
            }
        }
    }

    // Hosted mode (rax-host/1, D055.8): recent documents are unavailable, as in serve-only mode. RaxDesktopHost.Run
    // records hosted mode; the record is checked directly here.
    [Test, NotInParallel(Order = 47)]
    public async Task HostedModeMakesRecentDocumentsUnavailable()
    {
        if (RaxDesktopHost.ServeOnlyRequested) throw new InvalidOperationException("Run the case without RAX_APPLICATION_SERVE_ONLY.");
        await using var provider = new ServiceCollection().AddRaxPlatformServices().BuildServiceProvider();
        provider.GetRequiredService<DesktopServeOnlyState>().Record(serveOnly: false, hosted: true);
        var recent = provider.GetRequiredService<IDesktopRecentDocuments>();
        var status = DesktopServiceStatus.Get(recent);
        Require(status is CapabilityStatus.Unavailable(PlatformUnavailableReason.BackendUnavailable), $"A hosted application's recent documents report {status}.");
        var added = await recent.AddAsync(Path.GetFullPath("/tmp/rax-hosted.txt"));
        Require(added is PlatformResult<PlatformUnit>.Unavailable(PlatformUnavailableReason.BackendUnavailable), $"A hosted application noted a document: {added}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
