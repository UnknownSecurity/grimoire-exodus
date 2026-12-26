#!/usr/bin/env bash
set -euo pipefail
if [[ $# -lt 2 || $# -gt 3 ]]; then
  printf 'Usage: linux/build-appimage.sh <windows-payload-directory> <version> [output-directory]\n' >&2
  exit 64
fi
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
exec bash "$SCRIPT_DIR/build-packages.sh" "$1" "$2" "${3:-$SCRIPT_DIR/../dist}" appimage
