using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Navigation;

namespace RunicArtifex.Application.Views;

/// <summary>Whether a Window blocks its owner while it is open (<see cref="RaxWindowOptions.Modality"/>).</summary>
/// <remarks>The set may grow in a minor release.</remarks>
public enum RaxWindowModality
{
    /// <summary>The owner stays usable.</summary>
    None = 0,

    /// <summary>
    /// The owner takes no input until the Window closes; the application's other Windows stay usable. It needs
    /// <see cref="RaxWindowOptions.Owner"/>.
    /// </summary>
    Window = 1,
}

/// <summary>
/// The result of a Window opened with <see cref="IRaxWindowService.OpenForResultAsync{TWindow, TParameter, TResult}"/>: the
/// value its ViewModel completed it with (<see cref="IRaxWindowResult{TResult}.CompleteAsync"/>), or none when the Window
/// closed without one. The default value is none.
/// </summary>
/// <typeparam name="TResult">The result's type.</typeparam>
public readonly struct RaxWindowResult<TResult> : IEquatable<RaxWindowResult<TResult>>
{
    private readonly TResult _value;

    /// <summary>A completed result.</summary>
    /// <param name="value">The value.</param>
    public RaxWindowResult(TResult value)
    {
        _value = value;
        HasValue = true;
    }

    /// <summary>
    /// Whether the Window completed with a value. <see langword="false"/> when it closed without one: the user closed it,
    /// or the application did.
    /// </summary>
    public bool HasValue { get; }

    /// <summary>The value the Window completed with.</summary>
    /// <exception cref="InvalidOperationException">The Window closed without a result (<see cref="HasValue"/> is <see langword="false"/>).</exception>
    public TResult Value => HasValue ? _value : throw new InvalidOperationException("The Window closed without a result.");

    /// <summary>Gets the value, if the Window completed with one.</summary>
    /// <param name="value">The value, or the default of <typeparamref name="TResult"/>.</param>
    /// <returns><see langword="true"/> when the Window completed with a value.</returns>
    public bool TryGetValue([MaybeNullWhen(false)] out TResult value)
    {
        value = _value;
        return HasValue;
    }

    /// <summary>The value, or <paramref name="fallback"/> when the Window closed without one.</summary>
    /// <param name="fallback">The value without a result.</param>
    public TResult GetValueOrDefault(TResult fallback) => HasValue ? _value : fallback;

    /// <inheritdoc />
    public bool Equals(RaxWindowResult<TResult> other) =>
        HasValue == other.HasValue && (!HasValue || EqualityComparer<TResult>.Default.Equals(_value, other._value));

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is RaxWindowResult<TResult> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HasValue ? HashCode.Combine(true, _value) : 0;

    /// <summary>Whether two results are equal.</summary>
    public static bool operator ==(RaxWindowResult<TResult> left, RaxWindowResult<TResult> right) => left.Equals(right);

    /// <summary>Whether two results differ.</summary>
    public static bool operator !=(RaxWindowResult<TResult> left, RaxWindowResult<TResult> right) => !left.Equals(right);

    /// <inheritdoc />
    public override string ToString() => HasValue ? $"Result({_value})" : "None";
}

/// <summary>
/// Completes the Window that the scope belongs to with a result, for a Window opened with
/// <see cref="IRaxWindowService.OpenForResultAsync{TWindow, TParameter, TResult}"/>. Take it in the constructor of the
/// Window's ViewModel:
/// <code>
/// public sealed partial class ChooseAccountViewModel(IRaxWindowResult&lt;Account&gt; result) : ObservableObject
/// {
///     [RelayCommand]
///     private async Task ChooseAsync(Account account) =&gt; await result.CompleteAsync(account);
/// }
/// </code>
/// </summary>
/// <remarks>
/// <see cref="RaxWindowServiceCollectionExtensions.AddRaxWindowService"/> registers it per scope. A test that builds
/// such a ViewModel by hand passes its own implementation, or uses <c>RaxWindowTestHost.CreateWindow</c>.
/// </remarks>
/// <typeparam name="TResult">The result's type, as the open named it.</typeparam>
public interface IRaxWindowResult<in TResult>
{
    /// <summary>
    /// Completes the Window with <paramref name="result"/> and starts closing it without asking its close guard, as
    /// <see cref="IRaxWindow.CloseAsync"/> does: the application has decided.
    /// </summary>
    /// <remarks>
    /// It returns once the result is set; the opener receives it when the Window has closed. The close lets accepted
    /// operations, such as the command that called this method, finish for up to 5 seconds, so that command completes
    /// normally; operations still running then are cancelled.
    /// </remarks>
    /// <param name="result">The result the opener receives.</param>
    /// <param name="cancellationToken">Cancels the request before the result is set.</param>
    /// <returns>
    /// <see langword="true"/> when this call set the result; <see langword="false"/> when the Window already completed or
    /// closed, and the result is dropped.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The Window was not opened for a result of this type, or the service was resolved outside a Window's scope.
    /// </exception>
    ValueTask<bool> CompleteAsync(TResult result, CancellationToken cancellationToken = default);
}

