using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Desktop;
using TUnit.Core;

// IRaxConnections on Runic Artifex Desktop: OpenWindowAsync binds the Window scope's service to the Window's own session when
// RaxWindowOpening.AttachBridge attaches its Bridge, the step RaxCsWebUiHost shares. The Desktop transport's keys
// never repeat, so its dispatcher uses them unchanged.
internal sealed class ConnectionsWiringChecks
{
    [Test, NotInParallel(Order = 19)]
    public async Task OpenWindowAsyncBindsTheWindowScopesConnectionsToItsDesktopSession()
    {
        var services = new ServiceCollection();
        services.AddScoped<ConnectionsProbeViewModel>();
        services.AddScoped<Func<IBridgeTransport, WindowContentSession, ConnectionsProbeViewModel, IDisposable>>(
            _ => static (_, _, _) => new NoopAttachment());
        services.AddRaxWindowService();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var factory = new NativeDispatchFactory();
        await using var desktop = await DesktopHost.StartAsync(new DesktopHostOptions { WindowHostFactory = factory, WaitForConnection = false });

        await using var first = await TestWindows.EmbeddedHtml(provider, desktop).OpenWindowAsync<ConnectionsProbeWindow>();
        await using var second = await TestWindows.EmbeddedHtml(provider, desktop).OpenWindowAsync<ConnectionsProbeWindow>();
        var firstConnections = (RaxConnections)first.ViewModel.Connections;
        var secondConnections = (RaxConnections)second.ViewModel.Connections;
        Require(ReferenceEquals(firstConnections, first.Services.GetRequiredService<IRaxConnections>()),
            "The ViewModel did not take the Window scope's IRaxConnections.");
        Require(firstConnections.Session is { } firstSession && secondConnections.Session is { } secondSession
            && !ReferenceEquals(firstSession, secondSession),
            "OpenWindowAsync did not bind each Window's IRaxConnections to its own session.");
        Require(firstConnections.Session!.Dispatcher.Transport is DesktopBridgeTransport and IBridgeUniqueConnectionKeys,
            "The Desktop Window's connections do not follow its Desktop transport.");
        Require(first.ViewModel.Connections.Caller is null, "A Desktop Window reported a caller outside a command.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

sealed class ConnectionsProbeViewModel(IRaxConnections connections) : INotifyPropertyChanged
{
    public IRaxConnections Connections { get; } = connections;
    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

sealed class ConnectionsProbeWindow : RaxWindow<ConnectionsProbeViewModel>;
