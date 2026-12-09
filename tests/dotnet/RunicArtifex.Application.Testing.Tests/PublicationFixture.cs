using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RunicArtifex.Application.Views;

namespace RunicArtifex.Application.Testing.Tests;

// #1320: a ViewModel ported from WPF in explicit publication (PublicationTests). It publishes its [RaxInclude] members
// and the member of its [RaxSharedClient] interface; the members its native view bound to stay on .NET.

/// <summary>The summary every import result page shows.</summary>
[RaxSharedClient]
public interface IImportSummary
{
    /// <summary>One line about the import.</summary>
    string Summary { get; }
}

[RaxPublication(RaxPublicationMode.Explicit)]
public sealed partial class ImportResultViewModel : ObservableObject, IImportSummary
{
    [ObservableProperty, RaxInclude] public partial string Title { get; set; } = "Import";

    public string Summary => $"{Imported.Count} imported, {Skipped.Count} skipped";

    // Kept for the native view and the tests; the page reads none of them.
    public List<string> Imported { get; } = ["a", "b"];
    public List<string> Skipped { get; } = ["c"];
    [ObservableProperty] public partial bool ShowSkipped { get; set; }

    public int Retries { get; private set; }
    public int HelpShown { get; private set; }

    [RelayCommand]
    [property: RaxInclude]
    private void Retry() => Retries++;

    [RelayCommand]
    private void ShowHelp() => HelpShown++;
}

public sealed partial class ImportResultWindow : RaxWindow<ImportResultViewModel>;
