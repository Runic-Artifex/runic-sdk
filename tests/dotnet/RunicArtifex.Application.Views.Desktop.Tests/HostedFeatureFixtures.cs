using System.Collections.Immutable;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using System.Windows.Input;
using RunicArtifex.Application.Testing;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Application.Views.Desktop.Hosting;
using RunicArtifex.Desktop;
using RunicArtifex.Platform;
using RunicArtifex.Platform.Runtime;

// A dialog the host showed for a guest (FakeHostDialogs): its kind, the file dialog's request or the message box.
internal sealed record FakeHostDialog(RaxHostedDialogKind Kind, NativeFileDialogRequest? File, DesktopMessageBox? MessageBox);

// The host's dialogs for its headless windows (RaxHostedApplication.CreateDialogs): each dialog is answered by Answer,
// which returns the selected paths (null dismisses a file dialog) or a message box button id (null for none), and may
// wait for the token, which the host cancels when the window closes, the guest gives the dialog up or goes away.
internal sealed class FakeHostDialogs : INativeFilePicker, INativeDirectoryPicker, IDesktopMessageBoxes
{
    private readonly List<FakeHostDialog> _shown = [];
    private readonly List<FakeHostDialog> _cancelled = [];

    public Func<FakeHostDialog, CancellationToken, Task<object?>> Answer { get; set; } = static (_, _) => Task.FromResult<object?>(null);

    public IReadOnlyList<FakeHostDialog> Shown
    {
        get { lock (_shown) return [.. _shown]; }
    }

    // The dialogs whose token was cancelled while they were shown.
    public IReadOnlyList<FakeHostDialog> Cancelled
    {
        get { lock (_shown) return [.. _cancelled]; }
    }

    public bool SupportsMultipleSelection => true;
    public bool SupportsMultipleDirectorySelection => true;

    // Installs the dialogs for every hosted window until the result is disposed; services, when given, is the windows'
    // clipboard and launcher (window-services/1).
    public IDisposable Install(RaxTestPlatform? services = null)
    {
        var previous = RaxHostedApplication.CreateDialogs;
        RaxHostedApplication.CreateDialogs = _ => new HostDialogServices(this, this, null, clipboard: services?.Clipboard, launcher: services);
        return new Restore(() => RaxHostedApplication.CreateDialogs = previous);
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    private async Task<object?> ShowAsync(FakeHostDialog dialog, CancellationToken cancellationToken)
    {
        lock (_shown) _shown.Add(dialog);
        try { return await Answer(dialog, cancellationToken); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            lock (_shown) _cancelled.Add(dialog);
            throw;
        }
    }

    private static IReadOnlyList<string>? Paths(object? answer) => answer as IReadOnlyList<string>;

    public async ValueTask<IReadOnlyList<NativeFileSelection>?> SelectAsync(NativeFileDialogRequest request, CancellationToken cancellationToken)
    {
        var kind = request.Save ? RaxHostedDialogKind.SaveFile : request.AllowMultiple ? RaxHostedDialogKind.OpenFiles : RaxHostedDialogKind.OpenFile;
        return Paths(await ShowAsync(new FakeHostDialog(kind, request, null), cancellationToken)) is { } paths
            ? [.. paths.Select((path, index) => new NativeFileSelection(path, null, true) { SelectedFilter = index == 0 && !request.Filters.IsDefaultOrEmpty ? request.Filters[^1] : null })]
            : null;
    }

    public ValueTask<NativeDirectorySelection?> SelectDirectoryAsync(string? initialDirectory, CancellationToken cancellationToken) =>
        SelectDirectoryAsync(new NativeFileDialogRequest(false, null) { InitialDirectory = initialDirectory }, cancellationToken);

    public async ValueTask<NativeDirectorySelection?> SelectDirectoryAsync(NativeFileDialogRequest request, CancellationToken cancellationToken) =>
        Paths(await ShowAsync(new FakeHostDialog(RaxHostedDialogKind.OpenDirectory, request, null), cancellationToken)) is [var path, ..]
            ? new NativeDirectorySelection(path, null)
            : null;

    public ValueTask<IReadOnlyList<NativeDirectorySelection>?> SelectDirectoriesAsync(string? initialDirectory, CancellationToken cancellationToken) =>
        SelectDirectoriesAsync(new NativeFileDialogRequest(false, null) { InitialDirectory = initialDirectory, AllowMultiple = true }, cancellationToken);

    public async ValueTask<IReadOnlyList<NativeDirectorySelection>?> SelectDirectoriesAsync(NativeFileDialogRequest request, CancellationToken cancellationToken) =>
        Paths(await ShowAsync(new FakeHostDialog(RaxHostedDialogKind.OpenDirectories, request, null), cancellationToken)) is { } paths
            ? [.. paths.Select(static path => new NativeDirectorySelection(path, null))]
            : null;

    public async ValueTask<PlatformResult<DesktopMessageBoxButton?>> ShowAsync(DesktopMessageBox messageBox, CancellationToken cancellationToken = default)
    {
        var id = await ShowAsync(new FakeHostDialog(RaxHostedDialogKind.MessageBox, null, messageBox), cancellationToken) as string;
        return new PlatformResult<DesktopMessageBoxButton?>.Success(id is null || messageBox.Buttons.IsDefault ? null : messageBox.Buttons.FirstOrDefault(button => button.Id == id));
    }
}

// A Window whose root ViewModel takes part in the menu bar (IRaxMenuCommandSource, IRaxMenuCheckedSource), for the
// hosted guest's menus: Open makes Save available, Grid toggles its check mark, Deutsch declares the bar in German, Clear
// declares an empty bar. Each command that runs is reported to Ran.
internal sealed class HostedMenuWindow : RaxWindow<HostedMenuModel>;

internal sealed class HostedMenuModel : INotifyPropertyChanged, IRaxMenuCommandSource, IRaxMenuCheckedSource
{
    // Reports each command that ran: its id and parameter.
    public static Action<string, string?> Ran { get; set; } = static (_, _) => { };

