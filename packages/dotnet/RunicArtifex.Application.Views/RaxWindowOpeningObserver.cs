using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace RunicArtifex.Application.Views;

/// <summary>
/// Called when a Runic Artifex Desktop, CS-WebUI or <c>RaxWindowTestHost.Create</c> window opens, before its ViewModel is
/// resolved. An MVVM adapter registers it to configure process-wide state with the application's logger factory.
/// </summary>
/// <remarks>
/// Adapters register implementations, for example with <c>TryAddEnumerable</c>; applications do not. The ReactiveUI
/// adapters register one with <c>AddRaxReactiveModelContext()</c>.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IRaxWindowOpeningObserver
{
    /// <summary>Called before the window resolves its ViewModel.</summary>
    /// <param name="loggerFactory">The application's logger factory, if one is registered.</param>
    void OnWindowOpening(ILoggerFactory? loggerFactory);
}

internal static class RaxWindowOpeningObservers
{
    internal static void Notify(IServiceProvider services, ILoggerFactory? loggerFactory)
    {
        foreach (var observer in services.GetServices<IRaxWindowOpeningObserver>())
            observer.OnWindowOpening(loggerFactory);
    }
}
