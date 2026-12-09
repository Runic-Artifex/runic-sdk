using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Menus;
using RunicArtifex.Desktop;

namespace RunicArtifex.Application.Views.Desktop;

// The native owner of a DesktopBridgeWindow of any ViewModel type; null while it has no presentation, as in
// serve-only mode.
internal interface IDesktopNativeOwnerSource
{
    DesktopNativeOwner? NativeOwnerOrNull { get; }

    DesktopSurface Surface { get; }

    // The presentation, also after it closed; null before it opens and while serving without one.
    DesktopWindow? WindowOrNull { get; }
}

/// <summary>Owns one Desktop surface, presentation, ViewModel scope, and Views session.</summary>
public sealed class DesktopBridgeWindow<TViewModel> : IBridgeWindow, IDesktopNativeOwnerSource where TViewModel : class
{
    private readonly object _closeGate = new();
    private readonly AsyncServiceScope _scope;
    private readonly DesktopSurface _surface;
    private readonly DesktopBridgeTransport _transport;

    // The window's Views transport, for tests of its dispatcher.
    internal DesktopBridgeTransport Transport => _transport;
    private readonly WindowContentSession _content;
    private readonly IDisposable _connectionBinding;
    private IDisposable? _attachment;
    private DesktopWindow? _presentation;
    private DesktopNativeOwner? _nativeOwner;
    private DesktopWindowPlatformServices? _platformServices;
    private Task? _served;
    private Task<RaxWindowCloseResult>? _close;
    private readonly TaskCompletionSource _closeStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    // RaxCloseDrain (sdk#900): ends the visible phase of a drain early, and completes when it ended.
    private CancellationTokenSource? _endDrain;
    private readonly TaskCompletionSource _visibleEnded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _completion;
    private bool _finalized;
    // Drops reach the root ViewModel one after another; closing cancels them.
    private readonly CancellationTokenSource _dropStop = new();
    private Task _drops = Task.CompletedTask;
    private MenuCommandBinding? _menu;

    internal DesktopBridgeWindow(AsyncServiceScope scope, DesktopSurface surface, DesktopBridgeTransport transport,
        WindowContentSession content, IDisposable connectionBinding, TViewModel viewModel)
    {
        _scope = scope;
        _surface = surface;
        _transport = transport;
        _content = content;
        _connectionBinding = connectionBinding;
        ViewModel = viewModel;
    }

    /// <summary>The window's scoped root ViewModel.</summary>
    public TViewModel ViewModel { get; }
    /// <summary>The Desktop surface that hosts the window's web content.</summary>
    /// <remarks>
    /// <see cref="DesktopSurface.ExecuteJavaScriptAsync"/> runs script in the connected View, for example from an
    /// in-process test.
    /// </remarks>
    public DesktopSurface Surface => _surface;
    /// <summary>The opened Desktop window.</summary>
    /// <remarks>Under <c>RAX_APPLICATION_SERVE_ONLY=1</c> the surface serves without a presentation.</remarks>
    /// <exception cref="InvalidOperationException">The presentation has not opened yet.</exception>
    public DesktopWindow Window => Volatile.Read(ref _presentation) ??
        throw new InvalidOperationException("The Desktop presentation has not opened.");
    /// <summary>The native platform-service owner of the opened presentation.</summary>
    /// <remarks>
    /// Pass it to the platform provider for the window's backend for file dialogs, file launchers and clipboard
    /// access, or let <c>services.AddRaxPlatformServices()</c> bind <see cref="RunicArtifex.Platform.IWindowPlatformServices"/> to it.
    /// It is available while the embedded window is open. A presentation without native dispatch, such
    /// as an installed browser after an embedded-window fallback, still has an owner, but its
    /// <see cref="DesktopNativeOwner.IsAvailable"/> is <see langword="false"/>.
    /// Under <c>RAX_APPLICATION_SERVE_ONLY=1</c> the window has no presentation and so no owner; to bring a Window
    /// forward on any host and in either mode, use
    /// <see cref="DesktopPlatformServices.PresentAsync(IRaxWindow, RunicArtifex.Platform.DesktopActivationContext?, CancellationToken)"/>,
    /// which reports <see cref="RunicArtifex.Platform.PlatformUnavailableReason.OwnerUnavailable"/> without one.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The presentation has not opened, or the window serves without one.</exception>
    public DesktopNativeOwner NativeOwner => Volatile.Read(ref _nativeOwner) ??
        throw new InvalidOperationException(Volatile.Read(ref _served) is null
            ? "The Desktop presentation has not opened."
            : "The window serves without a presentation (RAX_APPLICATION_SERVE_ONLY), so it has no native owner.");

