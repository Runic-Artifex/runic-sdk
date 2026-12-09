# SDK examples packaged with buildRunicArtifexApplication from this checkout. They reference the SDK's projects, so
# their source is the SDK tree and their NuGet packages come from its lock files.
{ pkgs, runic-artifex }:
let
  inherit (pkgs) lib;
  # The SDK tree's global.json pins the .NET SDK without roll-forward, so build with the repository's toolchain.
  inherit (import ./toolchain { inherit pkgs; }) dotnet-sdk;
  root = ../.;
  sdkSource =
    extra:
    lib.fileset.toSource {
      inherit root;
      fileset = lib.fileset.unions (
        [
          ../Directory.Build.props
          ../Directory.Build.targets
          ../Directory.Packages.props
          ../global.json
          ../NuGet.config
          ../eng/Versions.props
          ../eng/build
          ../packages/dotnet
          ../tools/RunicArtifex.Application.Views.Codegen
          # The TypeScript emitter that the generator's build bundles with Bun (codegen/index.js); it imports nothing
          # outside this directory.
          ../packages/web/views/src/codegen
          ../tools/RunicArtifex.Application.Views.Codegen.ReactiveUI
          ../tools/RunicArtifex.Application.Views.Codegen.Toolkit
          ../examples/Directory.Build.props
          ../examples/Directory.Build.targets
          ../examples/Directory.Packages.props
          ../examples/NuGet.config
        ]
        ++ extra
      );
    };
  # Every SDK package's lock file except RunicArtifex.Application.Views.Translations': it is the only one with Runic Artifex
  # Translations, which no example here uses and which releases on its own. A train builds the SDK against a Translations
  # release before nuget.org has it (eng/train/README.md, "Train feed"), and these fetches come from nuget.org.
  sdkLockFiles =
    lib.filter lib.pathExists (
      map (name: ../packages/dotnet/${name}/packages.lock.json) (
        lib.filter (name: name != "RunicArtifex.Application.Views.Translations") (
          lib.attrNames (builtins.readDir ../packages/dotnet)
        )
      )
    )
    ++ [
      ../tools/RunicArtifex.Application.Views.Codegen/packages.lock.json
      ../tools/RunicArtifex.Application.Views.Codegen.ReactiveUI/packages.lock.json
      ../tools/RunicArtifex.Application.Views.Codegen.Toolkit/packages.lock.json
    ];

  # The SDK's projects also target net10.0-windows and net11.0-windows (#1460), whose targeting packs the .NET SDK does
  # not include.
  windowsTargetingPack = [
    (pkgs.dotnetCorePackages.fetchNupkg {
      pname = "Microsoft.WindowsDesktop.App.Ref";
      version = "10.0.15";
      hash = "sha256-ZIUX1yp3K8RhviXvY3u6PGid5Cbvcfc8/0tMHNY6d6Y=";
    })
    (pkgs.dotnetCorePackages.fetchNupkg {
      pname = "Microsoft.WindowsDesktop.App.Ref";
      version = "11.0.0";
      hash = "sha256-bsnrr8g3baBDxnplSbOieVJS0egB6j8gAvlfuM5aFTs=";
    })
  ];

  # The examples' pages import @runic-artifex/views from the SDK's Bun workspace; here it is built from source.
  views = pkgs.stdenvNoCC.mkDerivation {
    pname = "runic-artifex-views";
    version = (lib.importJSON ../packages/web/views/package.json).version;
    src = lib.fileset.toSource {
      root = ../packages/web/views;
      fileset = lib.fileset.unions [
        ../packages/web/views/package.json
        ../packages/web/views/tsconfig.json
        ../packages/web/views/tsconfig.build.json
        ../packages/web/views/src
      ];
    };
    nativeBuildInputs = [ pkgs.typescript ];
    buildPhase = ''
      runHook preBuild
      tsc -p tsconfig.build.json
      runHook postBuild
    '';
    installPhase = ''
      runHook preInstall
      mkdir -p $out/node_modules/@runic-artifex/views
      cp -r package.json dist $out/node_modules/@runic-artifex/views/
      runHook postInstall
    '';
  };

  statusIcon =
    {
      nativeAot,
      nativeServer ? false,
    }:
    runic-artifex.buildRunicArtifexApplication pkgs (
      {
        pname = "runic-artifex-status-icon${lib.optionalString nativeServer "-native-server"}${lib.optionalString nativeAot "-aot"}";
        version = "0.0.0";
        src = sdkSource [ ../examples/status-icon ];
        projectFile = "examples/status-icon/StatusIconSample.csproj";
        nugetLockFiles = sdkLockFiles ++ [ ../examples/status-icon/packages.lock.json ];
        nugetDeps = windowsTargetingPack;
        inherit dotnet-sdk;
        # The SDK's lock files are restored without a runtime identifier; CI restores them in locked mode.
        nugetLockedMode = false;
        # Package validation would download each project's last published package.
        dotnetFlags = [
          "-p:EnablePackageValidation=false"
        ]
        # The native Desktop server, from source (nix/runic-artifex-server.nix): no ASP.NET Core.
        ++ lib.optional nativeServer "-p:RaxDesktopServer=Native";
        inherit nativeServer;
        frontend = {
          packageManager = "bun";
          nodeModules = views;
        };
        inherit nativeAot;
        executables = [ "StatusIconSample" ];
        desktopItems = [
          (pkgs.makeDesktopItem {
            name = "dev.rax.examples.StatusIcon";
            desktopName = "Status icon sample";
            exec = "StatusIconSample";
            icon = "dev.rax.examples.StatusIcon";
            categories = [ "Utility" ];
          })
        ];
        icons."512x512" = ../eng/branding/desktop/icon.png;
        iconName = "dev.rax.examples.StatusIcon";
        meta.mainProgram = "StatusIconSample";
      }
    );

  # Both sides of a privileged action, from tests/native: its policy names the installed program.
  privilegedSmoke = runic-artifex.buildRunicArtifexApplication pkgs {
    pname = "runic-artifex-privileged-smoke";
    version = "0.0.0";
    src = sdkSource [ ../tests/native/RunicArtifex.Privileged.Smoke ];
    projectFile = "tests/native/RunicArtifex.Privileged.Smoke/RunicArtifex.Privileged.Smoke.csproj";
    nugetLockFiles = sdkLockFiles ++ [ ../tests/native/RunicArtifex.Privileged.Smoke/packages.lock.json ];
    nugetDeps = windowsTargetingPack;
    inherit dotnet-sdk;
    nugetLockedMode = false;
    dotnetFlags = [ "-p:EnablePackageValidation=false" ];
    host = null;
    nativeAot = true;
    executables = [ "RunicArtifex.Privileged.Smoke" ];
    # The smoke's Program property; an application writes $(RaxApplicationInstallPrefix)/bin/<name> itself.
    preConfigure = ''
      export RaxPrivilegedSmokeProgram=$out/bin/RunicArtifex.Privileged.Smoke
    '';
    meta.mainProgram = "RunicArtifex.Privileged.Smoke";
  };
in
{
  status-icon = statusIcon { nativeAot = false; };
  status-icon-aot = statusIcon { nativeAot = true; };
  status-icon-native-server = statusIcon {
    nativeAot = false;
    nativeServer = true;
  };
  status-icon-native-server-aot = statusIcon {
    nativeAot = true;
    nativeServer = true;
  };
  privileged-smoke = privilegedSmoke;
}
