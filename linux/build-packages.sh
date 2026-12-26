#!/usr/bin/env bash
set -euo pipefail
umask 022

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
Usage: linux/build-packages.sh <windows-payload-directory> <version> [output-directory] [all|appimage|deb|arch]

Builds x86_64 Linux packages around the validated Windows portable payload
and a pinned, self-contained Wine runtime. No system Wine is required.
EOF
}

if [[ $# -lt 2 || $# -gt 4 ]]; then
  usage >&2
  exit 64
fi

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPOSITORY_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
PAYLOAD_DIR="$(realpath "$1")"
VERSION="$2"
OUTPUT_DIR="$(realpath -m "${3:-$REPOSITORY_ROOT/dist}")"
FORMAT="${4:-all}"
case "$FORMAT" in all|appimage|deb|arch) ;; *) usage >&2; exit 64 ;; esac
if [[ "$(uname -m)" != x86_64 ]]; then
  printf 'Only x86_64 Linux hosts are supported.\n' >&2
  exit 1
fi
for command in curl sha256sum realpath tar flock; do
  command -v "$command" >/dev/null || { printf 'Missing build tool: %s\n' "$command" >&2; exit 1; }
done
if [[ "$FORMAT" == all || "$FORMAT" == appimage ]]; then
  command -v desktop-file-validate >/dev/null || { printf 'Install desktop-file-utils to validate AppImage metadata.\n' >&2; exit 1; }
fi
if [[ "$FORMAT" == all || "$FORMAT" == deb ]]; then
  command -v dpkg-deb >/dev/null || { printf 'Install dpkg to build Debian packages.\n' >&2; exit 1; }
fi
if [[ "$FORMAT" == all || "$FORMAT" == arch ]]; then
  if ! command -v bsdtar >/dev/null || ! command -v zstd >/dev/null; then printf 'Install libarchive-tools and zstd to build Arch packages.\n' >&2; exit 1; fi
fi