/// <summary>What happened to a Window in <see cref="IRaxWindowService.WindowsChanged"/>.</summary>
/// <remarks>
/// An open set: a minor release may add kinds of change, such as a Window whose owner changed. A handler that switches
/// over it ignores a value it does not know, with a default arm.
/// </remarks>
public enum RaxWindowsChange
{
    /// <summary>The Window opened and joined <see cref="IRaxWindowService.Windows"/>.</summary>
    Opened,

    /// <summary>The Window's close started and it left <see cref="IRaxWindowService.Windows"/>.</summary>
    Closed,
}

/// <summary>A Window that opened or closed, for <see cref="IRaxWindowService.WindowsChanged"/>.</summary>
/// <param name="window">The Window.</param>
/// <param name="change">What happened to it.</param>
/// <param name="windows">The open Windows after this change.</param>
public sealed class RaxWindowsChangedEventArgs(IRaxWindow window, RaxWindowsChange change, IReadOnlyList<IRaxWindow> windows) : EventArgs
{
    /// <summary>The Window that changed.</summary>
    public IRaxWindow Window { get; } = window ?? throw new ArgumentNullException(nameof(window));

    /// <summary>
    /// What happened to <see cref="Window"/>: <see cref="RaxWindowsChange.Opened"/>, or <see cref="RaxWindowsChange.Closed"/>
    /// when its close started. An open set (<see cref="RaxWindowsChange"/>).
    /// </summary>
    public RaxWindowsChange Change { get; } = change;

    /// <summary>The open Windows right after this change, in the order they opened. Each event has its own list.</summary>
    public IReadOnlyList<IRaxWindow> Windows { get; } = windows ?? throw new ArgumentNullException(nameof(windows));

    // The change's place in the service's order, so ObserveWindows skips changes its first list already has.
    internal long Sequence { get; init; }
}

/// <summary>Observes <see cref="IRaxWindowService.Windows"/> without System.Reactive.</summary>
public static class RaxWindowServiceExtensions
{
    /// <summary>
    /// The open Windows now and after every change: a plain <see cref="IObservable{T}"/> over
    /// <see cref="IRaxWindowService.WindowsChanged"/> that ReactiveUI composes and CommunityToolkit can subscribe to.
    /// </summary>
    /// <remarks>
    /// A subscription receives the list at once, on the subscribing thread, then the list after each change, one at a
    /// time and in order, on a thread-pool thread. Each list is its own. A ViewModel posts what it does with them to
    /// its own model context, or uses the overload that takes it. Dispose the subscription to stop.
    /// </remarks>
    public static IObservable<IReadOnlyList<IRaxWindow>> ObserveWindows(this IRaxWindowService windows)
    {
        ArgumentNullException.ThrowIfNull(windows);
        return new WindowsObservable(windows, null);
    }

    /// <summary>
    /// The open Windows now and after every change, as <see cref="ObserveWindows(IRaxWindowService)"/>, delivered in
    /// turns of <paramref name="context"/>, such as the model context of the ViewModel that subscribes.
    /// </summary>
    /// <remarks>
    /// <code>
    /// _windowList = windows.ObserveWindows(context).Subscribe(list =&gt; OpenCount = list.Count);
    /// </code>
    /// Every list, the first one included, is posted with <see cref="IRaxModelContext.TryPost"/>, in order; lists
    /// that arrive after the context closed are dropped.
    /// </remarks>
    public static IObservable<IReadOnlyList<IRaxWindow>> ObserveWindows(this IRaxWindowService windows, IRaxModelContext context)
    {
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(context);
        return new WindowsObservable(windows, context);
    }

