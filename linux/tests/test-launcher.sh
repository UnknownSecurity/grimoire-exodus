#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
TEST_ROOT="$(mktemp -d)"
trap 'rm -rf -- "$TEST_ROOT"' EXIT
APPDIR="$TEST_ROOT/Application With Spaces"
mkdir -p "$APPDIR/usr/libexec/"{wine-runtime,wine-addons,winetricks-cache/dotnet40,winetricks-cache/dotnet48} \
  "$APPDIR/usr/lib/grimoire-exodus" "$APPDIR/usr/bin"
install -m 0755 "$SCRIPT_DIR/../AppRun" "$APPDIR/AppRun"
ln -s ../../AppRun "$APPDIR/usr/bin/grimoire-exodus"
touch "$APPDIR/usr/lib/grimoire-exodus/Grimoire Exodus.exe" \
  "$APPDIR/usr/libexec/wine-addons/wine-gecko-2.47.4-x86.msi" \
  "$APPDIR/usr/libexec/wine-addons/wine-gecko-2.47.4-x86_64.msi" \
  "$APPDIR/usr/libexec/winetricks-cache/dotnet40/dotNetFx40_Full_x86_x64.exe" \
  "$APPDIR/usr/libexec/winetricks-cache/dotnet48/ndp48-x86-x64-allos-enu.exe"
cat > "$APPDIR/usr/libexec/wine-runtime/AppRun" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
case "$1" in
  wine)
    [[ "${GRIMOIRE_LINUX_PACKAGE:-}" == 1 ]]
    if [[ "${2:-}" == reg ]]; then
      if [[ "$*" == *'Content Type\text/html'* ]]; then
        if [[ "$*" == *'/reg:32'* ]]; then architecture=32; else architecture=64; fi
        test -f "$XDG_DATA_HOME/browser-registration-$architecture" || exit 1
        printf '    CLSID    REG_SZ    {25336920-03F9-11CF-8FD0-00AA00686F13}\r\n'
        exit 0
      fi
      if [[ "${TEST_BAD_REGISTRY:-}" == yes ]]; then exit 1; fi
      if [[ "${TEST_BAD_REGISTRY:-}" == old ]]; then
        printf '    Release    REG_DWORD    0x5c615\r\n'
      else
        printf '    Release    REG_DWORD    0x80ea8\r\n'
      fi
      exit 0
    fi
    if [[ "${2:-}" == --version ]]; then echo 'test Wine runtime'; exit 0; fi
    if [[ "${2:-}" == msiexec ]]; then
      echo install >> "$XDG_DATA_HOME/browser-install-count"
      if [[ "${TEST_BROWSER_INSTALL_FAILURE:-}" == yes ]]; then exit 2; fi
      exit 0
    fi
    if [[ "${2:-}" == *'\regsvr32.exe' ]]; then
      if [[ "${TEST_BROWSER_REGISTER_FAILURE:-}" == yes ]]; then exit 2; fi
      if [[ "$2" == *'\syswow64\'* ]]; then architecture=32; else architecture=64; fi
      touch "$XDG_DATA_HOME/browser-registration-$architecture"
      echo register >> "$XDG_DATA_HOME/browser-register-count"
      exit 0
    fi
    printf '%s\n' "$@" > "$XDG_DATA_HOME/client-arguments"
    ;;
  winetricks)
    echo setup >> "$XDG_DATA_HOME/setup-count"
    sleep 0.3
    if [[ "${TEST_SETUP_FAILURE:-}" == yes ]]; then exit 0; fi
    if [[ "${TEST_SETUP_FAILURE:-}" == exit ]]; then exit 2; fi
    mkdir -p "$WINEPREFIX/drive_c/windows"
    touch "$WINEPREFIX/drive_c/windows/dotnet48.installed.workaround"
    ;;
  wineserver) [[ "$2" == -w ]] ;;
  *) exit 1 ;;
esac
EOF
chmod +x "$APPDIR/usr/libexec/wine-runtime/AppRun"
export XDG_DATA_HOME="$TEST_ROOT/data"
TEST_PREFIX="$XDG_DATA_HOME/grimoire-exodus/wine-prefix"
export DISPLAY=:99
LAUNCHER="$APPDIR/usr/bin/grimoire-exodus"
"$LAUNCHER" --exodus-smoke-test
if DISPLAY='' "$LAUNCHER" --exodus-bootstrap-test > "$TEST_ROOT/no-display" 2>&1; then
  echo 'FAIL: missing display accepted' >&2; exit 1
