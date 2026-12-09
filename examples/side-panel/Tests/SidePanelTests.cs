using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Testing;
using RunicArtifex.Application.Views;

namespace SidePanelSample.Tests;

// Drives MainViewModel's debug panel as the page would, with RaxTestWindowPresentation as the Window: an 860-wide
// window at x 530 on a 1920-wide work area that grows by the panel's width, or refuses as a desktop window does.
public sealed class SidePanelTests : IAsyncDisposable
{
    private readonly ServiceProvider _services;
    private readonly AsyncServiceScope _scope;
    private readonly RaxWindowTestHost<MainViewModel> _host;

    public SidePanelTests()
    {
        _services = new ServiceCollection().AddSidePanelSample().AddRaxViews().AddRaxTestWindowPresentation()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        _scope = _services.CreateAsyncScope();
        _host = RaxWindowTestHost.Create<MainViewModel>(_scope.ServiceProvider);
    }

    private RaxTestWindowPresentation Window => _host.Presentation!;

    private MainViewModel ViewModel => _host.ViewModel;

    [Test]
    public async Task The_panel_opens_beside_the_window_and_closing_it_shrinks_the_window_back()
    {
        await ExecuteAsync(vm => vm.ToggleDebugCommand);

        await Assert.That(ViewModel.IsDebugPanelOpen).IsTrue();
        await Assert.That(ViewModel.ShowDebugOverlay).IsFalse();
        await Assert.That((Window.WindowX, Window.WindowWidth)).IsEqualTo((530, 860 + MainViewModel.PanelWidth));
        var open = Window.Requests.Single(request => request.Kind == RaxWindowPresentationRequestKind.OpenSidePanel);
        await Assert.That(open.SidePanel!.Path).IsEqualTo(MainViewModel.PanelPath);
        await Assert.That(open.SidePanel.Edge).IsEqualTo(RaxSidePanelEdge.Right);

        await ExecuteAsync(vm => vm.ToggleDebugCommand);

        await Assert.That(ViewModel.IsDebugPanelOpen).IsFalse();
        await Assert.That(Window.SidePanel).IsNull();
        await Assert.That((Window.WindowX, Window.WindowWidth)).IsEqualTo((530, 860));
        await Assert.That(ViewModel.Log[^1]).EndsWith("Debug panel closed (Closed)");
    }

    [Test]
    public async Task Docking_on_the_other_edge_moves_the_window_by_the_panel()
    {
        await ExecuteAsync(vm => vm.ToggleDebugCommand);
        await ExecuteAsync(vm => vm.MoveDebugCommand);

        await Assert.That(ViewModel.IsDebugPanelOnLeft).IsTrue();
        await Assert.That(Window.SidePanel!.Edge).IsEqualTo(RaxSidePanelEdge.Left);
        await Assert.That((Window.WindowX, Window.WindowWidth)).IsEqualTo((530 - MainViewModel.PanelWidth, 860 + MainViewModel.PanelWidth));

        // The next panel opens on the edge the user chose last.
        await ExecuteAsync(vm => vm.CloseDebugCommand);
        await ExecuteAsync(vm => vm.ToggleDebugCommand);
        await Assert.That(Window.SidePanel!.Edge).IsEqualTo(RaxSidePanelEdge.Left);
    }

    [Test]
    [Arguments(RaxSidePanelRefusal.Maximized)]
    [Arguments(RaxSidePanelRefusal.FullScreen)]
    [Arguments(RaxSidePanelRefusal.Snapped)]
    [Arguments(RaxSidePanelRefusal.NoRoom)]
    [Arguments(RaxSidePanelRefusal.Unsupported)]
    [Arguments(RaxSidePanelRefusal.PositionUnavailable)]
    [Arguments(RaxSidePanelRefusal.LoadFailed)]
    [DisplayName("A window that cannot grow ($reason) shows the panel as an overlay")]
    public async Task A_window_that_cannot_grow_shows_the_panel_as_an_overlay(RaxSidePanelRefusal reason)
    {
        await RefuseAsync(reason);

        await ExecuteAsync(vm => vm.ToggleDebugCommand);

        await Assert.That(ViewModel.IsDebugPanelOpen).IsFalse();
        await Assert.That(ViewModel.ShowDebugOverlay).IsTrue();
        await Assert.That(ViewModel.Refusal).IsEqualTo(reason.ToString());
        await Assert.That(Window.SidePanel).IsNull();
        await Assert.That((Window.WindowX, Window.WindowWidth)).IsEqualTo((530, 860));

        // The toggle hides the overlay again.
        await ExecuteAsync(vm => vm.ToggleDebugCommand);
        await Assert.That(ViewModel.ShowDebugOverlay).IsFalse();
        await Assert.That(ViewModel.Refusal).IsEqualTo("");
    }

