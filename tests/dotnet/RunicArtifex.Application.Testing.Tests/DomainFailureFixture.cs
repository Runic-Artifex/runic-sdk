using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ReactiveUI;
using ReactiveUI.Primitives;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.ReactiveUI;
using System.Windows.Input;
using RunicArtifex.Navigation;

namespace RunicArtifex.Application.Testing.Tests;

// W130-029 failure shapes: a [RaxUnion], an enum and a DTO.
[RaxUnion(typeof(NoteTitleRequired), typeof(NoteTitleTaken))]
public abstract record NoteSaveFailure;
[RaxUnionCase("titleRequired")]
public sealed record NoteTitleRequired : NoteSaveFailure;
[RaxUnionCase("titleTaken")]
public sealed record NoteTitleTaken(string ExistingTitle) : NoteSaveFailure;
public enum NotePublishBlock { Locked, Archived }
public sealed record NoteQuotaExceeded(int Limit, int Requested);

/// <summary>
/// Declared failures on every CommunityToolkit and plain command shape: a sync
/// RelayCommand and an AsyncRelayCommand declared on their [RelayCommand]
/// methods, and a plain ICommand declared on its property.
/// </summary>
public sealed partial class FailureToolkitViewModel : ObservableObject
{
    [ObservableProperty]
    private string _title = "";

    public FailureToolkitViewModel() => ReserveCommand = new ReserveNotes(this);

    /// <summary>Saves the note; a missing or existing title is a declared failure.</summary>
    [RelayCommand, RaxFailure(typeof(NoteSaveFailure))]
    private void Save()
    {
        if (Title.Length == 0) throw new RaxFailureException(new NoteTitleRequired());
        if (Title == "taken") throw new RaxFailureException(new NoteTitleTaken("Todo"));
        Title = "saved";
    }

    [RelayCommand, RaxFailure(typeof(NotePublishBlock))]
    private async Task PublishAsync(CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();
        if (Title == "archived") throw new RaxFailureException(NotePublishBlock.Archived);
        Title = "published";
    }

    [RelayCommand]
    private Task DiscardAsync()
    {
        Title = "";
        return Task.CompletedTask;
    }

    [RaxFailure(typeof(NoteQuotaExceeded)), RaxCommandInput(typeof(int))]
    public ICommand ReserveCommand { get; }

    private sealed class ReserveNotes(FailureToolkitViewModel owner) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter)
        {
            var count = (int)parameter!;
            if (count > 3) throw new RaxFailureException(new NoteQuotaExceeded(3, count));
            owner.Title = $"reserved {count}";
        }
    }
}

// No ThrownExceptions subscription: the generated Bridge observes the declared failures there, so they never reach
// ReactiveUI's default handler (W250-042).
/// <summary>A ReactiveUI command that declares its failure on the property.</summary>
public sealed class FailureReactiveViewModel : ReactiveObject
{
    private string _title = "";

    public FailureReactiveViewModel(IRaxModelContext modelContext)
    {
        ArgumentNullException.ThrowIfNull(modelContext);
        var scheduler = ReactiveSchedulers.For(modelContext);
        SaveCommand = ReactiveCommand.CreateFromTask<RxVoid, int>(async _ =>
        {
            await Task.Yield();
            if (Title.Length == 0) throw new RaxFailureException(new NoteTitleRequired());
            return Title.Length;
        }, scheduler);
        // A stream that publishes two values, then fails as declared.
        ImportCommand = ReactiveCommand.CreateFromObservable<RxVoid, int>(_ => new FailingSequence(), scheduler);
    }

    public string Title
    {
        get => _title;
        set => this.RaiseAndSetIfChanged(ref _title, value);
    }

    [RaxFailure(typeof(NoteSaveFailure))]
    public ReactiveCommand<RxVoid, int> SaveCommand { get; }

    [RaxFailure(typeof(NoteSaveFailure)), RaxCommandResult(RaxCommandResultCardinality.Stream)]
    public ReactiveCommand<RxVoid, int> ImportCommand { get; }

    private sealed class FailingSequence : IObservable<int>
    {
        public IDisposable Subscribe(IObserver<int> observer)
        {
            observer.OnNext(1);
            observer.OnNext(2);
            observer.OnError(new RaxFailureException(new NoteTitleTaken("Todo")));
            return new Unsubscribed();
        }

        private sealed class Unsubscribed : IDisposable
        {
            public void Dispose() { }
        }
    }
}

public sealed partial class FailureToolkitWindow : RaxWindow<FailureToolkitViewModel>;
public sealed partial class FailureReactiveWindow : RaxWindow<FailureReactiveViewModel>;
