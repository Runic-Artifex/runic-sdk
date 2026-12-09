using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using CommunityToolkit.Mvvm.ComponentModel;
using ReactiveUI;
using ReactiveUI.Validation.Extensions;
using ReactiveUI.Validation.Helpers;
using RunicArtifex.Application.Views;

namespace RunicArtifex.Application.Testing.Tests;

// 0.16 C4 (field-paths/1): an invoice with an address and editable lines. Rows are immutable records; a line reports
// its own errors, so cells' errors work with any MVVM flavor.
public sealed record PathAddress([property: Required, MaxLength(40)] string Street, string City, PathGeo? Geo = null);

public sealed record PathGeo(double Lat, double Lng);

public sealed record PathLine(int Id, string Product, int Quantity, decimal Price) : INotifyDataErrorInfo
{
    // Not on the wire: a cell write keeps it.
    [RaxIgnore]
    public long DatabaseId { get; init; }

    public const string QuantityTooSmall = "Quantity must be at least 1.";

    [RaxIgnore]
    public bool HasErrors => Quantity < 1;

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged { add { } remove { } }

    public IEnumerable GetErrors(string? propertyName) =>
        Quantity < 1 && propertyName is nameof(Quantity) ? new[] { QuantityTooSmall } : Array.Empty<string>();
}

// The CommunityToolkit flavor: an ObservableObject whose row editor recomputes the total.
public sealed partial class PathInvoiceViewModel : ObservableObject
{
    public const string NegativePrice = "The price must not be negative.";
    public const string Exploded = "The editor failed after it changed the row.";

    [ObservableProperty]
    public partial PathAddress Address { get; set; } = new("", "Bern");

    [RaxCollection(nameof(PathLine.Id))]
    public ObservableCollection<PathLine> Lines { get; } = [new(1, "Pens", 2, 1.50m), new(2, "Ink", 1, 4.00m)];

    [ObservableProperty]
    public partial decimal Total { get; set; } = 7.00m;

    // The edits the editor received.
    [RaxIgnore]
    public List<RaxRowEdit> Edits { get; } = [];

    // Updates for the rows reach the page by Lines' replace and the total by its notification. A quantity of 0 also
    // clears the price (a neighbour cell); the product "explode" changes the row and then fails; "remove" removes it.
    [RaxRowEditor]
    internal void UpdateLine(int id, PathLine line, RaxRowEdit edit)
    {
        Edits.Add(edit);
        if (line.Price < 0) throw new ArgumentException(NegativePrice);
        var index = Lines.IndexOf(Lines.Single(existing => existing.Id == id));
        if (line.Product == "remove")
        {
            Lines.RemoveAt(index);
            return;
        }
        Lines[index] = line with { Product = line.Product.Trim(), Price = line.Quantity == 0 ? 0 : line.Price };
        if (line.Product == "explode") throw new InvalidOperationException(Exploded);
        Total = Lines.Sum(item => item.Quantity * item.Price);
    }
}

public sealed partial class PathInvoiceWindow : RaxWindow<PathInvoiceViewModel>;

// The ReactiveUI flavor: a mutable address with its own ReactiveUI.Validation rule, which a path write rebuilds.
public sealed class ReactivePathAddress : ReactiveValidationObject
{
    public const string StreetRequired = "Street is required.";

    public ReactivePathAddress() => this.ValidationRule(address => address.Street, street => !string.IsNullOrWhiteSpace(street), StreetRequired);

    public string Street { get; set => this.RaiseAndSetIfChanged(ref field, value); } = "";
    public string City { get; set => this.RaiseAndSetIfChanged(ref field, value); } = "";
}

// Rows checked as a whole (RaxRowConflicts.Row), and a sealed class row copied with its copy constructor.
public sealed class PathTask
{
    public PathTask() { }
    public PathTask(PathTask other)
    {
        Id = other.Id;
        Title = other.Title;
        Owner = other.Owner;
        Secret = other.Secret;
    }

    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Owner { get; set; } = "";
    [RaxIgnore]
    public string Secret { get; set; } = "";
    [RaxNoField]
    public string Status { get; set; } = "open";
}

public sealed class PathTasksViewModel : INotifyPropertyChanged
{
    [RaxCollection(nameof(PathTask.Id))]
    public ObservableCollection<PathTask> Tasks { get; } = [new() { Id = 1, Title = "Pen", Owner = "a", Secret = "s1" }];

    [RaxRowEditor(Conflicts = RaxRowConflicts.Row)]
    public void UpdateTask(int id, PathTask task) => Tasks[Tasks.IndexOf(Tasks.Single(existing => existing.Id == id))] = task;

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

public sealed partial class PathTasksWindow : RaxWindow<PathTasksViewModel>;

public sealed class ReactivePathInvoiceViewModel : ReactiveValidationObject
{
    public ReactivePathAddress Address { get; set => this.RaiseAndSetIfChanged(ref field, value); } = new();

    [RaxCollection(nameof(PathLine.Id))]
    public ObservableCollection<PathLine> Lines { get; } = [new(1, "Pens", 2, 1.50m)];

    [RaxRowEditor(nameof(Lines))]
    public void ReplaceLine(int id, PathLine line) => Lines[Lines.IndexOf(Lines.Single(existing => existing.Id == id))] = line;
}

public sealed partial class ReactivePathInvoiceWindow : RaxWindow<ReactivePathInvoiceViewModel>;

// A View whose only fields are row cells: no settable member, so no checked field of its own.
public sealed class PathRowsViewModel : INotifyPropertyChanged
{
    [RaxCollection(nameof(PathLine.Id))]
    public ObservableCollection<PathLine> Lines { get; } = [new(1, "Pens", 2, 1.50m)];

    [RaxRowEditor]
    public void UpdateLine(int id, PathLine line) => Lines[Lines.IndexOf(Lines.Single(existing => existing.Id == id))] = line;

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

public sealed partial class PathRowsWindow : RaxWindow<PathRowsViewModel>;

// sdk#1391: rows that hold blobs. A blob member is never a field path, since the page never sends a blob
// (blobs/1); a member of an object that holds a blob still is, because the copy of the object keeps the blob. A sealed
// class that is copied through its wire form cannot copy a blob, so its rows have no field paths.
public sealed record PathFrame(string Color, RaxBlob? Mat);

public sealed record PathPicture(int Id, string Caption, RaxBlob Image, PathFrame Frame);

public sealed class PathSticker
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
    public RaxBlob? Image { get; set; }
}

public sealed class PathGalleryViewModel : INotifyPropertyChanged
{
    [RaxCollection(nameof(PathPicture.Id))]
    public ObservableCollection<PathPicture> Pictures { get; } =
    [
        new(1, "Lake", RaxBlob.FromBytes("lake"u8.ToArray(), "image/png", "lake.png"), new("oak", null)),
    ];

    [RaxCollection(nameof(PathSticker.Id))]
    public ObservableCollection<PathSticker> Stickers { get; } = [new() { Id = 1, Label = "Star" }];

    [RaxRowEditor]
    public void UpdatePicture(int id, PathPicture picture) =>
        Pictures[Pictures.IndexOf(Pictures.Single(existing => existing.Id == id))] = picture;

    [RaxRowEditor]
    public void UpdateSticker(int id, PathSticker sticker) =>
        Stickers[Stickers.IndexOf(Stickers.Single(existing => existing.Id == id))] = sticker;

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

public sealed partial class PathGalleryWindow : RaxWindow<PathGalleryViewModel>;
