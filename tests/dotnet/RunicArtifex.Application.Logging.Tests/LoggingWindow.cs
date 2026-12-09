using System.ComponentModel;
using RunicArtifex.Application.Views;

namespace RunicArtifex.Application.Logging.Tests;

// The application's one Window. It guards its close, which a serve-only surface cannot honor, so opening it logs
// the Views event 1053 (WindowCloseGuardUnavailable).
public sealed partial class LoggingWindow : RaxWindow<LoggingViewModel>
{
    public LoggingWindow() => GuardClose = true;
}

// A second Window, which the application opens after the first with RAX_TEST_SECOND_WINDOW=1, so a serve-only
// test sees two URLs and their Window types.
public sealed partial class SecondLoggingWindow : RaxWindow<SecondLoggingViewModel>;

public sealed class LoggingViewModel : INotifyPropertyChanged
{
    public string Title { get; set; } = "Logging";

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}

public sealed class SecondLoggingViewModel : INotifyPropertyChanged
{
    public string Title { get; set; } = "Second";

    public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
}
