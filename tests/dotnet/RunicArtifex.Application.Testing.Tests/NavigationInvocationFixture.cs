using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RunicArtifex.Application.Views;
using RunicArtifex.Navigation;

namespace RunicArtifex.Application.Testing.Tests;

// A CommunityToolkit shell whose synchronous Back command starts a navigation it does not await. The departing page's
// guard asks the page through the shell's ViewQuestion; the page answers yes, the fallback no.
public sealed partial class SyncBackShellViewModel : ObservableObject, IAsyncDisposable
{
    private readonly RaxNavigator _navigator;

    public SyncBackShellViewModel(IRaxModelContext context)
    {
        _navigator = new RaxNavigator(new RaxNavigatorOptions { ModelContext = context });
        Main = _navigator.CreateRegion<object>(this, NavigationTarget.Borrow<object>(Home));
    }

    internal object Home { get; } = new();
    internal NavigationRegion<object> Main { get; }

    public ViewQuestion<string, bool> ConfirmLeave { get; } = new((_, _) => ValueTask.FromResult(false));

    // Deliberately not awaited: the pattern under test is a synchronous command that starts a navigation and returns.
#pragma warning disable CA2012
    [RelayCommand]
    private void Back() => _ = Main.BackAsync();
#pragma warning restore CA2012

    public ValueTask DisposeAsync() => _navigator.DisposeAsync();
}

// A page that asks before it leaves.
public sealed class SyncBackGuardedPage(SyncBackShellViewModel shell) : INavigationDepartureGuard
{
    // The answers the guard got, in order.
    public System.Collections.Concurrent.ConcurrentQueue<bool> Answers { get; } = new();

    public async ValueTask<bool> CanDepartAsync(NavigationDeparture departure, CancellationToken cancellationToken)
    {
        var answer = await shell.ConfirmLeave.AskAsync("Leave the page?", cancellationToken);
        Answers.Enqueue(answer);
        return answer;
    }
}

public sealed partial class SyncBackShellWindow : RaxWindow<SyncBackShellViewModel>;
