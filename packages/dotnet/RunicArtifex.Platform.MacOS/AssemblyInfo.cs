using System.Runtime.CompilerServices;
[assembly: InternalsVisibleTo("RunicArtifex.Platform.Runtime.Tests")]
[assembly: InternalsVisibleTo("RunicArtifex.Platform.MacOS.Tests")]
// DesktopPlatformServices creates each window's services and presentation, which are not public API.
[assembly: InternalsVisibleTo("RunicArtifex.Application.Views.Desktop")]
