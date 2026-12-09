using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.ReactiveUI;

namespace App;

// The build generates a typed TypeScript client for this declaration, in the frontend's src/generated folder.
// A Window or another View shows it from a ViewModel property; AddRaxViews() registers it.
public sealed partial class SampleView : ReactiveRaxView<SampleViewModel>;
