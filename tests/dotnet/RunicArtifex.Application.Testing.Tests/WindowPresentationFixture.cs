using System.ComponentModel;
using RunicArtifex.Application.Views;
using RunicArtifex.Navigation;

namespace RunicArtifex.Application.Testing.Tests;

// B1: a ViewModel that takes its Window's presentation and records each activity change with whether it ran in a turn.
public sealed class WindowPresentationViewModel : INotifyPropertyChanged
{
    private readonly List<(RaxWindowActivity Activity, bool InTurn)> _changes = [];

    public WindowPresentationViewModel(IRaxWindowPresentation window)
    {
        Window = window;
        window.ActivityChanged += (_, args) =>
        {
            lock (_changes) _changes.Add((args.Activity, RaxModelContext.Current is not null));
        };
    }

    [RaxIgnore]
    public IRaxWindowPresentation Window { get; }

    public string Title { get; } = "presentation";

    [RaxIgnore]
    public IReadOnlyList<(RaxWindowActivity Activity, bool InTurn)> Changes
    {
        get { lock (_changes) return [.. _changes]; }
    }

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

public sealed partial class WindowPresentationWindow : RaxWindow<WindowPresentationViewModel>;