    // The application's bar declares itself, such as in German.
    public static Action<bool>? Declare { get; set; }

    // The application declares an empty bar.
    public static Action? Clear { get; set; }

    private readonly HostedTestCommand _open, _save, _recent, _grid, _german, _clear;
    private bool _openRan;
    private bool _gridShown;

    public HostedMenuModel()
    {
        _save = new HostedTestCommand(() => _openRan, parameter => Ran("file.save", parameter));
        _open = new HostedTestCommand(() => true, parameter =>
        {
            Ran("file.open", parameter);
            _openRan = true;
            _save.RaiseCanExecuteChanged();
        });
        _recent = new HostedTestCommand(() => true, parameter => Ran("file.recent", parameter));
        _grid = new HostedTestCommand(() => true, parameter =>
        {
            Ran("view.grid", parameter);
            _gridShown = !_gridShown;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(GridShown)));
        });
        _german = new HostedTestCommand(() => true, parameter =>
        {
            Ran("view.german", parameter);
            Declare?.Invoke(true);
        });
        _clear = new HostedTestCommand(() => true, parameter =>
        {
            Ran("view.clear", parameter);
            Clear?.Invoke();
        });
    }

    public bool GridShown => _gridShown;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ICommand? GetMenuCommand(string commandId) => commandId switch
    {
        "file.open" => _open,
        "file.save" => _save,
        "file.recent" => _recent,
        "view.grid" => _grid,
        "view.german" => _german,
        "view.clear" => _clear,
        _ => null,
    };

    public bool? IsMenuItemChecked(string commandId, string? commandParameter) => commandId == "view.grid" ? _gridShown : null;

    // The bar of the guest application, in English or German.
    public static IReadOnlyList<DesktopMenu> Bar(bool german) =>
    [
        new DesktopMenu(german ? "Datei" : "File",
        [
            new DesktopMenuItem(german ? "Öffnen…" : "Open…", "file.open") { Shortcut = new DesktopShortcut("O") },
            new DesktopMenuItem(german ? "Sichern" : "Save", "file.save") { Shortcut = new DesktopShortcut("S") },
            new DesktopMenuSeparator(),
            new DesktopMenu(german ? "Zuletzt geöffnet" : "Recent", [new DesktopMenuItem("notes.txt", "file.recent") { CommandParameter = "notes.txt" }]),
        ]) { Role = DesktopMenuRole.File },
        new DesktopMenu(german ? "Ansicht" : "View",
        [
            new DesktopMenuItem(german ? "Raster" : "Grid", "view.grid") { IsChecked = false },
            new DesktopMenuItem("Deutsch", "view.german"),
            new DesktopMenuItem(german ? "Leeren" : "Clear", "view.clear"),
        ]),
    ];
}

