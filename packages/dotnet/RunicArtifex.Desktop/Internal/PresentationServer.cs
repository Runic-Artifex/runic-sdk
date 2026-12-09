using System.Diagnostics.CodeAnalysis;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Desktop.Internal.NativeServer;

namespace RunicArtifex.Desktop.Internal;

// The listener under a PresentationHostCore: it binds one address, hands every request to the host core's dispatch and
// owns the services the surfaces' scopes come from. RunicArtifex.Desktop carries no server of its own and no ASP.NET Core
// reference (X2): the application references one server package. RunicArtifex.Desktop.NativeServer sets the
// RunicArtifex.Desktop.NativeServer runtime switch; RunicArtifex.Desktop.Kestrel is ASP.NET Core Kestrel, found by name so that
// RunicArtifex.Desktop does not reference it. The switch is a trimming feature switch, so a trimmed or NativeAOT application
// keeps one server. Requests reach the host core as a PresentationExchange, so nothing above this seam depends on
// either server's types.
internal interface IPresentationServer : IAsyncDisposable
{
    IServiceProvider Services { get; }

    // Binds the listener and starts dispatching. Returns the bound port. With admission, each accepted connection is
    // served only when admission admits its peer, asked before anything is read from it; a refused one is closed
    // without a response (host-protocol.md, Elevated-peer admission).
    Task<int> StartAsync(IPAddress address, int port, Func<PresentationExchange, Task> dispatch, LoopbackPeerAdmission? admission,
        CancellationToken cancellationToken);
}

// Implemented by a server assembly that RunicArtifex.Desktop loads by name.
internal abstract class PresentationServerFactory
{
    internal abstract IPresentationServer Create(Action<IServiceCollection>? configureServices);
}

internal static class PresentationServers
{
    internal const string KestrelFactoryType = "RunicArtifex.Desktop.Kestrel.KestrelPresentationServerFactory, RunicArtifex.Desktop.Kestrel";

    [FeatureSwitchDefinition("RunicArtifex.Desktop.NativeServer")]
    internal static bool UseNativeServer =>
        AppContext.TryGetSwitch("RunicArtifex.Desktop.NativeServer", out var enabled) && enabled;

    // RaxDesktopServer=None declares an executable that opens no Runic Artifex Desktop window: its build turns this switch off,
    // so a trimmed or NativeAOT application keeps neither server, also when it references a server package (sdk#1109).
    [FeatureSwitchDefinition("RunicArtifex.Desktop.PresentationServer")]
    internal static bool HasServer =>
        !AppContext.TryGetSwitch("RunicArtifex.Desktop.PresentationServer", out var enabled) || enabled;

    internal static IPresentationServer Create(Action<IServiceCollection>? configureServices)
    {
        if (!HasServer)
            throw Unavailable("Runic Artifex Desktop has no presentation server: the application sets RaxDesktopServer to None, " +
                "which declares that it opens no Runic Artifex Desktop window. Set it to Native or Kestrel, or remove it (docs/migration-1.0.md).");
        var server = UseNativeServer
            ? new NativePresentationServer(configureServices)
            : CreateKestrel(configureServices);
        return Decorator is { } decorate ? decorate(server) : server;
    }

    // Tests only: wraps each server created while it is set. RunicArtifex.Desktop.Tests uses it to keep requests from outside a
    // test, such as a development tool probing each new loopback listener, from a presentation whose progress it asserts.
    internal static Func<IPresentationServer, IPresentationServer>? Decorator { get; set; }

    // The factory's implicit constructor is public (its class is internal).
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor, "RunicArtifex.Desktop.Kestrel.KestrelPresentationServerFactory", "RunicArtifex.Desktop.Kestrel")]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The factory's constructor is kept by the DynamicDependency above.")]
    [UnconditionalSuppressMessage("Trimming", "IL2072", Justification = "The factory's constructor is kept by the DynamicDependency above.")]
    // An application without RunicArtifex.Desktop.Kestrel (RaxDesktopServer=None) has no assembly to resolve; the lookup then
    // reports presentation-server-unavailable.
    [UnconditionalSuppressMessage("Trimming", "IL2035", Justification = "RunicArtifex.Desktop.Kestrel is optional.")]
    private static IPresentationServer CreateKestrel(Action<IServiceCollection>? configureServices)
    {
        Type? type;
        try
        {
            type = Type.GetType(KestrelFactoryType, throwOnError: false);
        }
        catch (Exception exception) when (exception is FileLoadException or BadImageFormatException)
        {
            type = null;
        }
        if (type is null || Activator.CreateInstance(type) is not PresentationServerFactory factory)
        {
            throw Unavailable(
                "Runic Artifex Desktop has no presentation server. Reference the RunicArtifex.Desktop.Kestrel package (ASP.NET Core Kestrel) " +
                "or the RunicArtifex.Desktop.NativeServer package in the application (docs/migration-1.0.md).");
        }
        return factory.Create(configureServices);
    }

    private static DesktopException Unavailable(string message) =>
        new(DesktopErrorCategory.Unavailable, "presentation-server-unavailable", message, retryable: false);
}
