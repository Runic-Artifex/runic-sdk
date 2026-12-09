using RunicArtifex.Application.Views;
#if (viewModels == "reactiveui")
using RunicArtifex.Application.Views.ReactiveUI;
#endif

namespace RaxWindowApp;

// The build generates a typed TypeScript client for each Window and View
// declared here. AddRaxViews() registers the Views for dependency injection.
// The same Window declaration opens on Runic Artifex Desktop and CS-WebUI.
public sealed partial class WorkspaceWindow : RaxWindow<WorkspaceViewModel>;

#if (viewModels == "reactiveui")
public sealed partial class WelcomeView : ReactiveRaxView<WelcomeViewModel>;
public sealed partial class CounterView : ReactiveRaxView<CounterViewModel>;
#else
public sealed partial class WelcomeView : RaxView<WelcomeViewModel>;
public sealed partial class CounterView : RaxView<CounterViewModel>;
#endif
