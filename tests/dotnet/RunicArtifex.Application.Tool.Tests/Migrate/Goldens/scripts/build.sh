#!/usr/bin/env bash
set -euo pipefail
dotnet tool restore
dotnet runic doctor --format json
dotnet tool run dotnet-runic dev --no-window
dotnet runic translations compile
runic-translations compile translations/runic.json
dnx Runic.Create --name Demo
dotnet new install Runic.Application.Templates
dotnet new runic-app -n Demo
dotnet new runic-view -n Settings
dotnet build -p:RunicApplicationFrontendBuildEnabled=false
open obj/runic/dev-browser.html
