using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RunicArtifex.Application.Views;

namespace RunicArtifex.Application.Testing.Tests;

// A Window whose page stops being served after a call's reply (sdk#1511). The test passes the release, which disposes
// the Window's transport while the call runs: its route stays attached, so the reply still names a revision, and the
// driver's own snapshot after the reply finds no window, as when the window service released a Window that the call
// closed.
public sealed class ReleasedAfterReplyViewModel(Action release) : INotifyPropertyChanged
{
    private string _title = "";

    public string Title
    {
        get => _title;
        set
        {
            _title = value;
            PropertyChanged?.Invoke(this, new(nameof(Title)));
            release();
        }
    }

    public IAsyncRelayCommand CloseCommand { get; } = new AsyncRelayCommand(async () =>
    {
        await Task.Yield();
        release();
    });

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed partial class ReleasedAfterReplyWindow : RaxWindow<ReleasedAfterReplyViewModel>;
