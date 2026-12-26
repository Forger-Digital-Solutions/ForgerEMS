#!/usr/bin/env bash
# Builds the Linux downloads: portable .tar.gz, .deb and AppImage, plus SHA-256 sums.
#
# Usage: tools/linux/build-linux-release.sh [--skip-appimage] [--output DIR] [--prerelease-label preview.N]
#
# Needs: .NET SDK from global.json, dpkg-deb, tar, curl (AppImage tools only).
# Publishes nothing; it only writes files to the output directory.
set -euo pipefail

repo=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)
out="$repo/release/linux"
skip_appimage=0
label=""
while [ $# -gt 0 ]; do
  case "$1" in
    --skip-appimage) skip_appimage=1; shift ;;
    --output) out=$(realpath -m "$2"); shift 2 ;;
    --prerelease-label) label=$2; shift 2 ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done

# Pinned AppImage tooling. Update the version and checksum together.
appimagetool_url=https://github.com/AppImage/appimagetool/releases/download/1.9.0/appimagetool-x86_64.AppImage
appimagetool_sha=46fdd785094c7f6e545b61afcfb0f3d98d8eab243f644b4b17698c01d06083d1
runtime_url=https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
runtime_sha=2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d

if [ -n "$label" ] && ! [[ "$label" =~ ^(preview|beta|rc)\.[0-9]+$ ]]; then
  echo "--prerelease-label must look like preview.1, beta.2 or rc.1; got '$label'" >&2; exit 2
fi
version=$(tr -d '[:space:]' < "$repo/VERSION")
# File names carry the number only; the program and the Debian version carry the label.
full_version=$version${label:+-$label}
deb_version=$version${label:+~$label}
project="$repo/src/ForgerEMS.Linux"
packaging="$project/packaging"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
export SOURCE_DATE_EPOCH=${SOURCE_DATE_EPOCH:-$(git -C "$repo" log -1 --format=%ct 2>/dev/null || date +%s)}
export AVALONIA_TELEMETRY_OPTOUT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

mkdir -p "$out"
rm -f "$out"/ForgerEMS-v*-linux-x64.tar.gz "$out"/forgerems_*_amd64.deb "$out"/ForgerEMS-v*-x86_64.AppImage "$out"/CHECKSUMS-linux.sha256

echo "== Publishing ForgerEMS $version for linux-x64"
dotnet publish "$project/ForgerEMS.Linux.csproj" -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:ForgerEMSPrereleaseLabel="$label" \
  -o "$work/app" --nologo -v quiet
chmod 755 "$work/app/forgerems"
cp "$packaging/THIRD-PARTY-NOTICES.txt" "$work/app/"
find "$work/app" -name '*.pdb' -delete

# A package is only worth producing if the program in it starts and finds its data.
built=$(cd "$work" && ./app/forgerems --version)
[ "$built" = "$full_version" ] || { echo "Built version '$built' does not match '$full_version'" >&2; exit 1; }

echo "== Portable archive"
name="ForgerEMS-v$version-linux-x64"
stage="$work/$name"
mkdir -p "$stage"
cp -R "$work/app" "$stage/app"
cp "$packaging"/{install.sh,uninstall.sh,forgerems.desktop,README-linux.txt,THIRD-PARTY-NOTICES.txt} "$stage/"
cp "$project/Assets/forgerems.png" "$repo/LICENSE" "$stage/"
chmod 755 "$stage/install.sh" "$stage/uninstall.sh"
tar --sort=name --mtime="@$SOURCE_DATE_EPOCH" --owner=0 --group=0 --numeric-owner -C "$work" -cf - "$name" \
  | gzip -9n > "$out/$name.tar.gz"

echo "== Debian package"
deb="$work/deb"
mkdir -p "$deb/DEBIAN" "$deb/opt/forgerems" "$deb/usr/bin" "$deb/usr/share/applications" \
  "$deb/usr/share/icons/hicolor/256x256/apps" "$deb/usr/share/metainfo" "$deb/usr/share/doc/forgerems"