    DesktopNativeOwner? IDesktopNativeOwnerSource.NativeOwnerOrNull => Volatile.Read(ref _nativeOwner);
    DesktopWindow? IDesktopNativeOwnerSource.WindowOrNull => Volatile.Read(ref _presentation);

    internal void Attach(IDisposable attachment)
    {
        lock (_closeGate)
        {
            if (_attachment is not null || _close is not null)
                throw new InvalidOperationException("The Window Bridge is already attached or closing.");
            _attachment = attachment;
        }
    }

    // RAX_APPLICATION_SERVE_ONLY: the surface serves without a presentation, and WaitForCloseAsync also
    // returns when serving ends.
    internal void ServeUntil(Task stopped) => Volatile.Write(ref _served, stopped);

    // Completes when the window's close started, however it started.
    internal Task CloseStarted => _closeStarted.Task;

    // Completes when the window's close finished draining, however it started (hosted mode's window-closed).
    internal async Task WhenClosedAsync()
    {
        await _closeStarted.Task.ConfigureAwait(false);
        Task<RaxWindowCloseResult>? close;
        lock (_closeGate) close = _close;
        if (close is null) return;
        try { _ = await close.ConfigureAwait(false); }
        catch (Exception error) when (error is not OutOfMemoryException) { }
    }

    internal void SetPresentation(DesktopWindow presentation)
    {
        lock (_closeGate)
        {
            if (_presentation is not null || _close is not null)
                throw new InvalidOperationException("The Desktop presentation is already open or closing.");
            var nativeOwner = new DesktopNativeOwner(presentation);
            // Lock-free readers see the owner no later than the presentation.
            Volatile.Write(ref _nativeOwner, nativeOwner);
            Volatile.Write(ref _presentation, presentation);
            // The scope's platform services, which its ViewModels may already hold, now follow this window.
            _platformServices = _scope.ServiceProvider.GetService<DesktopWindowPlatformServices>();
            _platformServices?.Bind(nativeOwner);
            if (_content.AcceptsFileDrops) presentation.FilesDropped += OnFilesDropped;
        }
    }

    // Hosted mode (rax-host/1): the scope's platform services follow the host's window for the Window, through the host
    // channel; closing the window stops them.
    internal void SetHosted(Hosting.HostedWindowPlatformServices services)
    {
        lock (_closeGate)
        {
            _platformServices = _close is null ? _scope.ServiceProvider.GetService<DesktopWindowPlatformServices>() : null;
            if (_platformServices is not null)
            {
                _platformServices.BindHosted(services, services.AnnounceAsync);
                return;
            }
        }
        _ = services.DisposeAsync().AsTask();
    }

    // The root ViewModel runs the menu bar's commands while this window is key.
    // False when the window is already closing, which disposed the binding.
    internal bool SetMenuCommands(MenuCommandBinding menu)
    {
        lock (_closeGate)
        {
            if (_close is not null || _presentation is not { } presentation)
            {
                menu.Dispose();
                return false;
            }
            _menu = menu;
            presentation.MenuCommands = menu;
            return true;
        }
    }

    // Hosted mode (window-services/1): a drop onto the host's window, which the host forwarded.
    internal void DeliverHostedDrop(DesktopFileDropEventArgs drop) => OnFilesDropped(null, drop);

    private void OnFilesDropped(object? sender, DesktopFileDropEventArgs drop)
    {
        var delivery = DroppedFiles.ToRaxDrop(drop);
        lock (_closeGate)
        {
            if (_close is not null)
            {
                _ = DroppedFiles.ReleaseUnopenedAsync(delivery);
                return;
            }
            _drops = _drops.ContinueWith(_ => DroppedFiles.DeliverAsync(_content, delivery, _dropStop.Token),
                CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }
    }

    /// <inheritdoc />
    public ValueTask<RaxWindowCloseResult> CloseAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        Task<RaxWindowCloseResult> close;
        CancellationTokenSource? drain = null;
        lock (_closeGate)
        {
            if (_close is null) _close = BeginCloseAsync(timeout, draining: false, CancellationToken.None);
            else drain = _endDrain;
            close = _close;
        }
        // The application's own close during a drain keeps its timeout: the visible window closes then at the latest.
        if (drain is not null && !_visibleEnded.Task.IsCompleted) EndDrainAfter(drain, timeout);
        else _closeStarted.TrySetResult();
        return new(close.WaitAsync(cancellationToken));
    }

