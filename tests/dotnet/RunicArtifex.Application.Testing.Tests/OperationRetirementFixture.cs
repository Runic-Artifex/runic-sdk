using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ReactiveUI;
using ReactiveUI.Primitives;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.ReactiveUI;
using RunicArtifex.Navigation;

namespace RunicArtifex.Application.Testing.Tests;

// #284 (#61): navigation pages whose operations declare what happens when the page's entry retires.
public sealed partial class RetireShellWindow : RaxWindow<RetireShellViewModel>;

public sealed partial class RetireCoverView : RaxView<RetireCoverViewModel>;

public sealed partial class RetireReactivePageView : RaxView<RetireReactivePageViewModel>;

public sealed partial class RetireDetailView : RaxView<RetireDetailViewModel>;

public sealed partial class RetireToolkitPageView : RaxView<RetireToolkitPageViewModel>;

public sealed partial class RetireLatePageView : RaxView<RetireLatePageViewModel>;

public sealed partial class RetireLingerReactivePageView : RaxView<RetireLingerReactivePageViewModel>;

public sealed partial class RetireLingerToolkitPageView : RaxView<RetireLingerToolkitPageViewModel>;

/// <summary>Content of the retirement shell's region.</summary>
public interface IRetirePage : INotifyPropertyChanged
{
    /// <summary>The page title.</summary>
    string Title { get; }
}

public sealed class RetireShellViewModel : INotifyPropertyChanged
{
    public RetireShellViewModel(RaxNavigator navigator) =>
        Main = navigator.CreateRegion<IRetirePage>(this, NavigationTarget.Borrow<IRetirePage>(new RetireCoverViewModel("home")));

    /// <summary>The page; the navigator changes it.</summary>
    public NavigationRegion<IRetirePage> Main { get; }

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

public sealed class RetireCoverViewModel(string title) : IRetirePage
{
    public string Title { get; } = title;

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

// One operation's work: it runs until the test releases it or its token is cancelled.
public sealed class RetireWork(string name)
{
    private int _ended;

    public string Name { get; } = name;
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Cancelled { get; private set; }
    public bool Ended => Volatile.Read(ref _ended) == 1;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        Started.TrySetResult();
        try { await Release.Task.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            Cancelled = true;
            throw;
        }
        finally { Volatile.Write(ref _ended, 1); }
    }
}

// Records which of its works were still running when the navigator disposed it.
public abstract class RetirePageRecord
{
    private int _disposed;

    internal abstract IEnumerable<RetireWork> Works { get; }
    internal int Disposed => Volatile.Read(ref _disposed);
    internal IReadOnlyList<string> RunningAtDispose { get; private set; } = [];

    protected void RecordDisposal()
    {
        RunningAtDispose = [.. Works.Where(work => work.Started.Task.IsCompleted && !work.Ended).Select(work => work.Name)];
        Interlocked.Increment(ref _disposed);
    }
}

// ReactiveUI (ReactiveUI.Primitives flavor): the policy on each command property, and a presented child whose
// operation drains with the page.
public sealed class RetireReactivePageViewModel : ReactiveObject, IRetirePage, IDisposable
{
    private readonly RetirePageState _state = new();

    public RetireReactivePageViewModel(NavigationEntryContext entry, IRaxModelContext context)
    {
        Entry = entry;
        var scheduler = ReactiveSchedulers.For(context);
        KeepCommand = ReactiveCommand.CreateFromTask(token => _state.Keep.RunAsync(token), outputScheduler: scheduler);
        CancelCommand = ReactiveCommand.CreateFromTask(token => _state.Cancel.RunAsync(token), outputScheduler: scheduler);
        DrainCommand = ReactiveCommand.CreateFromTask(token => _state.Drain.RunAsync(token), outputScheduler: scheduler);
        Detail = new RetireDetailViewModel(scheduler);
    }

    public string Title => "reactive";

    internal NavigationEntryContext Entry { get; }

    internal RetirePageState State => _state;

    public RetireDetailViewModel Detail { get; }

