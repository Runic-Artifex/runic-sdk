using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RunicArtifex.Application.Views;

namespace AotSize.Models;

// The types every fixture ViewModel shares, so that only the per-ViewModel cost of the Bridge grows with K.

// A row of the keyed collection.
public sealed record Row(int Id, string Label);

// The observed sub-object.
public sealed partial class Detail : ObservableObject
{
    [ObservableProperty] private string note = "";
}

// The input of the view request.
public sealed record FocusRow(int Id);

// The settable enum member.
public enum Priority { Low, Normal, High }

// The settable record member, whose fields the page writes one by one (field paths).
public sealed record Address(string Street, string City, int Zip);

// The content of each fixture ViewModel's Child slot (#1458): the shell and every fixture ViewModel implement it, so
// every slot admits all the others.
public interface IFixturePage : INotifyPropertyChanged;

// A page that every slot admits at every K, so that the shell's slot has content at K = 0 too.
public sealed partial class Leaf : ObservableObject, IFixturePage
{
    [ObservableProperty] private string label = "";
}

[RaxViewContract("Page")] public sealed partial class LeafPageView : RaxView<Leaf>;
