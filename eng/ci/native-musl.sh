#!/bin/sh
# The Native job's checks for a musl RID, inside the digest-pinned Alpine container
# that .github/workflows/ci.yml starts with `docker run` (GitHub cannot run
# JavaScript actions in an Alpine container on arm64 runners, so the host checks out
# and caches and this script does the rest). It installs the toolchain as root, then
# runs the checks as a user with the checkout owner's uid, as a desktop application
# runs. Locally, with rootless Podman (keep-id maps your uid into the container):
#
#   podman run --rm --init --userns=keep-id --user root --security-opt seccomp=unconfined \
#     --shm-size 1g -v "$PWD:$PWD" -w "$PWD" -e NUGET_PACKAGES="$PWD/.cache/nuget" \
#     <alpine image from ci.yml> sh eng/ci/native-musl.sh linux-musl-x64
#
# Runic Artifex Desktop bundles no Linux native library: it loads the distribution's GTK 3
# and WebKitGTK 4.1, so the checks use Alpine's packages. WebKit's bubblewrap
# sandbox stays enabled; the container runs without the default seccomp filter so
# bwrap can create its namespaces, and the script proves that before any window.
# Usage: native-musl.sh <linux-musl-x64|linux-musl-arm64>
set -eu
rid=${1:?usage: native-musl.sh <rid>}
case "$rid" in
  linux-musl-x64 | linux-musl-arm64) ;;
  *) echo "native-musl.sh: unknown RID $rid" >&2; exit 2 ;;
esac
step() { echo "::endgroup::"; echo "::group::$*"; }
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 CI=true GDK_BACKEND=x11

if [ "${2:-}" != --checks ]; then
echo "::group::Install Alpine packages"
grep PRETTY_NAME /etc/os-release
uname -m
retry() { n=0; until "$@"; do n=$((n + 1)); [ "$n" -lt 3 ] || return 1; sleep 10; done; }
retry apk add --no-cache \
  bash curl git jq icu-libs krb5-libs libgcc libstdc++ zlib \
  clang build-base zlib-dev \
  gtk+3.0 webkit2gtk-4.1 bubblewrap xvfb-run dbus dbus-x11 at-spi2-core mesa-dri-gallium mesa-gles font-dejavu su-exec

step "Install .NET"
# The SDK pinned in global.json and the .NET 10 SDK that setup-sdk installs beside it (its dotnet-version, eng/toolchain.mjs's
# dotnetSdk), whose runtime the repository's net10.0 projects run on (D088.1), into one directory, each verified against
# Microsoft's release metadata.
mkdir -p /usr/share/dotnet
for sdk in $(jq -r .sdk.version global.json) \
  $(sed -n 's/^ *dotnet-version: *\([0-9][0-9.]*\) *$/\1/p' .github/actions/setup-sdk/action.yml | sort -u); do
  file=$(curl -fsSL "https://builds.dotnet.microsoft.com/dotnet/release-metadata/${sdk%%.*}.0/releases.json" \
    | jq -c --arg sdk "$sdk" --arg rid "$rid" '[.releases[].sdks[]? | select(.version == $sdk) | .files[]
        | select(.rid == $rid and (.name | endswith(".tar.gz")))][0]')
  test "$file" != null
  work=$(mktemp -d)
  retry curl -fsSL -o "$work/dotnet.tar.gz" "$(echo "$file" | jq -r .url)"
  echo "$(echo "$file" | jq -r .hash)  $work/dotnet.tar.gz" | sha512sum -c -
  tar -xzf "$work/dotnet.tar.gz" -C /usr/share/dotnet
  rm -rf "$work"
done
ln -sf /usr/share/dotnet/dotnet /usr/local/bin/dotnet
dotnet --info | head -20

owner=$(stat -c %u .)
if [ "$owner" = 0 ]; then echo "native-musl.sh: the checkout must not be owned by root in the container; see the usage above." >&2; exit 2; fi
# Podman's keep-id adds a passwd entry for the uid; a docker run does not.
user=$(awk -F: -v uid="$owner" '$3 == uid { print $1; exit }' /etc/passwd)
if [ -z "$user" ]; then user=rax; adduser -D -H -u "$owner" "$user"; fi
home=$(mktemp -d)
chown "$owner" "$home"
echo "::endgroup::"
exec su-exec "$user" env HOME="$home" DOTNET_CLI_HOME="$home" sh "$0" "$rid" --checks
fi

