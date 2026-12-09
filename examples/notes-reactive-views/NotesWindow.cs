using CsWebUi;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.CsWebUi;

namespace NotesReactiveViews;

public sealed partial class NotesWindow : RaxWindow<ShellViewModel>
{
    // This example runs on CS-WebUI only: its server and development modes use the native window.
    public WebUiWindow NativeWindow => ((CsWebUiBridgeWindow<ShellViewModel>)Host).Window;
}
