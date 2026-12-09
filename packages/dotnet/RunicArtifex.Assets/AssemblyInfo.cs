using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("RunicArtifex.Assets.Packer")]
[assembly: InternalsVisibleTo("RunicArtifex.Assets.Tests")]
// dotnet rax assets pack compiles the packer's command source and ships this assembly with it.
[assembly: InternalsVisibleTo("RunicArtifex.Tool")]