    private sealed class WindowsObservable(IRaxWindowService windows, IRaxModelContext? context) : IObservable<IReadOnlyList<IRaxWindow>>
    {
        public IDisposable Subscribe(IObserver<IReadOnlyList<IRaxWindow>> observer)
        {
            ArgumentNullException.ThrowIfNull(observer);
            var gate = new Lock();
            var seen = long.MinValue;
            var stopped = false;
            void Deliver(IReadOnlyList<IRaxWindow> list)
            {
                if (context is null) observer.OnNext(list);
                else context.TryPost(() => { if (!Volatile.Read(ref stopped)) observer.OnNext(list); });
            }
            void OnChanged(object? sender, RaxWindowsChangedEventArgs args)
            {
                lock (gate)
                {
                    // A change the first list already has, from the service's own order.
                    if (args.Sequence != 0 && args.Sequence <= seen) return;
                    Deliver(args.Windows);
                }
            }
            lock (gate)
            {
                IReadOnlyList<IRaxWindow> first;
                if (windows is RaxWindowService service)
                    (first, seen) = service.Subscribe(OnChanged);
                else
                {
                    windows.WindowsChanged += OnChanged;
                    first = windows.Windows;
                }
                Deliver(first);
            }
            return new Subscription(() =>
            {
                Volatile.Write(ref stopped, true);
                windows.WindowsChanged -= OnChanged;
            });
        }
    }

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        private Action? _unsubscribe = unsubscribe;

        public void Dispose() => Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }
}

// What one open hands to the Window's scope besides the options: its parameter, its key and its result.
internal sealed class RaxWindowOpenRequest(object? parameter, object? key, RaxWindowResultSlot? result)
{
    public object? Parameter { get; } = parameter;
    public object? Key { get; } = key;
    public RaxWindowResultSlot? Result { get; } = result;

    internal static RaxWindowOpenRequest Plain { get; } = new(null, null, null);
}

// The result of an OpenForResultAsync: one per open, bound to the Window's scope.
internal sealed class RaxWindowResultSlot(Type resultType)
{
    private readonly TaskCompletionSource<object?> _value = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IRaxWindow? _window;

    internal Type ResultType { get; } = resultType;

    internal void Bind(IRaxWindow window) => Volatile.Write(ref _window, window);

    internal bool TryComplete(object? value) => _value.TrySetResult(value);

    // The Window closed: a result not set by now is none.
    internal void Closed() => _value.TrySetCanceled();

    internal RaxWindowResult<TResult> Read<TResult>() =>
        _value.Task.IsCompletedSuccessfully ? new RaxWindowResult<TResult>((TResult)_value.Task.Result!) : default;

    internal IRaxWindow? Window => Volatile.Read(ref _window);
}

// IRaxWindowResult<T> of a scope: the slot of the open that created it, if any.
internal sealed class RaxWindowResultHolder
{
    private RaxWindowResultSlot? _slot;

    internal void Set(RaxWindowResultSlot slot)
    {
        if (Interlocked.CompareExchange(ref _slot, slot, null) is not null)
            throw new InvalidOperationException("The Window's scope already has a result.");
    }

    internal RaxWindowResultSlot? Slot => Volatile.Read(ref _slot);
}

internal sealed class ScopedWindowResult<TResult>(RaxWindowResultHolder holder) : IRaxWindowResult<TResult>
{
    // Accepted operations of the completed Window, such as the command that completed it, finish within this before the
    // Window closes anyway.
    internal static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);

    public ValueTask<bool> CompleteAsync(TResult result, CancellationToken cancellationToken = default)
    {
        var slot = holder.Slot ?? throw new InvalidOperationException(
            $"IRaxWindowResult<{typeof(TResult).Name}> was resolved in a scope whose Window was not opened for a result. Open it " +
            $"with IRaxWindowService.OpenForResultAsync<TWindow, {typeof(TResult).Name}>(), and resolve it in that Window's scope.");
        if (!slot.ResultType.IsAssignableFrom(typeof(TResult)) && !(result is not null && slot.ResultType.IsInstanceOfType(result)))
            throw new InvalidOperationException(
                $"The Window was opened for a {slot.ResultType.Name} result, not a {typeof(TResult).Name}.");
        cancellationToken.ThrowIfCancellationRequested();
        if (!slot.TryComplete(result)) return ValueTask.FromResult(false);
        // Not awaited: the command that completes the Window is one of the operations its close waits for. A Window that
        // has not opened yet, completed from its ViewModel's constructor, closes once it opened.
        slot.Window?.CloseWhenOpen(CloseTimeout);
        return ValueTask.FromResult(true);
    }
}

internal static class RaxWindowResultRegistration
{
    internal static void Add(IServiceCollection services)
    {
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddScoped(
            services, static _ => new RaxWindowResultHolder());
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddScoped(
            services, typeof(IRaxWindowResult<>), typeof(ScopedWindowResult<>));
    }
}
