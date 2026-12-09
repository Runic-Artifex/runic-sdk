#!/usr/bin/env bash
set -euo pipefail
# The former tool's package ID, its tool path's shim and its NuGet package folder; versions that exist only under the
# old IDs move to this release's.
dotnet tool install --tool-path tools RunicArtifex.Tool --version 0.25.0
tools/rax doctor
"$HOME/.dotnet/tools/rax" dev --no-window
ls ~/.nuget/packages/runicartifex.tool/0.25.0/tools
ls ~/.nuget/packages/runicartifex.desktop.nativeserver.static.${RID}/0.25.0
ls ~/.nuget/packages/runicartifex.application.views/0.25.0 ~/.nuget/packages/runicartifex.translations.build/0.17.0
dnx RunicArtifex.Create@0.25.0 --name Demo
dotnet new install RunicArtifex.Application.Templates::0.25.0
dotnet add package RunicArtifex.Desktop --version 0.25.0
dotnet tool update --global RunicArtifex.Translations.Tool --version 0.17.0
cp bin/RunicArtifex.Tool.dll artifacts/
# Unclear or not the map's: reported.
which dotnet-runic
complete -C dotnet-runic dotnet-runic
echo "RUNIC.DESKTOP and RUNIC-DESKTOP"
grep -E 'Runic(Window|View)' -r src
