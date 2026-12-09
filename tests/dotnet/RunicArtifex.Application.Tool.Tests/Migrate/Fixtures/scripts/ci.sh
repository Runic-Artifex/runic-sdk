#!/usr/bin/env bash
set -euo pipefail
# The former tool's package ID, its tool path's shim and its NuGet package folder; versions that exist only under the
# old IDs move to this release's.
dotnet tool install --tool-path tools dotnet-runic --version 0.24.0
tools/dotnet-runic doctor
"$HOME/.dotnet/tools/dotnet-runic" dev --no-window
ls ~/.nuget/packages/dotnet-runic/0.24.0/tools
ls ~/.nuget/packages/runic.desktop.nativeserver.static.${RID}/0.24.0
ls ~/.nuget/packages/runic.application.views/0.24.0 ~/.nuget/packages/runic.translations.build/0.16.0
dnx Runic.Create@0.24.0 --name Demo
dotnet new install Runic.Application.Templates::0.24.0
dotnet add package Runic.Desktop --version 0.24.0
dotnet tool update --global dotnet-runic-translations --version 0.7.0
cp bin/dotnet-runic.dll artifacts/
# Unclear or not the map's: reported.
which dotnet-runic
complete -C dotnet-runic dotnet-runic
echo "RUNIC.DESKTOP and RUNIC-DESKTOP"
grep -E 'Runic(Window|View)' -r src
