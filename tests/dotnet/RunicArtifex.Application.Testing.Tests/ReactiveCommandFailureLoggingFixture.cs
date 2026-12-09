using ReactiveUI;
using ReactiveUI.Primitives;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.ReactiveUI;
using RunicArtifex.Navigation;

namespace RunicArtifex.Application.Testing.Tests;

/// <summary>Bridged ReactiveUI commands without a ThrownExceptions subscription (W250-042).</summary>
public sealed class CommandLoggingViewModel : ReactiveObject
{
    private int _failures;

    public CommandLoggingViewModel(IRaxModelContext modelContext)
    {
        var scheduler = ReactiveSchedulers.For(modelContext);
        FailCommand = ReactiveCommand.CreateFromTask<RxVoid, RxVoid>(async _ =>
        {
            await Task.Yield();
            throw new InvalidOperationException($"fail {Interlocked.Increment(ref _failures)}");
        }, scheduler);
        DeclinedCommand = ReactiveCommand.CreateFromTask<RxVoid, RxVoid>(async _ =>
        {
            await Task.Yield();
            throw new RaxFailureException(new NoteTitleRequired());
        }, scheduler);
    }

    public ReactiveCommand<RxVoid, RxVoid> FailCommand { get; }

    [RaxFailure(typeof(NoteSaveFailure))]
    public ReactiveCommand<RxVoid, RxVoid> DeclinedCommand { get; }
}

public sealed partial class CommandLoggingWindow : RaxWindow<CommandLoggingViewModel>;
