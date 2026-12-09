using Microsoft.Extensions.Logging;
using RunicArtifex.Application.Views.Menus;
using RunicArtifex.Desktop;
using RunicArtifex.Platform;

namespace RunicArtifex.Application.Views.Menus
{
    // On Runic Artifex Desktop the binding is the target of DesktopWindow.MenuCommands and DesktopHost.MenuCommands, and a hosted
    // window's menu-invoke waits for each of its items in turn (MenuCommandChain.TryExecuteAsync).
    internal sealed partial class MenuCommandBinding : IDesktopMenuCommandTarget, RunicArtifex.Desktop.Internal.IAwaitableMenuCommandTarget
    {
        Task RunicArtifex.Desktop.Internal.IAwaitableMenuCommandTarget.ExecuteAsync(DesktopMenuItem item) => ExecuteAsync(item, invoker: null);
    }

    internal static class MenuBarLog
    {
        internal static void CommandFailed(ILogger logger, Exception error, string commandId) =>
            RunicArtifex.Application.Views.Desktop.DesktopLog.MenuCommandFailed(logger, error, commandId,
                error.GetType().FullName ?? error.GetType().Name);
    }
}

namespace RunicArtifex.Application.Views.Desktop
{
    // The in-page menu bar of a Desktop window (MenuBarPageRoutes): DesktopHost's bar and application commands.
    internal sealed class DesktopMenuBarSource(DesktopHost host) : IMenuBarSource
    {
        public IReadOnlyList<DesktopMenu> MenuBar => host.MenuBar;

        public event EventHandler? MenuBarChanged
        {
            add => host.MenuBarChanged += value;
            remove => host.MenuBarChanged -= value;
        }

        public MenuCommandBinding? ApplicationCommands => host.MenuCommands as MenuCommandBinding;
    }

    // A DesktopWindow as the window of an in-page menu bar.
    internal sealed class DesktopMenuBarPageWindow(DesktopWindow window, DesktopMenuBarPresentation presentation,
        MenuCommandBinding? commands = null) : IMenuBarPageWindow
    {
        public bool IsOpen => window.IsOpen;

        // A Page window whose host reports no placement, such as an installed browser or a window host without a native
        // bar, renders it in the page; macOS keeps the application bar (D036.13).
        public string Placement => window.MenuBarPlacement switch
        {
            DesktopMenuBarPlacement.Window => "window",
            DesktopMenuBarPlacement.Global => "global",
            DesktopMenuBarPlacement.Page => "page",
            _ => presentation == DesktopMenuBarPresentation.Page ? "page" : "none",
        };

        public bool HostShortcuts => window.Browser == BrowserKind.Embedded && window.Capabilities.HasFlag(DesktopWindowCapabilities.MenuBar);

        public event EventHandler? PlacementChanged
        {
            add => window.MenuBarPlacementChanged += value;
            remove => window.MenuBarPlacementChanged -= value;
        }

        public Task<(bool Enabled, bool? Checked)[]> GetStatesAsync(IReadOnlyList<DesktopMenuItem> items, CancellationToken cancellationToken) =>
            window.MenuItemStatesAsync(items, cancellationToken);

        // The Window's root ViewModel's command runs with the invoking page's identity; an item it cannot run goes to the
        // application's commands only, which have no page. The Window's own target is never asked on that path: an item
        // that became runnable meanwhile would otherwise run there without the page's identity, in the window scope.
        public ValueTask<bool> TryExecuteAsync(DesktopMenuItem item, BridgeConnection invoker, CancellationToken cancellationToken)
        {
            // Runic Artifex's standard commands (DesktopMenuItem.OpenDevToolsCommandId) are the window's, never a ViewModel's.
            if (commands is not null && item.IsEnabled && !RunicArtifex.Desktop.Internal.MenuCommandChain.IsStandard(item) && commands.CanExecute(item))
            {
                cancellationToken.ThrowIfCancellationRequested();
                commands.Execute(item, invoker);
                return ValueTask.FromResult(true);
            }
            return window.TryExecuteApplicationMenuItemAsync(item, cancellationToken);
        }

        public void SuspendHostShortcuts(bool suspended) => window.SuspendHostMenuShortcuts(suspended);
    }
}