fi
if TEST_SETUP_FAILURE=yes "$LAUNCHER" --exodus-bootstrap-test > "$TEST_ROOT/failed-setup" 2>&1; then
  echo 'FAIL: incomplete .NET setup accepted' >&2; exit 1
fi
test ! -f "$XDG_DATA_HOME/client-arguments"
if TEST_SETUP_FAILURE='exit' "$LAUNCHER" --exodus-bootstrap-test > "$TEST_ROOT/installer-exit" 2>&1; then
  echo 'FAIL: installer error accepted' >&2; exit 1
fi
rm "$XDG_DATA_HOME/setup-count"
"$LAUNCHER" --exodus-bootstrap-test > "$TEST_ROOT/first" &
FIRST_PID=$!
"$LAUNCHER" --exodus-bootstrap-test > "$TEST_ROOT/second" &
SECOND_PID=$!
wait "$FIRST_PID"
wait "$SECOND_PID"
test "$(wc -l < "$XDG_DATA_HOME/setup-count")" -eq 1
test "$(wc -l < "$XDG_DATA_HOME/browser-install-count")" -eq 2
test "$(wc -l < "$XDG_DATA_HOME/browser-register-count")" -eq 2
"$LAUNCHER" 'argument with spaces'
grep -Fxq -- --legacy-ui "$XDG_DATA_HOME/client-arguments"
grep -Fxq 'argument with spaces' "$XDG_DATA_HOME/client-arguments"
test "$(wc -l < "$XDG_DATA_HOME/setup-count")" -eq 1
test "$(wc -l < "$XDG_DATA_HOME/browser-install-count")" -eq 2
# Existing .NET prefixes also need repair, and failed repairs must not launch.
rm "$TEST_PREFIX/.grimoire-browser-2.47.4-verified" "$XDG_DATA_HOME/client-arguments"
if TEST_BROWSER_INSTALL_FAILURE=yes "$LAUNCHER" --exodus-bootstrap-test > "$TEST_ROOT/browser-install-failure" 2>&1; then
  echo 'FAIL: a failed Gecko install was accepted' >&2; exit 1
fi
test ! -f "$TEST_PREFIX/.grimoire-browser-2.47.4-verified"
test ! -f "$XDG_DATA_HOME/client-arguments"
if TEST_BROWSER_REGISTER_FAILURE=yes "$LAUNCHER" --exodus-bootstrap-test > "$TEST_ROOT/browser-register-failure" 2>&1; then
  echo 'FAIL: failed HTML registration was accepted' >&2; exit 1
fi
test ! -f "$TEST_PREFIX/.grimoire-browser-2.47.4-verified"
"$LAUNCHER" --exodus-bootstrap-test > "$TEST_ROOT/browser-retry"
test -f "$TEST_PREFIX/.grimoire-browser-2.47.4-verified"
rm "$XDG_DATA_HOME/browser-registration-32"
"$LAUNCHER" --exodus-bootstrap-test > "$TEST_ROOT/browser-missing-registration"
test -f "$XDG_DATA_HOME/browser-registration-32"
rm "$XDG_DATA_HOME/grimoire-exodus/wine-prefix/.grimoire-dotnet48-verified"
if TEST_BAD_REGISTRY=yes "$LAUNCHER" --exodus-bootstrap-test > "$TEST_ROOT/bad-registry" 2>&1; then
  echo 'FAIL: a stale Winetricks marker was trusted' >&2; exit 1
fi
test ! -f "$XDG_DATA_HOME/grimoire-exodus/wine-prefix/.grimoire-dotnet48-verified"
if TEST_BAD_REGISTRY=old "$LAUNCHER" --exodus-bootstrap-test > "$TEST_ROOT/old-registry" 2>&1; then
  echo 'FAIL: an older .NET release was accepted' >&2; exit 1
fi
if XDG_DATA_HOME=relative "$LAUNCHER" --exodus-smoke-test > "$TEST_ROOT/relative" 2>&1; then
  echo 'FAIL: relative data directory accepted' >&2; exit 1
fi
echo 'PASS: symlink launch, argument forwarding, display checks, failed setup, concurrent setup, prefix reuse, .NET validation, browser repair, repair failures, and missing HTML registration'