internal sealed class HostedMenuBridge(IBridgeTransport transport, HostedMenuModel model)
    : ViewModelBridge(transport, model, typeof(HostedMenuModel), "hosted-menu", [], [], [], []);

internal sealed class HostedTestCommand(Func<bool> canExecute, Action<string?> execute) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute();
    public void Execute(object? parameter) => execute(parameter as string);
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

// The context menu the hosted guest shows: Cut, Copy, a separator and a disabled Paste.
internal static class HostedContextMenu
{
    public static ImmutableArray<DesktopMenuEntry> Entries =>
    [
        new DesktopMenuItem("Cut", "edit.cut"),
        new DesktopMenuItem("Copy", "edit.copy") { Shortcut = new DesktopShortcut("C") },
        new DesktopMenuSeparator(),
        new DesktopMenuItem("Paste", "edit.paste") { IsEnabled = false },
    ];
}

// The host's desktop appearance for HostFixture (IDesktopSettings): a fixed appearance that Set changes, reported to every
// watch, so the host's hello and appearance pushes do not depend on the machine.
internal sealed class HostAppearanceSettings : IDesktopSettings
{
    private readonly object _gate = new();
    private readonly List<Channel<DesktopAppearance>> _watches = [];
    private DesktopAppearance _appearance = new(DesktopColorScheme.Light, ReducedMotion: false) { Contrast = DesktopContrast.NoPreference, TextScale = 1 };

    public DesktopAppearance Appearance
    {
        get { lock (_gate) return _appearance; }
    }

    public void Set(DesktopAppearance appearance)
    {
        lock (_gate)
        {
            _appearance = appearance;
            foreach (var watch in _watches) watch.Writer.TryWrite(appearance);
        }
    }

    public ValueTask<PlatformResult<DesktopAppearance>> ReadAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<PlatformResult<DesktopAppearance>>(new PlatformResult<DesktopAppearance>.Success(Appearance));

    public async IAsyncEnumerable<PlatformResult<DesktopAppearance>> WatchAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateUnbounded<DesktopAppearance>();
        lock (_gate)
        {
            _watches.Add(channel);
            channel.Writer.TryWrite(_appearance);
        }
        try
        {
            while (true) yield return new PlatformResult<DesktopAppearance>.Success(await channel.Reader.ReadAsync(cancellationToken));
        }
        finally
        {
            lock (_gate) _watches.Remove(channel);
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

// The monitors of HostedWindowFactory's headless windows: two by default, which Set changes, reported to every watch.
internal sealed class FakeMonitors : IDesktopMonitors
{
    private readonly object _gate = new();
    private readonly List<Channel<ImmutableArray<DesktopMonitor>>> _watches = [];
    private ImmutableArray<DesktopMonitor> _monitors =
    [
        new DesktopMonitor("primary", "Primary") { Bounds = new(0, 0, 1920, 1080), WorkArea = new(0, 0, 1920, 1040), IsPrimary = true },
        new DesktopMonitor("side", "Side") { Bounds = new(1920, 0, 1280, 1024), WorkArea = new(1920, 0, 1280, 1024), Scale = 1.25 },
    ];

    public void Set(ImmutableArray<DesktopMonitor> monitors)
    {
        lock (_gate)
        {
            _monitors = monitors;
            foreach (var watch in _watches) watch.Writer.TryWrite(monitors);
        }
    }

    public ValueTask<PlatformResult<ImmutableArray<DesktopMonitor>>> ListAsync(CancellationToken cancellationToken = default)
    {
        lock (_gate) return ValueTask.FromResult<PlatformResult<ImmutableArray<DesktopMonitor>>>(new PlatformResult<ImmutableArray<DesktopMonitor>>.Success(_monitors));
    }

    public async IAsyncEnumerable<PlatformResult<ImmutableArray<DesktopMonitor>>> WatchAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateUnbounded<ImmutableArray<DesktopMonitor>>();
        lock (_gate)
        {
            _watches.Add(channel);
            channel.Writer.TryWrite(_monitors);
        }
        try
        {
            while (true) yield return new PlatformResult<ImmutableArray<DesktopMonitor>>.Success(await channel.Reader.ReadAsync(cancellationToken));
        }
        finally
        {
            lock (_gate) _watches.Remove(channel);
        }
    }
}
