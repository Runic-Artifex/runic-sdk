using TUnit.Core;

namespace RunicArtifex.Application.Testing.Tests;

// sdk#1511: a call's reply names a revision, and the route's Window stops serving before the driver reads the state
// after it with a snapshot of its own. A command that closes its own Window does this when the window service releases
// the Window between the reply and that snapshot. The driver returns the reply, without a state after it, instead of
// failing with the snapshot's ObjectDisposedException.
internal sealed class ReleasedAfterReplyTests
{
    private static RaxWindowTestHost<ReleasedAfterReplyViewModel> Host()
    {
        RaxWindowTestHost<ReleasedAfterReplyViewModel>? host = null;
        var model = new ReleasedAfterReplyViewModel(() => host!.Transport.Dispose());
        return host = new(model, (transport, content, vm) => new ReleasedAfterReplyBridge(transport, vm, content: content));
    }

    [Test]
    public async Task ACommandWhoseWindowStopsServingAfterItsReplyReturnsItAsync()
    {
        using var host = Host();
        var reply = await host.Root.ExecuteAsync(vm => vm.CloseCommand);
        Require(reply is { Succeeded: true, Revision: not null, Released: false, State: null },
            $"The command's reply was not returned without a state: {reply}");
    }

    [Test]
    public void ASetWhoseWindowStopsServingAfterItsReplyReturnsIt()
    {
        using var host = Host();
        var reply = host.Root.Set(vm => vm.Title, "closed");
        Require(reply is { Succeeded: true, Revision: not null, Released: false, State: null },
            $"The set's reply was not returned without a state: {reply}");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
