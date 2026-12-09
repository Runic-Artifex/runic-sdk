- **Views protocol 5 (D079.27).** The rename raises the Views protocol from 4 to 5 once: `BridgeProtocol.Version` and
  `@runic-artifex/views`' `hello` say `5`, and a client and a producer of different versions don't connect, as
  before ([Versions and compatibility](../../../specs/application/README.md#versions-and-compatibility)). The producer
  is named `RunicArtifex.Application.Views`, host-service routes start with `rax.`, the page's host bridge is
  `__raxBridge` and uploads go to `/_rax/upload` with `X-Rax-Upload-*` headers. The interaction member `ownerEpoch` is
  `ownerSequence`, the name of what it is: a counter of a presentation's `interaction` pushes. Move the NuGet and npm
  packages of an application to 0.25.0 together, as every release requires; a page built with 0.24 reports the
  version mismatch. A test or tool that writes Views messages itself, such as a hand-written `hello`, sends
  `"protocol":5` and reads `ownerSequence`.
