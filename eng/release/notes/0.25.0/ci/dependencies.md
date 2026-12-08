- **Development and CI dependencies refreshed (D088.5).** The workspace lock resolves `ws` 8.23.1 (GHSA-37g9-w4hg-h9qr,
  through happy-dom; development only), so the weekly `bun audit` passes again. The workflows take
  `actions/download-artifact` v8.0.2, `actions/upload-artifact` v7.0.2, `actions/setup-dotnet` v6.1.0,
  `actions/setup-node` v7.2.0 and `cachix/install-nix-action` v32.1.0 (Nix 2.36; it drops `x86_64-darwin`, which no job
  uses). The test and build tools move to TUnit 1.90.6, `Microsoft.Testing.Extensions.TrxReport` 2.5.3, CsWin32
  0.3.371 (a buffer whose rows point into it is a pointer parameter now, so the Windows service client passes its
  pinned buffer and size), JsonSchema.Net 9.7.1, Serilog 4.4.2 and `playwright-core` 1.65.2. A Vite 8.4 page writes an
  `html-proxy` script URL with `&amp;`, which the DevTools dock test now decodes before requesting it, as a browser does.
