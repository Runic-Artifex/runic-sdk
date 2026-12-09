# RunicArtifex.Desktop.Kestrel

Serves [Runic Artifex Desktop](../RunicArtifex.Desktop/README.md) surfaces from ASP.NET Core Kestrel on a loopback port.

Since 0.15, `RunicArtifex.Desktop` carries no presentation server and no reference to the ASP.NET Core shared framework. A
Desktop application references one server package. New applications use the native server,
`RunicArtifex.Desktop.NativeServer`, which needs no ASP.NET Core at all and is the default from 1.0 on. This package is the
opt-in for an
application that uses ASP.NET Core itself:

```xml
<PackageReference Include="RunicArtifex.Desktop.Kestrel" Version="0.25.0" />
```

Without either, the build fails with [`RAXDESK004`](../../../docs/diagnostics.md#RAXDESK004).

With this package a framework-dependent application needs the ASP.NET Core runtime (`Microsoft.AspNetCore.App`) as
before. `RaxDesktopMinimalHost=true` builds the Kestrel host from the empty builder
([`RAXDESK001`](../../../docs/diagnostics.md#RAXDESK001)). `DesktopHostOptions.ConfigureServices` configures the
services of the ASP.NET Core host, which include configuration, the host environment and lifetime.

The package has no public API; referencing it is the whole opt-in. See
[Migrating to 1.0](../../../docs/migration-1.0.md) for applications from 0.14 and earlier.