    [Test]
    public async Task Wayland_refuses_the_left_edge_and_the_panel_stays_on_the_right()
    {
        await ExecuteAsync(vm => vm.ToggleDebugCommand);
        Window.SetSidePanelRefusal(RaxSidePanelRefusal.PositionUnavailable);

        await ExecuteAsync(vm => vm.MoveDebugCommand);

        await Assert.That(ViewModel.IsDebugPanelOpen).IsTrue();
        await Assert.That(ViewModel.IsDebugPanelOnLeft).IsFalse();
        await Assert.That(ViewModel.Refusal).IsEqualTo(nameof(RaxSidePanelRefusal.PositionUnavailable));
        await Assert.That(Window.SidePanel!.Edge).IsEqualTo(RaxSidePanelEdge.Right);
    }

    [Test]
    [Arguments(RaxSidePanelCloseReason.Closed)]
    [Arguments(RaxSidePanelCloseReason.Crashed)]
    [Arguments(RaxSidePanelCloseReason.WindowClosed)]
    [DisplayName("A panel closed by its page, a crash or the window ($reason) leaves the page without it")]
    public async Task A_panel_closed_elsewhere_leaves_the_page_without_it(RaxSidePanelCloseReason reason)
    {
        await ExecuteAsync(vm => vm.ToggleDebugCommand);

        // As the panel's page calling window.close(), a second renderer crash, or the Window's close.
        Window.CloseSidePanel(reason);
        await _host.FlushWindowPresentationAsync();

        await Assert.That(ViewModel.IsDebugPanelOpen).IsFalse();
        await Assert.That(ViewModel.ShowDebugOverlay).IsFalse();
        await Assert.That(ViewModel.Log[^1]).EndsWith($"Debug panel closed ({reason})");
        await Assert.That((Window.WindowX, Window.WindowWidth)).IsEqualTo((530, 860));
    }

    [Test]
    public async Task The_page_reads_the_panel_state_and_the_log()
    {
        await ExecuteAsync(vm => vm.AddCommand);
        await ExecuteAsync(vm => vm.ToggleDebugCommand);

        var state = await _host.Root.SnapshotAsync();
        await Assert.That(state.Read(vm => vm.Quantity)).IsEqualTo(2);
        await Assert.That(state.Read(vm => vm.IsDebugPanelOpen)).IsTrue();
        await Assert.That(state.Get(vm => vm.Log).GetArrayLength()).IsEqualTo(2);
    }

    private async Task RefuseAsync(RaxSidePanelRefusal reason)
    {
        switch (reason)
        {
            case RaxSidePanelRefusal.Maximized: Window.IsMaximized = true; break;
            case RaxSidePanelRefusal.FullScreen: await Window.SetFullScreenAsync(true); break;
            case RaxSidePanelRefusal.Snapped: Window.IsSnapped = true; break;
            case RaxSidePanelRefusal.NoRoom: Window.WorkAreaWidth = 1200; break;
            case RaxSidePanelRefusal.Unsupported: Window.Features &= ~RaxWindowPresentationFeatures.SidePanel; break;
            default: Window.SetSidePanelRefusal(reason); break;
        }
    }

    private async Task ExecuteAsync(System.Linq.Expressions.Expression<Func<MainViewModel, object?>> command)
    {
        (await _host.Root.ExecuteAsync(command)).ThrowIfFailed();
        await _host.FlushWindowPresentationAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _host.Dispose();
        await _scope.DisposeAsync();
        await _services.DisposeAsync();
    }
}
