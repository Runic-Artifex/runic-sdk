#!/usr/bin/env bash
set -euo pipefail
dotnet tool restore
dotnet rax doctor --format json
dotnet tool run rax dev --no-window
dotnet rax translations compile
rax-translations compile translations/rax.json
dnx RunicArtifex.Create --name Demo
dotnet new install RunicArtifex.Application.Templates
dotnet new rax-app -n Demo
dotnet new rax-view -n Settings
dotnet build -p:RaxApplicationFrontendBuildEnabled=false
open obj/rax/dev-browser.html
