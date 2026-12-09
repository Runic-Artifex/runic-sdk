using RunicArtifex.Application.Views;
#if (viewModels == "reactiveui")
using RunicArtifex.Application.Views.ReactiveUI;
#endif

namespace RaxCoreNamespace;

// The library declares the View of its ViewModel, so its build owns the TypeScript client: it writes it into
// Frontend/src/generated, the ./generated export of the library's frontend package. An application that presents an
// AboutViewModel registers this View with its own AddRaxViews() and imports the client from the package.
#if (viewModels == "reactiveui")
public sealed partial class AboutView : ReactiveRaxView<AboutViewModel>;
#else
public sealed partial class AboutView : RaxView<AboutViewModel>;
#endif
