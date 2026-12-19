#!/usr/bin/env bash
set -euo pipefail

WINE_URL='https://github.com/pkgforge-dev/wine-AppImage/releases/download/11.23-1%402026-12-06_1796575338/wine-11.23-1-anylinux-x86_64.AppImage'
WINE_SHA256='d8a649ec0672bc3639de7fc27aa1a8d36dd27b41f60f4eb426f56b746504f01a'
APPIMAGETOOL_URL='https://github.com/AppImage/AppImageKit/releases/download/continuous/appimagetool-x86_64.AppImage'
APPIMAGETOOL_SHA256='b90f4a8b18967545fda78a445b27680a1642f1ef9488ced28b65398f2be7add2'
URUNTIME_URL='https://github.com/VHSgunzo/uruntime/releases/download/v0.8.5/uruntime-appimage-squashfs-x86_64'
URUNTIME_SHA256='1a91044063c2735208e347ff19a35e5a2d1650e4a2f2a7b63fbd4a4218bd6ece'
WINE_GECKO_URL='https://dl.winehq.org/wine/wine-gecko/2.47.4/wine-gecko-2.47.4-x86.msi'
WINE_GECKO_SHA256='26cecc47706b091908f7f814bddb074c61beb8063318e9efc5a7f789857793d6'
WINE_GECKO_X64_URL='https://dl.winehq.org/wine/wine-gecko/2.47.4/wine-gecko-2.47.4-x86_64.msi'
WINE_GECKO_X64_SHA256='e590b7d988a32d6aa4cf1d8aa3aa3d33766fdd4cf4c89c2dcc2095ecb28d066f'
DOTNET40_URL='https://download.microsoft.com/download/9/5/A/95A9616B-7A37-4AF6-BC36-D6EA96C8DAAE/dotNetFx40_Full_x86_x64.exe'
DOTNET40_SHA256='65e064258f2e418816b304f646ff9e87af101e4c9552ab064bb74d281c38659f'
DOTNET48_URL='https://download.visualstudio.microsoft.com/download/pr/7afca223-55d2-470a-8edc-6a1739ae3252/abd170b4b0ec15ad0222a809b761a036/ndp48-x86-x64-allos-enu.exe'
DOTNET48_SHA256='95889d6de3f2070c07790ad6cf2000d33d9a1bdfc6a381725ab82ab1c314fd53'

usage() {
  cat <<'EOF'
Usage: linux/build-appimage.sh <windows-payload-directory> <version> [output-directory]

Builds an x86_64 Grimoire Exodus AppImage around the validated Windows
portable payload and a pinned, self-contained Wine runtime.
EOF
}

