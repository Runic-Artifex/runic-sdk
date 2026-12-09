- **Linux: desktop and autostart entries that 0.24 wrote stay the application's own.** From this release, run-time
  open registration marks its desktop entry and MIME definition `X-Rax-Registered`, and login startup marks its
  autostart entry `X-Rax-Application`. An entry or definition that a 0.24 application marked with the former
  spelling, `X-Runic-Registered` or `X-Runic-Application`, is recognised as the application's own through 1.0.x <!-- rax-rename: keep -->
  (D098.1): registering or enabling again replaces it with one in the new form, and unregistering or disabling removes
  it, instead of reporting a conflict or leaving it behind. Only the new marker is written. See
  [Login startup](../../../packages/dotnet/RunicArtifex.Platform.Linux.Portal/README.md#login-startup) and
  [Registration and D-Bus activation](../../../packages/dotnet/RunicArtifex.Platform.Linux.Portal/README.md#registration-and-d-bus-activation).
