#!/usr/bin/env bash
set -euo pipefail
NATIVE_ROOT="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$NATIVE_ROOT"
if [[ "${1:-}" == --inside ]]; then
  printf 'synthetic-keyring-fixture\n' | gnome-keyring-daemon --unlock --components=secrets --foreground \
    --control-directory="$GNOME_KEYRING_CONTROL" >/dev/null 2>&1 &
  keyring_pid=$!
  trap 'kill "$keyring_pid" 2>/dev/null || true' EXIT
  xvfb-run -a ./node_modules/.bin/electron tests/keyring-smoke.mjs --password-store=gnome-libsecret
  exit
fi
fixture="$(mktemp -d "${TMPDIR:-/tmp}/grimoire-native-keyring.XXXXXX")"
cleanup() {
  local resolved parent
  resolved="$(realpath -- "$fixture")"
  parent="$(realpath -- "${TMPDIR:-/tmp}")"
  if [[ "$resolved" == "$parent"/grimoire-native-keyring.* && -d "$resolved" ]]; then rm -rf -- "$resolved"; fi
}
trap cleanup EXIT
export GRIMOIRE_KEYRING_TEST_DATA="$fixture/denied"
xvfb-run -a ./node_modules/.bin/electron tests/keyring-smoke.mjs --password-store=basic --expect-unavailable
export GRIMOIRE_KEYRING_TEST_DATA="$fixture/secure"
export XDG_DATA_HOME="$fixture/data" XDG_CONFIG_HOME="$fixture/config" XDG_CACHE_HOME="$fixture/cache"
export XDG_RUNTIME_DIR="$fixture/runtime" GNOME_KEYRING_CONTROL="$fixture/control" XDG_CURRENT_DESKTOP=GNOME
mkdir -m 700 "$XDG_DATA_HOME" "$XDG_CONFIG_HOME" "$XDG_CACHE_HOME" "$XDG_RUNTIME_DIR" "$GNOME_KEYRING_CONTROL"
dbus-run-session -- bash tests/keyring-smoke.sh --inside
