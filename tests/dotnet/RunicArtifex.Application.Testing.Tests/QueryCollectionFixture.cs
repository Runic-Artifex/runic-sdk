using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ReactiveUI;
using RunicArtifex.Application.Views;
using RunicArtifex.Navigation;

namespace RunicArtifex.Application.Testing.Tests;

public sealed record CatalogRow(int Id, string Label, int Size);

public static class CatalogRows
{
    public static RaxQueryFields<CatalogRow> Fields() => new RaxQueryFields<CatalogRow>()
        .Add("id", row => row.Id)
        .AddText("label", row => row.Label)
        .Add("size", row => row.Size)
        .AddCustom("even", (rows, _) => rows.Where(row => row.Id % 2 == 0));

    public static CatalogRow[] Create(int count) => [.. Enumerable.Range(0, count).Select(id => new CatalogRow(id, $"row {id}", id % 7))];
}

// The ReactiveUI flavor: a query collection beside ordinary state and a command that changes the query from .NET.
public sealed class CatalogViewModel : ReactiveObject
{
    private string _title = "catalog";

    public CatalogViewModel(IRaxRowSource<CatalogRow, int> source, IRaxModelContext? context = null)
    {
        Rows = new(source, row => row.Id, new RaxQueryCollectionOptions { PageSize = 50, ModelContext = context });
        SortByIdCommand = ReactiveCommand.Create(() => Rows.SetQuery(Rows.Query.WithSort(new RaxSortKey("id", Descending: true))));
    }

    /// <summary>The catalog's rows.</summary>
    public RaxQueryCollection<CatalogRow, int> Rows { get; }

    public string Title
    {
        get => _title;
        set => this.RaiseAndSetIfChanged(ref _title, value);
    }

    public ReactiveCommand<ReactiveUI.Primitives.RxVoid, ReactiveUI.Primitives.RxVoid> SortByIdCommand { get; }
}

public sealed partial class CatalogWindow : RaxWindow<CatalogViewModel>;

// The CommunityToolkit flavor.
public sealed class ToolkitCatalogViewModel : ObservableObject
{
    public ToolkitCatalogViewModel(IRaxRowSource<CatalogRow, int> source, IRaxModelContext? context = null)
    {
        Rows = new(source, row => row.Id, new RaxQueryCollectionOptions { ModelContext = context });
        RefreshCommand = new RelayCommand(Rows.Refresh);
    }

    public RaxQueryCollection<CatalogRow, int> Rows { get; }

    public IRelayCommand RefreshCommand { get; }
}

public sealed partial class ToolkitCatalogWindow : RaxWindow<ToolkitCatalogViewModel>;

// A ViewModel that only holds a collection a test configured.
public sealed class CatalogHolder(RaxQueryCollection<CatalogRow, int> rows) : System.ComponentModel.INotifyPropertyChanged
{
    public RaxQueryCollection<CatalogRow, int> Rows { get; } = rows;
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

public sealed partial class CatalogHolderWindow : RaxWindow<CatalogHolder>;
