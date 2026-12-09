using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RunicArtifex.Application.Views;

namespace RunicArtifex.Application.Testing.Tests;

// D072.12/D072.13 (#1109 request 3): development-only views and members ([RaxDevelopmentOnly]), which a trimmed or
// NativeAOT publish leaves out (DevelopmentOnlyTests).

/// <summary>A ViewModel whose development tools a publish leaves out.</summary>
public sealed partial class DevelopmentToolsViewModel : ObservableObject
{
    [ObservableProperty] public partial string Title { get; set; } = "";

    /// <summary>A diagnostics note.</summary>
    [ObservableProperty, RaxDevelopmentOnly] public partial string Debug { get; set; } = "debug";

    [RaxDevelopmentOnly, RaxCollection(nameof(DevelopmentTrace.Id))]
    public ObservableCollection<DevelopmentTrace> Traces { get; } = [new(1, "start")];

    public int Resets { get; private set; }

    [RelayCommand]
    private void Rename(string title) => Title = title;

    /// <summary>Resets the diagnostics.</summary>
    [RelayCommand, RaxDevelopmentOnly]
    private void Reset() => Resets++;

    [RelayCommand, RaxDevelopmentOnly]
    private Task<int> InjectAsync(string fault) => Task.FromResult(fault.Length + Resets);
}

public sealed record DevelopmentTrace(int Id, string Text);

public sealed partial class DevelopmentToolsWindow : RaxWindow<DevelopmentToolsViewModel>;

/// <summary>A mock-control panel that only development needs.</summary>
[RaxDevelopmentOnly]
public sealed partial class DevelopmentPanelViewModel : ObservableObject
{
    [ObservableProperty] public partial string Scenario { get; set; } = "";
}

public sealed partial class DevelopmentPanelWindow : RaxWindow<DevelopmentPanelViewModel>;

// DevelopmentToolsViewModel again: a Bridge reads its descriptor table once per ViewModel type, so the test of a publish
// that leaves the members out needs a type whose table no other test read with them.
public sealed partial class LeftOutToolsViewModel : ObservableObject
{
    [ObservableProperty] public partial string Title { get; set; } = "";

    [ObservableProperty, RaxDevelopmentOnly] public partial string Debug { get; set; } = "debug";

    [RaxDevelopmentOnly, RaxCollection(nameof(DevelopmentTrace.Id))]
    public ObservableCollection<DevelopmentTrace> Traces { get; } = [new(1, "start")];

    public int Resets { get; private set; }

    [RelayCommand]
    private void Rename(string title) => Title = title;

    [RelayCommand, RaxDevelopmentOnly]
    private void Reset() => Resets++;

    [RelayCommand, RaxDevelopmentOnly]
    private Task<int> InjectAsync(string fault) => Task.FromResult(fault.Length + Resets);
}

public sealed partial class LeftOutToolsWindow : RaxWindow<LeftOutToolsViewModel>;

// #1459: a shell that presents the development-only panel as content (DevelopmentOnlyTests).
public sealed partial class DevelopmentShellViewModel : ObservableObject
{
    [ObservableProperty] public partial string Title { get; set; } = "shell";

    public DevelopmentPanelViewModel? Panel
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public void ShowPanel() => Panel = new DevelopmentPanelViewModel();
}

public sealed partial class DevelopmentShellWindow : RaxWindow<DevelopmentShellViewModel>;