if [[ $# -lt 2 || $# -gt 3 ]]; then
  usage >&2
  exit 64
fi

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPOSITORY_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
PAYLOAD_DIR="$(realpath "$1")"
VERSION="$2"
OUTPUT_DIR="${3:-$REPOSITORY_ROOT/dist}"

if [[ ! "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+([.][0-9]+)?$ ]]; then
  printf 'Version must use MAJOR.MINOR.PATCH or MAJOR.MINOR.PATCH.REVISION.\n' >&2
  exit 64
fi
for required in 'Grimoire Exodus.exe' 'Flash.ocx' 'grimoire-exodus.swf'; do
  if [[ ! -f "$PAYLOAD_DIR/$required" ]]; then
    printf 'Windows payload is incomplete: missing %s\n' "$PAYLOAD_DIR/$required" >&2
    exit 1
  fi
done

CACHE_DIR="${XDG_CACHE_HOME:-${HOME}/.cache}/grimoire-exodus/appimage-build"
mkdir -p "$CACHE_DIR" "$OUTPUT_DIR"

download_verified() {
  local url="$1"
  local expected="$2"
  local destination="$3"
  local actual=''

  if [[ -f "$destination" ]]; then
    actual="$(sha256sum "$destination" | awk '{print $1}')"
    if [[ "$actual" == "$expected" ]]; then
      return
    fi
    rm -f -- "$destination"
  fi

  curl --fail --location --retry 3 --output "$destination.download" "$url"
  actual="$(sha256sum "$destination.download" | awk '{print $1}')"
  if [[ "$actual" != "$expected" ]]; then
    rm -f -- "$destination.download"
    printf 'SHA-256 verification failed for %s\n' "$url" >&2
    exit 1
  fi
  mv -- "$destination.download" "$destination"
}

WINE_APPIMAGE="$CACHE_DIR/wine-11.23-1-anylinux-x86_64.AppImage"
APPIMAGETOOL="$CACHE_DIR/appimagetool-x86_64.AppImage"
URUNTIME="$CACHE_DIR/uruntime-appimage-squashfs-x86_64"
WINE_GECKO="$CACHE_DIR/wine-gecko-2.47.4-x86.msi"
WINE_GECKO_X64="$CACHE_DIR/wine-gecko-2.47.4-x86_64.msi"
DOTNET40="$CACHE_DIR/dotNetFx40_Full_x86_x64.exe"
DOTNET48="$CACHE_DIR/ndp48-x86-x64-allos-enu.exe"
download_verified "$WINE_URL" "$WINE_SHA256" "$WINE_APPIMAGE"
download_verified "$APPIMAGETOOL_URL" "$APPIMAGETOOL_SHA256" "$APPIMAGETOOL"
download_verified "$URUNTIME_URL" "$URUNTIME_SHA256" "$URUNTIME"
download_verified "$WINE_GECKO_URL" "$WINE_GECKO_SHA256" "$WINE_GECKO"
download_verified "$WINE_GECKO_X64_URL" "$WINE_GECKO_X64_SHA256" "$WINE_GECKO_X64"
download_verified "$DOTNET40_URL" "$DOTNET40_SHA256" "$DOTNET40"
download_verified "$DOTNET48_URL" "$DOTNET48_SHA256" "$DOTNET48"
chmod +x "$WINE_APPIMAGE" "$APPIMAGETOOL" "$URUNTIME"

BUILD_ROOT="$(mktemp -d -t grimoire-exodus-appimage.XXXXXX)"
cleanup() {
  rm -rf -- "$BUILD_ROOT"
}
trap cleanup EXIT

APPDIR="$BUILD_ROOT/GrimoireExodus.AppDir"
WINE_EXTRACT_ROOT="$BUILD_ROOT/wine-runtime-extract"
mkdir -p \
  "$APPDIR/usr/bin" \
  "$APPDIR/usr/lib/grimoire-exodus" \
  "$APPDIR/usr/libexec/wine-addons" \
  "$APPDIR/usr/libexec/winetricks-cache/dotnet40" \
  "$APPDIR/usr/libexec/winetricks-cache/dotnet48" \
  "$APPDIR/usr/share/applications" \
  "$APPDIR/usr/share/metainfo" \
  "$APPDIR/usr/share/icons/hicolor/256x256/apps" \
  "$WINE_EXTRACT_ROOT"

(
  cd "$WINE_EXTRACT_ROOT"
  "$WINE_APPIMAGE" --appimage-extract >/dev/null
)

cp -a "$PAYLOAD_DIR/." "$APPDIR/usr/lib/grimoire-exodus/"
install -m 0755 "$SCRIPT_DIR/AppRun" "$APPDIR/AppRun"
mkdir -p "$APPDIR/usr/libexec/wine-runtime"
cp -a "$WINE_EXTRACT_ROOT/squashfs-root/." "$APPDIR/usr/libexec/wine-runtime/"
install -m 0644 "$WINE_GECKO" "$APPDIR/usr/libexec/wine-addons/wine-gecko-2.47.4-x86.msi"
install -m 0644 "$WINE_GECKO_X64" "$APPDIR/usr/libexec/wine-addons/wine-gecko-2.47.4-x86_64.msi"
install -m 0644 "$DOTNET40" "$APPDIR/usr/libexec/winetricks-cache/dotnet40/dotNetFx40_Full_x86_x64.exe"
install -m 0644 "$DOTNET48" "$APPDIR/usr/libexec/winetricks-cache/dotnet48/ndp48-x86-x64-allos-enu.exe"
install -m 0644 "$SCRIPT_DIR/grimoire-exodus.desktop" "$APPDIR/io.github.unknownsecurity.grimoire-exodus.desktop"
install -m 0644 "$SCRIPT_DIR/grimoire-exodus.desktop" "$APPDIR/usr/share/applications/io.github.unknownsecurity.grimoire-exodus.desktop"
install -m 0644 "$SCRIPT_DIR/grimoire-exodus.metainfo.xml" "$APPDIR/usr/share/metainfo/io.github.unknownsecurity.grimoire-exodus.appdata.xml"
install -m 0644 "$REPOSITORY_ROOT/app/Resources/Brand/grimoire-emblem.png" "$APPDIR/grimoire-exodus.png"
install -m 0644 "$REPOSITORY_ROOT/app/Resources/Brand/grimoire-emblem.png" "$APPDIR/usr/share/icons/hicolor/256x256/apps/grimoire-exodus.png"
ln -s ../lib/grimoire-exodus/'Grimoire Exodus.exe' "$APPDIR/usr/bin/grimoire-exodus"

OUTPUT_PATH="$(realpath -m "$OUTPUT_DIR")/Grimoire-Exodus-$VERSION-x86_64.AppImage"
rm -f -- "$OUTPUT_PATH"
ARCH=x86_64 APPIMAGE_EXTRACT_AND_RUN=1 "$APPIMAGETOOL" \
  --runtime-file "$URUNTIME" \
  "$APPDIR" \
  "$OUTPUT_PATH"
chmod +x "$OUTPUT_PATH"
printf 'AppImage: %s\n' "$OUTPUT_PATH"
