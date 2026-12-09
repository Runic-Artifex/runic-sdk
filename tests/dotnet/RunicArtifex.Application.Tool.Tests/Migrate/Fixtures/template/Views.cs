using Runic.Application.Views;
using Runic.Application.Views.ReactiveUI;

namespace Notes;

// The build generates a typed TypeScript client for each Window and View
// declared here. AddRunicViews() registers the Views for dependency injection.
// The same Window declaration opens on Runic Desktop and CS-WebUI.
public sealed partial class WorkspaceWindow : RunicWindow<WorkspaceViewModel>;

public sealed partial class WelcomeView : ReactiveRunicView<WelcomeViewModel>;
public sealed partial class CounterView : ReactiveRunicView<CounterViewModel>;
