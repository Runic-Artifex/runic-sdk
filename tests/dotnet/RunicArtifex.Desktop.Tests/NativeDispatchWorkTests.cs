using TUnit.Core;
using RunicArtifex.Desktop.Internal;

namespace RunicArtifex.Desktop.Tests;

public sealed class NativeDispatchWorkTests
{
    [Test]
    public async Task CancelledQueuedCallbackNeverRuns()
    {
        using var cancellation = new CancellationTokenSource();
        int calls = 0;
        var work = new NativeDispatchWork(() => calls++, cancellation.Token);
        var waiting = work.WaitAsync();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        work.Run(); work.Run();
        Assert.Equal(0, calls);
    }

    [Test]
    public async Task CancellationCannotAbandonRunningNativeCallback()
    {
        using var cancellation = new CancellationTokenSource();
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = new NativeDispatchWork(() => { entered.SetResult(); release.Wait(); }, cancellation.Token);
        var waiting = work.WaitAsync();
        var running = Task.Run(work.Run);
        await entered.Task.WaitScaledAsync(TimeSpan.FromSeconds(5));
        try { await cancellation.CancelAsync(); Assert.False(waiting.IsCompleted); }
        finally { release.Set(); }
        await Task.WhenAll(waiting, running).WaitScaledAsync(TimeSpan.FromSeconds(5));
    }

    [Test]
    public async Task ClosedOwnerFailsQueuedCallbackWithoutRunningIt()
    {
        int calls = 0;
        var work = new NativeDispatchWork(() => calls++, default);
        var waiting = work.WaitAsync();
        work.Fail(new InvalidOperationException("Owner closed."));
        work.Run();
        await Assert.ThrowsAsync<InvalidOperationException>(() => waiting);
        Assert.Equal(0, calls);

        var completed = new NativeDispatchWork(() => calls++, default);
        completed.Run();
        completed.Fail(new InvalidOperationException("Late close."));
        await completed.WaitAsync();
        Assert.Equal(1, calls);
    }

    [Test]
    public async Task NativeCallbackFailureIsObservedOnce()
    {
        int calls = 0;
        var work = new NativeDispatchWork(() => { calls++; throw new IOException("Injected native failure."); }, default);
        work.Run(); work.Run();
        await Assert.ThrowsAsync<IOException>(() => work.WaitAsync());
        Assert.Equal(1, calls);
    }
}