echo "::group::Prove the WebKit sandbox can start as $(id -un)"
bwrap --unshare-user --unshare-net --ro-bind / / --proc /proc --dev /dev true

smoke=tests/native/RunicArtifex.Desktop.WebViewSmoke/bin/Release/net10.0/RunicArtifex.Desktop.WebViewSmoke.dll
aot="-c Release -r $rid --self-contained true -p:PublishAot=true -p:IlcTreatWarningsAsErrors=true"

step "Exercise the GTK 3 native window and event loop with JIT"
dotnet build tests/native/RunicArtifex.Desktop.WebViewSmoke -c Release
xvfb-run -a dotnet "$smoke"
xvfb-run -a dotnet "$smoke" --event-loop
# The glibc Linux jobs run the keyboard driver. Its zoom checks read devicePixelRatio, which
# includes the page zoom in Ubuntu's WebKitGTK 2.52 but not in Alpine's 2.48.

step "Exercise the GTK 3 native window with NativeAOT"
# shellcheck disable=SC2086
dotnet publish tests/native/RunicArtifex.Desktop.WebViewSmoke $aot -p:TrimmerSingleWarn=false -o artifacts/webview-aot
xvfb-run -a artifacts/webview-aot/RunicArtifex.Desktop.WebViewSmoke
xvfb-run -a artifacts/webview-aot/RunicArtifex.Desktop.WebViewSmoke --event-loop

step "Verify the native GTK clipboard and directory chooser with JIT"
dotnet build tests/dotnet/RunicArtifex.Platform.Linux.Tests -c Release -p:TreatWarningsAsErrors=true
linux_tests=tests/dotnet/RunicArtifex.Platform.Linux.Tests/bin/Release/net10.0/RunicArtifex.Platform.Linux.Tests.dll
xvfb-run -a dotnet "$linux_tests" --treenode-filter "/*/*/*/*[Category=Native]"
GSETTINGS_BACKEND=memory xvfb-run -a dotnet "$linux_tests" --treenode-filter "/*/*/*/*[Category=DirectoryNative]"
GSETTINGS_BACKEND=memory xvfb-run -a dotnet "$linux_tests" --treenode-filter "/*/*/*/*[Category=DirectoryLoopStopped]"

step "Verify the GTK clipboard with NativeAOT"
# shellcheck disable=SC2086
dotnet publish tests/dotnet/RunicArtifex.Platform.Linux.Tests $aot -p:TrimmerSingleWarn=false -o artifacts/clipboard-aot
artifacts/clipboard-aot/RunicArtifex.Platform.Linux.Tests
xvfb-run -a artifacts/clipboard-aot/RunicArtifex.Platform.Linux.Tests --treenode-filter "/*/*/*/*[Category=Native]"

step "Exercise the direct portal protocol with JIT and NativeAOT"
dbus-run-session -- dotnet run --project tests/dotnet/RunicArtifex.Platform.Linux.Portal.Tests -c Release -- --treenode-filter "/*/*/*/*[Category=DBus]"
# shellcheck disable=SC2086
dotnet publish tests/dotnet/RunicArtifex.Platform.Linux.Portal.Tests $aot -o artifacts/portal-aot
dbus-run-session -- artifacts/portal-aot/RunicArtifex.Platform.Linux.Portal.Tests
dbus-run-session -- artifacts/portal-aot/RunicArtifex.Platform.Linux.Portal.Tests --treenode-filter "/*/*/*/*[Category=DBus]"

step "Verify privileged actions and platform runtime conformance with NativeAOT"
# shellcheck disable=SC2086
dotnet publish tests/dotnet/RunicArtifex.Platform.Linux.Polkit.Tests -f net10.0 $aot -o artifacts/polkit-aot
artifacts/polkit-aot/RunicArtifex.Platform.Linux.Polkit.Tests
# shellcheck disable=SC2086
dotnet publish tests/dotnet/RunicArtifex.Platform.Runtime.Tests/RunicArtifex.Platform.Runtime.Tests.csproj $aot -o artifacts/platform-runtime-aot
artifacts/platform-runtime-aot/RunicArtifex.Platform.Runtime.Tests
echo "::endgroup::"
echo "Native checks passed on $rid."
