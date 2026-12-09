using RunicArtifex.Application.Views;

namespace SharedUi;

// The library declares the Views of its ViewModels, so it owns their generated TypeScript. Applications that map
// this assembly (RaxApplicationFrontendClientModule) declare none of their own.
public sealed partial class AboutView : RaxView<AboutViewModel>;
public sealed partial class SupportView : RaxView<SupportViewModel>;
