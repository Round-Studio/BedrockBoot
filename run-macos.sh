#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
CONFIG="Debug"
FORCE_BUILD=0

for arg in "$@"; do
  case "$arg" in
    --build|-b)
      FORCE_BUILD=1
      ;;
    Debug|Release)
      CONFIG="$arg"
      ;;
    -h|--help)
      echo "Usage: $0 [Debug|Release] [--build]"
      exit 0
      ;;
    *)
      echo "Unknown argument: $arg" >&2
      echo "Usage: $0 [Debug|Release] [--build]" >&2
      exit 1
      ;;
  esac
done

if [[ -z "${DOTNET_ROOT:-}" ]]; then
  if command -v dotnet >/dev/null 2>&1; then
    DOTNET_ROOT="$(dirname "$(command -v dotnet)")"
  elif [[ -d "$HOME/.dotnet" ]]; then
    DOTNET_ROOT="$HOME/.dotnet"
  fi
fi

if [[ -n "${DOTNET_ROOT:-}" ]]; then
  export DOTNET_ROOT
  export PATH="$DOTNET_ROOT:$PATH"
fi

APP_BIN="$ROOT_DIR/src/BedrockBoot/bin/$CONFIG/net10.0/BedrockBoot"

if [[ "$FORCE_BUILD" -eq 1 || ! -x "$APP_BIN" ]]; then
  "$ROOT_DIR/build-macos.sh" "$CONFIG"
fi

exec "$APP_BIN"
