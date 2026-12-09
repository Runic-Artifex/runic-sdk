using System.ComponentModel;
using RunicArtifex.Application.Views;

namespace RunicArtifex.Application.Testing.Tests;

public sealed record WindowParameterRequest(string Title);

// A Window whose ViewModel takes the parameter its open handed to its scope.
public sealed class WindowParameterViewModel(IRaxWindowParameter<WindowParameterRequest> request) : INotifyPropertyChanged
{
    public string Title { get; } = request.Value.Title;

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

public sealed partial class WindowParameterWindow : RaxWindow<WindowParameterViewModel>;
