using Runic.Application.Views;
using Runic.Application.Views.ReactiveUI;

namespace App;

// The build generates a typed TypeScript client for this declaration, in the frontend's src/generated folder.
// A Window or another View shows it from a ViewModel property; AddRunicViews() registers it.
public sealed partial class SampleView : ReactiveRunicView<SampleViewModel>;
