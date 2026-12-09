using System.Runtime.CompilerServices;
// The providers and the Desktop host share the presentation lifetime, validation and settings helpers, which are not
// public API. Each references this package with the exact version of its release.
[assembly: InternalsVisibleTo("RunicArtifex.Platform.MacOS")]
// The Windows volume provider shares the volume watch (VolumeTracking) with macOS.
[assembly: InternalsVisibleTo("RunicArtifex.Platform.Windows")]
[assembly: InternalsVisibleTo("RunicArtifex.Platform.Linux")]
[assembly: InternalsVisibleTo("RunicArtifex.Platform.Linux.Portal")]
[assembly: InternalsVisibleTo("RunicArtifex.Platform.Linux.Gtk4")]
[assembly: InternalsVisibleTo("RunicArtifex.Application.Views.Desktop")]
// The CS-WebUI window services wrap unowned file dialogs in a window's presentation (PresentationFiles); packing pins the
// exact version.
[assembly: InternalsVisibleTo("RunicArtifex.Application.Views.CsWebUi")]
[assembly: InternalsVisibleTo("RunicArtifex.Platform.Runtime.Tests")]
[assembly: InternalsVisibleTo("RunicArtifex.Platform.Linux.Tests")]
[assembly: InternalsVisibleTo("RunicArtifex.Platform.Linux.Portal.Tests")]
[assembly: InternalsVisibleTo("RunicArtifex.Desktop.WebViewSmoke")]
[assembly: InternalsVisibleTo("RunicArtifex.Desktop.Gtk4.Smoke")]
