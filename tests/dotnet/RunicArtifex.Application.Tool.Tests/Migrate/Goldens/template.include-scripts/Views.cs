using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.ReactiveUI;

namespace Notes;

// The build generates a typed TypeScript client for each Window and View
// declared here. AddRaxViews() registers the Views for dependency injection.
// The same Window declaration opens on Runic Desktop and CS-WebUI.
public sealed partial class WorkspaceWindow : RaxWindow<WorkspaceViewModel>;

public sealed partial class WelcomeView : ReactiveRaxView<WelcomeViewModel>;
public sealed partial class CounterView : ReactiveRaxView<CounterViewModel>;
