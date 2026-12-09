#!/usr/bin/env bash
# Run only inside a disposable Runic Artifex test container with GNOME Platform 50 installed.
set -euo pipefail
binary=$(realpath "${1:?Pass the portable test executable}")
backend=${2:-wayland}
case "$backend" in wayland|x11) ;; *) echo "Unsupported test backend: $backend" >&2; exit 2 ;; esac
root="$HOME/.cache/rax-gtk4-flatpak"
mkdir -p "$root" "$HOME/rax-sandbox-inputs"
app=$(mktemp -d "$root/build.XXXXXX")
trap 'rm -rf "$app"' EXIT
mkdir -p "$app/files/bin" "$app/files/lib/rax" "$app/files/share/applications"
cp "$binary" "$app/files/lib/rax/RunicArtifex.Desktop.Gtk4.Smoke"
chmod +x "$app/files/lib/rax/RunicArtifex.Desktop.Gtk4.Smoke"
printf '%s\n' 'Runic granted sandbox document.' > "$HOME/rax-sandbox-inputs/granted.txt"
printf '%s\n' 'Runic private sibling; must not be readable.' > "$HOME/rax-sandbox-inputs/private.txt"
printf '%s\n' 'Preserve this existing save destination.' > "$HOME/rax-sandbox-inputs/save-target.txt"
cat > "$app/files/bin/rax-usability" <<'EOF'
#!/bin/sh
export GDK_BACKEND="${GDK_BACKEND:-wayland}"
export RAX_TEST_DENIED_FILE="$HOME/rax-sandbox-inputs/private.txt"
exec /app/lib/rax/RunicArtifex.Desktop.Gtk4.Smoke --usability
EOF
chmod +x "$app/files/bin/rax-usability"
cat > "$app/metadata" <<'EOF'
[Application]
name=com.rax.tests.Sandbox
runtime=org.gnome.Platform/x86_64/50
sdk=org.gnome.Sdk/x86_64/50
command=rax-usability
EOF
cat > "$app/files/share/applications/com.rax.tests.Sandbox.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=Runic Sandbox Test
Exec=rax-usability
Categories=Development;
EOF
flatpak build-finish --socket="$backend" --env=GDK_BACKEND="$backend" --share=network --device=dri "$app"
flatpak build-export "$root/repo" "$app" test
flatpak install --user --assumeyes --reinstall --no-deps "$root/repo" com.rax.tests.Sandbox
flatpak info --user --show-permissions com.rax.tests.Sandbox
printf 'Installed fixture; start it with: flatpak run --user com.rax.tests.Sandbox\n'
