#!/usr/bin/env bash
# Builds Publish/RePKG-<arch>.AppImage. Requires the .NET 10 SDK and curl.
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
arch="$(uname -m)"
appimagetool_version=1.9.1

case "$arch" in
    x86_64)  rid=linux-x64 ;;
    aarch64) rid=linux-arm64 ;;
    *) echo "Unsupported architecture: $arch" >&2; exit 1 ;;
esac

publish="$root/Publish"
appdir="$publish/RePKG.AppDir"
tool="$publish/appimagetool-$appimagetool_version-$arch.AppImage"
output="$publish/RePKG-$arch.AppImage"

rm -rf "$appdir"
mkdir -p "$appdir/usr/lib"

dotnet publish "$root/RePKG.Linux/RePKG.Linux.csproj" \
    -c Release -r "$rid" --self-contained true -p:DebugType=none \
    -o "$appdir/usr/lib/repkg"

cp "$root/linux/repkg.desktop" "$root/linux/repkg.svg" "$appdir/"

cat > "$appdir/AppRun" <<'EOF'
#!/bin/sh
exec "$(dirname "$(readlink -f "$0")")/usr/lib/repkg/repkg" "$@"
EOF
chmod +x "$appdir/AppRun"

if [ ! -x "$tool" ]; then
    curl -fL --retry 3 -o "$tool.part" \
        "https://github.com/AppImage/appimagetool/releases/download/$appimagetool_version/appimagetool-$arch.AppImage"
    chmod +x "$tool.part"
    mv "$tool.part" "$tool"
fi

# Extract-and-run so that building does not need FUSE
ARCH="$arch" APPIMAGE_EXTRACT_AND_RUN=1 "$tool" --no-appstream "$appdir" "$output"

echo "Created $output"
