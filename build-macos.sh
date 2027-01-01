#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$ROOT_DIR/src/BedrockBoot/BedrockBoot.csproj"
CONFIG="Debug"
RESTORE=0

for arg in "$@"; do
  case "$arg" in
    --restore|-r)
      RESTORE=1
      ;;
    Debug|Release)
      CONFIG="$arg"
      ;;
    -h|--help)
      echo "Usage: $0 [Debug|Release] [--restore]"
      exit 0
      ;;
    *)
      echo "Unknown argument: $arg" >&2
      echo "Usage: $0 [Debug|Release] [--restore]" >&2
      exit 1
      ;;
  esac
done

if command -v dotnet >/dev/null 2>&1; then
  DOTNET_BIN="$(command -v dotnet)"
elif [[ -x "$HOME/.dotnet/dotnet" ]]; then
  DOTNET_BIN="$HOME/.dotnet/dotnet"
  export PATH="$HOME/.dotnet:$PATH"
else
  echo "Error: dotnet SDK not found. Please install .NET 10 SDK." >&2
  exit 1
fi

BUILD_ARGS=(-c "$CONFIG")
if [[ "$RESTORE" -eq 0 && -f "$ROOT_DIR/src/BedrockBoot/obj/project.assets.json" ]]; then
  BUILD_ARGS+=(--no-restore)
fi

echo "[build-macos] Building BedrockBoot ($CONFIG)..."
"$DOTNET_BIN" build "${BUILD_ARGS[@]}" "$PROJECT"
echo "[build-macos] Done: $ROOT_DIR/src/BedrockBoot/bin/$CONFIG/net10.0/BedrockBoot"