    private static void EndDrainAfter(CancellationTokenSource drain, TimeSpan timeout)
    {
        try
        {
            if (timeout == TimeSpan.Zero) drain.Cancel();
            else if (timeout != Timeout.InfiniteTimeSpan) drain.CancelAfter(timeout);
        }
        catch (ObjectDisposedException) { /* The drain ended meanwhile. */ }
    }

    // RaxCloseDrain on Runic Artifex Desktop (sdk#900): the visible phase of a close that was decided, which
    // DesktopWindowOptions.CloseDrainAsync or a hosted window's close runs. Admission stops, the pages get closing with
    // draining: true and stay attached, and this returns when the Window's work has ended, timeout passed or endDrain was
    // cancelled (a forced close, the shutdown's limit, the host's disposal), once the window's own presentation closed. An
    // earlier close of the application's own joins its visible phase.
    internal async Task DrainForCloseAsync(TimeSpan timeout, CancellationToken endDrain)
    {
        bool started = false;
        lock (_closeGate)
        {
            if (_close is null)
            {
                var end = _endDrain = CancellationTokenSource.CreateLinkedTokenSource(endDrain);
                _close = BeginCloseAsync(timeout, draining: true, end.Token);
                started = true;
            }
        }
        if (!started)
        {
            // The application closed the Window first: its close ends the visible window.
            await _closeStarted.Task.ConfigureAwait(false);
            return;
        }
        await _visibleEnded.Task.ConfigureAwait(false);
    }

    // Whether a drain runs, between its decision and the end of its visible phase.
    internal bool IsDraining => Volatile.Read(ref _endDrain) is not null && !_visibleEnded.Task.IsCompleted;