cp -R "$work/app/." "$deb/opt/forgerems/"
ln -s /opt/forgerems/forgerems "$deb/usr/bin/forgerems"
cp "$packaging/forgerems.desktop" "$deb/usr/share/applications/"
cp "$project/Assets/forgerems.png" "$deb/usr/share/icons/hicolor/256x256/apps/forgerems.png"
cp "$packaging/com.forgerdigitalsolutions.forgerems.metainfo.xml" "$deb/usr/share/metainfo/"
cp "$repo/LICENSE" "$deb/usr/share/doc/forgerems/copyright"
cp "$packaging/README-linux.txt" "$deb/usr/share/doc/forgerems/README"
find "$deb" -type d -exec chmod 755 {} +
find "$deb" -type f -exec chmod 644 {} +
chmod 755 "$deb/opt/forgerems/forgerems"
size=$(du -sk --exclude=DEBIAN "$deb" | cut -f1)
cat > "$deb/DEBIAN/control" <<EOF
Package: forgerems
Version: $deb_version
Section: utils
Priority: optional
Architecture: amd64
Maintainer: Forger Digital Solutions <ForgerDigitalSolutions@outlook.com>
Installed-Size: $size
Depends: libc6 (>= 2.27), libgcc-s1, libstdc++6, zlib1g, libssl3t64 | libssl3 | libssl1.1, libicu78 | libicu76 | libicu74 | libicu72 | libicu70 | libicu67 | libicu66, libfontconfig1, libfreetype6, libx11-6, libice6, libsm6, util-linux (>= 2.37)
Recommends: udisks2, xdg-utils
Homepage: https://forgerdigitalsolutions.com
Description: Technician USB toolkit builder and drive checker
 Build a USB maintenance toolkit, verify drive capacity and speed, find official
 driver sources and read hardware facts. Never formats or erases drives.
EOF
dpkg-deb --root-owner-group -Zxz --build "$deb" "$out/forgerems_${version}_amd64.deb" >/dev/null

if [ "$skip_appimage" -eq 0 ]; then
  echo "== AppImage"
  cache="${XDG_CACHE_HOME:-$HOME/.cache}/forgerems-build"
  mkdir -p "$cache"
  fetch() { # url sha path
    [ -f "$3" ] && echo "$2  $3" | sha256sum -c --status && return 0
    curl -fsSL --retry 3 -o "$3" "$1"
    echo "$2  $3" | sha256sum -c --status || { echo "Checksum mismatch for $1" >&2; rm -f "$3"; exit 1; }
  }
  fetch "$appimagetool_url" "$appimagetool_sha" "$cache/appimagetool"
  fetch "$runtime_url" "$runtime_sha" "$cache/runtime-x86_64"
  chmod 755 "$cache/appimagetool"

  appdir="$work/ForgerEMS.AppDir"
  mkdir -p "$appdir/usr/lib/forgerems" "$appdir/usr/share/applications" \
    "$appdir/usr/share/icons/hicolor/256x256/apps" "$appdir/usr/share/metainfo"
  cp -R "$work/app/." "$appdir/usr/lib/forgerems/"
  cp "$packaging/forgerems.desktop" "$appdir/"
  cp "$packaging/forgerems.desktop" "$appdir/usr/share/applications/"
  cp "$project/Assets/forgerems.png" "$appdir/forgerems.png"
  cp "$project/Assets/forgerems.png" "$appdir/usr/share/icons/hicolor/256x256/apps/"
  cp "$packaging/com.forgerdigitalsolutions.forgerems.metainfo.xml" \
    "$appdir/usr/share/metainfo/com.forgerdigitalsolutions.forgerems.appdata.xml"
  cat > "$appdir/AppRun" <<'EOF'
#!/bin/sh
here=$(dirname -- "$(readlink -f -- "$0")")
exec "$here/usr/lib/forgerems/forgerems" "$@"
EOF
  chmod 755 "$appdir/AppRun"
  # appimagetool passes its own timestamp to mksquashfs and rejects SOURCE_DATE_EPOCH.
  env -u SOURCE_DATE_EPOCH ARCH=x86_64 VERSION="$version" "$cache/appimagetool" --appimage-extract-and-run --no-appstream \
    --runtime-file "$cache/runtime-x86_64" "$appdir" "$out/ForgerEMS-v$version-x86_64.AppImage" >"$work/appimage.log" 2>&1 \
    || { cat "$work/appimage.log" >&2; exit 1; }
  chmod 755 "$out/ForgerEMS-v$version-x86_64.AppImage"
fi

(cd "$out" && sha256sum -- ForgerEMS-v*-linux-x64.tar.gz forgerems_*_amd64.deb $(ls ForgerEMS-v*-x86_64.AppImage 2>/dev/null) > CHECKSUMS-linux.sha256)
echo "== Done: $out"
ls -l "$out"
