using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
[assembly: SupportedOSPlatform("linux")]
// The package has no public API: RunicArtifex.Application.Views.Desktop selects its GTK 3 window services.
[assembly: InternalsVisibleTo("RunicArtifex.Application.Views.Desktop")]
[assembly: InternalsVisibleTo("RunicArtifex.Platform.Runtime.Tests")]
[assembly: InternalsVisibleTo("RunicArtifex.Platform.Linux.Tests")]