    /// <inheritdoc />
    /// <remarks>
    /// On macOS and with GTK 4 the process main thread must run <see cref="DesktopEventLoop"/>, which services the
    /// native window while the application awaits; <c>RaxDesktopHost.Run</c> does.
    /// </remarks>
    public async ValueTask WaitForCloseAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _presentation) is not { } presentation)
        {
            var ended = Volatile.Read(ref _served) is { } served
                ? Task.WhenAny(_closeStarted.Task, served)
                : _closeStarted.Task;
            await ended.WaitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var closed = presentation.WaitForCloseAsync(stop.Token).AsTask();
        if (await Task.WhenAny(closed, _closeStarted.Task).ConfigureAwait(false) == closed)
        {
            // The user closed the window, the wait failed, or the caller cancelled it.
            await closed.ConfigureAwait(false);
            return;
        }
        // This window's close started first: stop the presentation's poll.
        await stop.CancelAsync().ConfigureAwait(false);
        _ = closed.ContinueWith(static task => _ = task.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Closes the window immediately and waits until its resources are released.</summary>
    public async ValueTask DisposeAsync()
    {
        var result = await CloseAsync(TimeSpan.Zero).ConfigureAwait(false);
        await result.Completion.ConfigureAwait(false);
    }

    // draining: the visible phase of a decided close with a drain (sdk#900). The bridge attachment, appearance and
    // connection bindings stay attached while the window is visible, so the page receives progress; the drop queue and
    // the menu commands stop at once, as in every close.
    private async Task<RaxWindowCloseResult> BeginCloseAsync(TimeSpan timeout, bool draining, CancellationToken endDrain)
    {
        var errors = new List<Exception>();
        Capture(_dropStop.Cancel, errors);
        if (_menu is { } menu)
        {
            if (_presentation is { } menuWindow) menuWindow.MenuCommands = null;
            Capture(menu.Dispose, errors);
        }
        if (_presentation is { } dropped) dropped.FilesDropped -= OnFilesDropped;
        if (!draining) DetachPage(errors);

        RaxWindowCloseResult result;
        try
        {
            try { result = await _content.DrainAsync(timeout, draining, endDrain).ConfigureAwait(false); }
            // The visible phase ended early: from here on a close without a timeout, which asks the remaining
            // operations to cancel, except durable ones.
            catch (OperationCanceledException) when (endDrain.IsCancellationRequested)
            {
                result = await _content.DrainAsync(TimeSpan.Zero, draining, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception error)
        {
            errors.Add(error);
            if (draining) await EndVisiblePhaseAsync(errors).ConfigureAwait(false);
            await FinalizeAsync(errors).ConfigureAwait(false);
            throw new AggregateException(errors);
        }
        if (draining) await EndVisiblePhaseAsync(errors).ConfigureAwait(false);

        if (result.Drained)
        {
            await FinalizeAsync(errors).ConfigureAwait(false);
            return new(true, 0, CompletionFor(errors)) { PagesAcknowledged = result.PagesAcknowledged };
        }

        // A visible closed window must not leave command routes active. The
        // surface stays open solely so accepted operations can finish.
        Capture(_transport.Dispose, errors);
        // The visible presentation closes promptly, while the scope remains
        // alive until operations accepted before close reach a terminal result.
        // Platform services stop with the presentation: file access ends when
        // the window closes, even for operations that are still draining.
        await StopPlatformServicesAsync(errors).ConfigureAwait(false);
        if (_presentation is { } presentation)
            await CaptureAsync(() => presentation.CloseAsync(), errors).ConfigureAwait(false);
        Task completion;
        lock (_closeGate) completion = _completion ??= DrainThenFinalizeAsync(errors);
        return new(false, result.RemainingOperations, completion)
        {
            PagesAcknowledged = result.PagesAcknowledged,
            RemainingDurableWork = result.RemainingDurableWork,
        };
    }

    private void DetachPage(List<Exception> errors)
    {
        Capture(_connectionBinding.Dispose, errors);
        if (_attachment is not null) Capture(_attachment.Dispose, errors);
    }

    // The end of a drain's visible phase: the page detaches and the window's presentation closes before the drain
    // returns, so Desktop's close that follows finds it closed.
    private async Task EndVisiblePhaseAsync(List<Exception> errors)
    {
        DetachPage(errors);
        if (_presentation is { } presentation)
            await CaptureAsync(() => presentation.CloseAsync(), errors).ConfigureAwait(false);
        _closeStarted.TrySetResult();
        _visibleEnded.TrySetResult();
    }

    private async Task DrainThenFinalizeAsync(List<Exception> errors)
    {
        try { _ = await _content.DrainAsync(Timeout.InfiniteTimeSpan).ConfigureAwait(false); }
        catch (Exception error) { errors.Add(error); }
        await FinalizeAsync(errors).ConfigureAwait(false);
        if (errors.Count > 0) throw new AggregateException(errors);
    }

    private async Task FinalizeAsync(List<Exception> errors)
    {
        lock (_closeGate)
        {
            if (_finalized) return;
            _finalized = true;
        }
        Capture(_content.Dispose, errors);
        Capture(_transport.Dispose, errors);
        // Release provider resources, such as owned clipboard data, while the native window may still be open.
        await StopPlatformServicesAsync(errors).ConfigureAwait(false);
        if (_presentation is not null)
            await CaptureAsync(_presentation.DisposeAsync, errors).ConfigureAwait(false);
        await CaptureAsync(_surface.DisposeAsync, errors).ConfigureAwait(false);
        await CaptureAsync(_scope.DisposeAsync, errors).ConfigureAwait(false);
    }

    // Idempotent: the platform services join their first shutdown.
    private Task StopPlatformServicesAsync(List<Exception> errors)
    {
        DesktopWindowPlatformServices? services;
        lock (_closeGate) services = _platformServices;
        return services is null ? Task.CompletedTask : CaptureAsync(services.DisposeAsync, errors);
    }

    private static Task CompletionFor(List<Exception> errors) => errors.Count switch
    {
        0 => Task.CompletedTask,
        1 => Task.FromException(errors[0]),
        _ => Task.FromException(new AggregateException(errors)),
    };

    private static void Capture(Action action, List<Exception> errors)
    {
        try { action(); }
        catch (Exception error) { errors.Add(error); }
    }

    private static async Task CaptureAsync(Func<ValueTask> action, List<Exception> errors)
    {
        try { await action().ConfigureAwait(false); }
        catch (Exception error) { errors.Add(error); }
    }
}

