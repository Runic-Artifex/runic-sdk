#!/usr/bin/env bash
# Installs the probe's rpm from dotnet rax package rpm (built on Ubuntu) in the digest-pinned Fedora container that
# .github/workflows/ci.yml starts, and opens it with its URL scheme. dnf resolves the package's only requirement,
# WebKitGTK (AutoReqProv is off, because the NativeAOT binary loads GTK with dlopen), from Fedora's repositories. The
# download is time-limited and cached as in eng/ci/real-portal.sh (eng/ci/README.md, "Fedora packages"). With a third
# argument, the rpm of an earlier version under a former package name, which owns the same files, is installed first;
# the probe's rpm obsoletes it (RaxPackageFormerNames, sdk#1506), so dnf replaces it. Locally:
#
#   podman run --rm --init -v "$PWD:$PWD" -w "$PWD" <FEDORA_IMAGE from ci.yml> \
#     bash eng/ci/packaging-rpm.sh artifacts/package/rpm/runicartifex.packaging.probe-1.2.3-1.x86_64.rpm \
#     "rax-packaging-probe://receipt?path=$(node -p 'encodeURIComponent(process.argv[1])' "$PWD/receipt.json")" \
#     artifacts/package/rpm-former/rax-packaging-probe-former-1.2.2-1.x86_64.rpm
#
# Usage: packaging-rpm.sh <rpm> <URL to open> [<rpm of a former package name>]
set -euo pipefail
dir=$(cd "$(dirname "$0")" && pwd)
test $# -eq 2 || test $# -eq 3 || { echo "usage: packaging-rpm.sh <rpm> <URL to open> [<rpm of a former package name>]" >&2; exit 2; }
rpm=$(realpath "$1") url=$2 former=${3:+$(realpath "$3")}
executable=/usr/lib/org.rax.tests.PackagingProbe/RunicArtifex.Packaging.Probe
grep PRETTY_NAME /etc/os-release

cache=/var/cache/libdnf5
dnf=(dnf -y --disablerepo=fedora-cisco-openh264 --setopt=install_weak_deps=False --setopt=keepcache=True
  --setopt=timeout=30 --setopt=minrate=100k)
echo "::group::Install the rpm and WebKitGTK"
echo "Package cache: $(find "$cache" -name '*.rpm' 2>/dev/null | wc -l) packages"
downloaded=false
for limit in 150 180; do
  if "$dir/retry.sh" 1 "$limit" "${dnf[@]}" install --downloadonly "$rpm"; then downloaded=true; break; fi
done
if [ "$downloaded" != true ] && "${dnf[@]}" --cacheonly install --downloadonly "$rpm"; then
  downloaded=true
  echo "::warning title=Fedora mirrors unusable::Installing WebKitGTK from the package cache"
fi
if [ "$downloaded" != true ]; then
  echo "::error title=Fedora packages could not be downloaded::The rpm's dependencies could not be downloaded."
  exit 1
fi
if [ -n "$former" ]; then
  # The former package requires the same WebKitGTK, so it installs from the packages downloaded for the probe's rpm.
  former_name=$(rpm -qp --qf '%{NAME}' "$former")
  "$dir/retry.sh" 1 300 "${dnf[@]}" --cacheonly install "$former"
  test "$(rpm -qf --qf '%{NAME}\n' "$executable")" = "$former_name"
fi
"$dir/retry.sh" 1 300 "${dnf[@]}" --cacheonly install "$rpm"
# The cache keeps the installed versions only, and not dnf's solv files.
installed=$(rpm -qa --qf '%{NAME}-%{VERSION}-%{RELEASE}.%{ARCH}.rpm\n')
find "$cache" -name '*.rpm' 2>/dev/null | while read -r file; do
  grep -qxF "$(basename "$file")" <<<"$installed" || rm -f "$file"
done
rm -rf "$cache"/*/solv
echo "::endgroup::"

rpm -q webkit2gtk4.1 gtk3
name=$(rpm -qp --qf '%{NAME}' "$rpm")
# The application, its link on PATH and its desktop integration.
rpm -ql "$name" | grep -qx "$executable"
if [ -n "$former" ]; then
  # dnf replaced the former package: it is gone, and the probe's package alone owns the files.
  if rpm -q "$former_name"; then exit 1; fi
  test "$(rpm -qf --qf '%{NAME}\n' "$executable")" = "$name"
fi
test -L /usr/bin/RunicArtifex.Packaging.Probe
entry=/usr/share/applications/org.rax.tests.PackagingProbe.desktop
grep -qx 'MimeType=x-scheme-handler/rax-packaging-probe;application/x-packagingprobe-raxprobe;' "$entry"
grep -qx 'Exec=/usr/bin/RunicArtifex.Packaging.Probe' /usr/share/dbus-1/services/org.rax.tests.PackagingProbe.service
grep -q 'glob pattern="\*.raxprobe"' /usr/share/mime/packages/org.rax.tests.PackagingProbe.xml
# Opened through its URL scheme as the desktop does: the entry's Exec with the URL for %U.
RunicArtifex.Packaging.Probe "$url"