if [[ ! "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+([.][0-9]+)?$ ]]; then
  printf 'Version must use MAJOR.MINOR.PATCH or MAJOR.MINOR.PATCH.REVISION.\n' >&2
  exit 64
fi
for required in 'Grimoire Exodus.exe' 'Grimoire.Updater.exe' 'Flash.ocx' 'grimoire-exodus.swf' 'Grimoire Exodus.exe.config' 'Bot' 'Resources'; do
  if [[ ! -e "$PAYLOAD_DIR/$required" ]]; then
    printf 'Windows payload is incomplete: missing %s\n' "$required" >&2
    exit 1
  fi
done

CACHE_DIR="$REPOSITORY_ROOT/.tools/linux-package-cache"
mkdir -p "$CACHE_DIR" "$OUTPUT_DIR"
# Downloads and extracted runtimes must not race between concurrent builds.
exec 9>"$CACHE_DIR/build.lock"
flock 9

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
if [[ "$FORMAT" == all || "$FORMAT" == appimage ]]; then
  download_verified "$APPIMAGETOOL_URL" "$APPIMAGETOOL_SHA256" "$APPIMAGETOOL"
  download_verified "$URUNTIME_URL" "$URUNTIME_SHA256" "$URUNTIME"
  chmod +x "$APPIMAGETOOL" "$URUNTIME"
fi
download_verified "$WINE_GECKO_URL" "$WINE_GECKO_SHA256" "$WINE_GECKO"
download_verified "$WINE_GECKO_X64_URL" "$WINE_GECKO_X64_SHA256" "$WINE_GECKO_X64"
download_verified "$DOTNET40_URL" "$DOTNET40_SHA256" "$DOTNET40"
download_verified "$DOTNET48_URL" "$DOTNET48_SHA256" "$DOTNET48"
chmod +x "$WINE_APPIMAGE"

# /tmp can be a small RAM disk on WSL and desktops. Use disk-backed staging.
BUILD_ROOT="$(mktemp -d -p "${TMPDIR:-/var/tmp}" grimoire-exodus-packages.XXXXXX)"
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
ln -s ../../AppRun "$APPDIR/usr/bin/grimoire-exodus"

# Keep all formats on the same launcher and runtime layout. Package-manager
# files are immutable; the prefix and account data remain in XDG_DATA_HOME.
if [[ "$FORMAT" == all || "$FORMAT" == appimage ]]; then
  OUTPUT_PATH="$BUILD_ROOT/Grimoire-Exodus-$VERSION-x86_64.AppImage"
  ARCH=x86_64 APPIMAGE_EXTRACT_AND_RUN=1 "$APPIMAGETOOL" \
    --runtime-file "$URUNTIME" "$APPDIR" "$OUTPUT_PATH"
  install -m 0755 "$OUTPUT_PATH" "$OUTPUT_DIR/${OUTPUT_PATH##*/}"
  printf 'AppImage: %s\n' "${OUTPUT_PATH##*/}"
fi

if [[ "$FORMAT" == appimage ]]; then exit 0; fi
PACKAGE_ROOT="$BUILD_ROOT/package"
mkdir -p "$PACKAGE_ROOT/opt/grimoire-exodus" "$PACKAGE_ROOT/usr/bin" \
  "$PACKAGE_ROOT/usr/share/applications" "$PACKAGE_ROOT/usr/share/icons/hicolor/256x256/apps" \
  "$PACKAGE_ROOT/usr/share/metainfo" "$PACKAGE_ROOT/usr/share/licenses/grimoire-exodus"
cp -a "$APPDIR/." "$PACKAGE_ROOT/opt/grimoire-exodus/"
ln -s /opt/grimoire-exodus/AppRun "$PACKAGE_ROOT/usr/bin/grimoire-exodus"
cp "$SCRIPT_DIR/grimoire-exodus.desktop" "$PACKAGE_ROOT/usr/share/applications/io.github.unknownsecurity.grimoire-exodus.desktop"
cp "$SCRIPT_DIR/grimoire-exodus.metainfo.xml" "$PACKAGE_ROOT/usr/share/metainfo/io.github.unknownsecurity.grimoire-exodus.appdata.xml"
cp "$REPOSITORY_ROOT/app/Resources/Brand/grimoire-emblem.png" "$PACKAGE_ROOT/usr/share/icons/hicolor/256x256/apps/grimoire-exodus.png"
cp "$REPOSITORY_ROOT/LICENSE" "$PACKAGE_ROOT/usr/share/licenses/grimoire-exodus/LICENSE"
# Normalize permissions inherited from Windows/DrvFS without stripping ELF or
# altering bundled vendor files. All directories must be traversable by users.
chmod -R a+rX,go-w "$PACKAGE_ROOT"
SIZE_KIB="$(du -sk "$PACKAGE_ROOT" | cut -f1)"
if [[ "$FORMAT" == all || "$FORMAT" == deb ]]; then
  mkdir -p "$PACKAGE_ROOT/DEBIAN"
  cat > "$PACKAGE_ROOT/DEBIAN/control" <<EOF
Package: grimoire-exodus
Version: $VERSION-1
Architecture: amd64
Maintainer: Grimoire Exodus contributors <noreply@github.com>
Section: non-free/games
Priority: optional
Installed-Size: $SIZE_KIB
Depends: bash, coreutils, util-linux
Recommends: xwayland, libnotify-bin
Homepage: https://github.com/UnknownSecurity/grimoire-exodus
Description: AQW client and bot manager with a private Wine runtime
 Runs the Windows client through bundled Wine and offline .NET Framework.
 User data is kept separately from package-managed application files.
EOF
  dpkg-deb --root-owner-group --threads-max=2 -Zzstd -z6 --build "$PACKAGE_ROOT" "$BUILD_ROOT/grimoire-exodus_$VERSION-1_amd64.deb"
  install -m 0644 "$BUILD_ROOT/grimoire-exodus_$VERSION-1_amd64.deb" "$OUTPUT_DIR/"
  rm -r -- "$PACKAGE_ROOT/DEBIAN"
fi
if [[ "$FORMAT" == all || "$FORMAT" == arch ]]; then
  cat > "$PACKAGE_ROOT/.PKGINFO" <<EOF
pkgname = grimoire-exodus
pkgbase = grimoire-exodus
pkgver = $VERSION-1
pkgdesc = AQW client and bot manager with a private Wine runtime
url = https://github.com/UnknownSecurity/grimoire-exodus
builddate = ${SOURCE_DATE_EPOCH:-$(date +%s)}
packager = Grimoire Exodus contributors <noreply@github.com>
size = $((SIZE_KIB * 1024))
arch = x86_64
license = CC0-1.0
license = custom:bundled-components
depend = bash
depend = coreutils
depend = util-linux
optdepend = xorg-xwayland: X11 support on Wayland desktops
optdepend = libnotify: first-run desktop setup notifications
xdata = pkgtype=pkg
EOF
  (
    cd "$PACKAGE_ROOT"
    bsdtar --format=mtree --options='!all,use-set,type,uid,gid,mode,time,size,sha256,link' \
      --uid 0 --gid 0 -cf - .PKGINFO opt usr | gzip -n > .MTREE
    bsdtar --zstd --uid 0 --gid 0 -cf "$BUILD_ROOT/grimoire-exodus-$VERSION-1-x86_64.pkg.tar.zst" .PKGINFO .MTREE opt usr
  )
  install -m 0644 "$BUILD_ROOT/grimoire-exodus-$VERSION-1-x86_64.pkg.tar.zst" "$OUTPUT_DIR/"
fi
printf 'Linux package build complete.\n'