    public ReactiveCommand<RxVoid, RxVoid> KeepCommand { get; }

    [RaxOperationRetirement(RaxOperationRetirement.Cancel)]
    public ReactiveCommand<RxVoid, RxVoid> CancelCommand { get; }

    [RaxOperationRetirement(RaxOperationRetirement.Drain)]
    public ReactiveCommand<RxVoid, RxVoid> DrainCommand { get; }

    public void Dispose() => _state.Dispose(Detail.Sync);

    internal sealed class RetirePageState : RetirePageRecord
    {
        private RetireWork? _detail;

        public RetireWork Keep { get; } = new("Keep");
        public RetireWork Cancel { get; } = new("Cancel");
        public RetireWork Drain { get; } = new("Drain");

        internal override IEnumerable<RetireWork> Works => _detail is null ? [Keep, Cancel, Drain] : [Keep, Cancel, Drain, _detail];

        public void Dispose(RetireWork detail)
        {
            _detail = detail;
            RecordDisposal();
        }
    }
}

// I-188: Cancel operations whose work notices the cancellation only once the test releases it, so ReactiveUI reports
// their end on ThrownExceptions after the page's Bridge detached. The ViewModel does not subscribe to ThrownExceptions.
public sealed class RetireLatePageViewModel : ReactiveObject, IRetirePage, IDisposable
{
    private int _disposed;

    public RetireLatePageViewModel(IRaxModelContext context)
    {
        var scheduler = ReactiveSchedulers.For(context);
        UploadCommand = ReactiveCommand.CreateFromTask(token => RunLateAsync(failure: null, token), outputScheduler: scheduler);
        ExportCommand = ReactiveCommand.CreateFromTask(token => RunLateAsync(Failure, token), outputScheduler: scheduler);
    }

    public string Title => "late";

    internal TaskCompletionSource UploadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource ExportStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal InvalidOperationException Failure { get; } = new("disk full");
    internal int Disposed => Volatile.Read(ref _disposed);

    // Ends cancelled once released.
    [RaxOperationRetirement(RaxOperationRetirement.Cancel)]
    public ReactiveCommand<RxVoid, RxVoid> UploadCommand { get; }

    // Fails with Failure once released, after its call was cancelled: no caller receives it.
    [RaxOperationRetirement(RaxOperationRetirement.Cancel)]
    public ReactiveCommand<RxVoid, RxVoid> ExportCommand { get; }

    public void Dispose() => Interlocked.Increment(ref _disposed);

    private async Task RunLateAsync(Exception? failure, CancellationToken cancellationToken)
    {
        (failure is null ? UploadStarted : ExportStarted).TrySetResult();
        await Release.Task.ConfigureAwait(false);
        if (failure is not null) throw failure;
        cancellationToken.ThrowIfCancellationRequested();
    }
}

// I-192: a service of the page's entry scope, which the navigator disposes with the page.
public sealed class RetireScopedClient : IDisposable
{
    private int _disposed;

    internal bool IsDisposed => Volatile.Read(ref _disposed) == 1;

    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}

// I-192: work that keeps running after its cancellation until the test releases it, then uses the scoped client.
public sealed class RetireLingerWork(RetireScopedClient client)
{
    private int _clientDisposedAtEnd = -1;

    internal RetireScopedClient Client { get; } = client;
    internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    // Whether the client was disposed when the work used it at its end; null before.
    internal bool? ClientDisposedAtEnd => Volatile.Read(ref _clientDisposedAtEnd) is var value and >= 0 ? value == 1 : null;

    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        Started.TrySetResult();
        try { await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            Cancelled.TrySetResult();
            await Release.Task.ConfigureAwait(false);
            Volatile.Write(ref _clientDisposedAtEnd, Client.IsDisposed ? 1 : 0);
            throw;
        }
    }
}

