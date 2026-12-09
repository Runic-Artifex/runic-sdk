using RunicArtifex.Application.Views;
#if (viewModels == "reactiveui" && !window)
using RunicArtifex.Application.Views.ReactiveUI;
#endif

namespace RaxViewNamespace;

// The build generates a typed TypeScript client for this declaration, in the frontend's src/generated folder.
#if (window)
// A host opens it with OpenWindowAsync<SampleWindow>(); the generated AddRaxViews() registers its Bridge.
public sealed partial class SampleWindow : RaxWindow<SampleViewModel>;
#elif (viewModels == "reactiveui")
// A Window or another View shows it from a ViewModel property; AddRaxViews() registers it.
public sealed partial class SampleView : ReactiveRaxView<SampleViewModel>;
#else
// A Window or another View shows it from a ViewModel property; AddRaxViews() registers it.
public sealed partial class SampleView : RaxView<SampleViewModel>;
#endif