public sealed class RetireLingerReactivePageViewModel : ReactiveObject, IRetirePage
{
    public RetireLingerReactivePageViewModel(RetireScopedClient client, IRaxModelContext context)
    {
        Work = new RetireLingerWork(client);
        UploadCommand = ReactiveCommand.CreateFromTask(token => Work.RunAsync(token), outputScheduler: ReactiveSchedulers.For(context));
    }

    public string Title => "linger";

    internal RetireLingerWork Work { get; }

    [RaxOperationRetirement(RaxOperationRetirement.Cancel)]
    public ReactiveCommand<RxVoid, RxVoid> UploadCommand { get; }
}

public sealed partial class RetireLingerToolkitPageViewModel(RetireScopedClient client) : ObservableObject, IRetirePage
{
    public string Title => "linger";

    internal RetireLingerWork Work { get; } = new(client);

    [RelayCommand]
    [property: RaxOperationRetirement(RaxOperationRetirement.Cancel)]
    private Task UploadAsync(CancellationToken cancellationToken) => Work.RunAsync(cancellationToken);
}

// Presented by RetireReactivePageViewModel.Detail; its operation starts on its own route.
public sealed class RetireDetailViewModel : ReactiveObject
{
    public RetireDetailViewModel(ReactiveUI.Primitives.Concurrency.ISequencer scheduler) =>
        SyncCommand = ReactiveCommand.CreateFromTask(token => Sync.RunAsync(token), outputScheduler: scheduler);

    internal RetireWork Sync { get; } = new("Detail");

    [RaxOperationRetirement(RaxOperationRetirement.Drain)]
    public ReactiveCommand<RxVoid, RxVoid> SyncCommand { get; }
}

// CommunityToolkit: the class declares Cancel; [property:] forwarding overrides it per command.
[RaxOperationRetirement(RaxOperationRetirement.Cancel)]
public sealed partial class RetireToolkitPageViewModel : ObservableObject, IRetirePage, IDisposable
{
    private readonly ToolkitState _state = new();

    public string Title => "toolkit";

    internal ToolkitState State => _state;

    [RelayCommand]
    private Task UploadAsync(CancellationToken cancellationToken) => _state.Upload.RunAsync(cancellationToken);

    [RelayCommand]
    [property: RaxOperationRetirement(RaxOperationRetirement.Drain)]
    private Task ExportAsync(CancellationToken cancellationToken) => _state.Export.RunAsync(cancellationToken);

    [RelayCommand]
    [property: RaxOperationRetirement(RaxOperationRetirement.Keep)]
    private Task RefreshAsync(CancellationToken cancellationToken) => _state.Refresh.RunAsync(cancellationToken);

    public void Dispose() => _state.Dispose();

    internal sealed class ToolkitState : RetirePageRecord
    {
        public RetireWork Upload { get; } = new("Upload");
        public RetireWork Export { get; } = new("Export");
        public RetireWork Refresh { get; } = new("Refresh");

        internal override IEnumerable<RetireWork> Works => [Upload, Export, Refresh];

        public void Dispose() => RecordDisposal();
    }
}

internal sealed class RetireViewLocator : IRaxViewLocator
{
    public TView Locate<TView, TViewModel>() where TView : class, IRaxView where TViewModel : class =>
        typeof(TView) == typeof(RetireCoverView) ? (TView)(object)new RetireCoverView()
        : typeof(TView) == typeof(RetireReactivePageView) ? (TView)(object)new RetireReactivePageView()
        : typeof(TView) == typeof(RetireDetailView) ? (TView)(object)new RetireDetailView()
        : typeof(TView) == typeof(RetireToolkitPageView) ? (TView)(object)new RetireToolkitPageView()
        : typeof(TView) == typeof(RetireLatePageView) ? (TView)(object)new RetireLatePageView()
        : typeof(TView) == typeof(RetireLingerReactivePageView) ? (TView)(object)new RetireLingerReactivePageView()
        : typeof(TView) == typeof(RetireLingerToolkitPageView) ? (TView)(object)new RetireLingerToolkitPageView()
        : throw new InvalidOperationException($"Unexpected View {typeof(TView).Name}.");
}
