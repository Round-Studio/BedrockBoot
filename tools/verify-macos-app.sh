#!/usr/bin/env bash
set -euo pipefail

# Read-only validation of a self-contained release bundle (also used after DMG mounting).
if [[ $# -ne 3 ]]; then
  echo "Usage: $0 <BedrockBoot.app> <osx-arm64|osx-x64> <version>" >&2
  exit 1
fi
APP_BUNDLE="$1"
RID="$2"
VERSION="$3"
case "$RID" in
  osx-arm64) ARCH="arm64" ;;
  osx-x64) ARCH="x86_64" ;;
  *) echo "Unsupported RID: $RID" >&2; exit 1 ;;
esac
if [[ "$(uname -s)" != Darwin || "$(uname -m)" != "$ARCH" ]]; then
  echo "Bundle verification requires a native macOS $ARCH runner." >&2
  exit 1
fi
fail() { printf '[ERROR] %s\n' "$*" >&2; exit 1; }
CONTENTS="$APP_BUNDLE/Contents"
PLIST="$CONTENTS/Info.plist"
MACOS="$CONTENTS/MacOS"
[[ -d "$APP_BUNDLE" && ! -L "$APP_BUNDLE" ]] || fail "Missing or symlinked bundle: $APP_BUNDLE"
plutil -lint "$PLIST"
check_plist() {
  local actual
  actual="$(/usr/libexec/PlistBuddy -c "Print :$1" "$PLIST")"
  [[ "$actual" == "$2" ]] || fail "Info.plist $1: expected $2, got $actual"
}
check_plist CFBundleIdentifier top.roundstudio.bedrockboot
check_plist CFBundleExecutable BedrockBoot
check_plist CFBundleName BedrockBoot
check_plist CFBundlePackageType APPL
check_plist CFBundleIconFile BedrockBoot
check_plist CFBundleShortVersionString "$VERSION"
check_plist CFBundleVersion "$VERSION"
[[ -s "$CONTENTS/Resources/BedrockBoot.icns" ]] || fail "Missing app icon"
[[ -x "$MACOS/BedrockBoot" ]] || fail "Missing executable apphost"
for required in BedrockBoot.dll BedrockBoot.deps.json BedrockBoot.runtimeconfig.json libcoreclr.dylib libhostfxr.dylib libhostpolicy.dylib; do
  [[ -s "$MACOS/$required" ]] || fail "Missing self-contained payload: $required"
done
case "$(file -b "$MACOS/BedrockBoot")" in
  *Mach-O*) ;;
  *) fail "Apphost is not a Mach-O executable" ;;
esac
lipo "$MACOS/BedrockBoot" -verify_arch "$ARCH"
# The injection library must also load into x64 Wine under Rosetta on Apple Silicon.
for appname in "$MACOS/Native/libbb_appname.dylib" "$CONTENTS/Resources/Native/libbb_appname.dylib"; do
  [[ -s "$appname" ]] || fail "Missing app-name library: $appname"
  lipo "$appname" -verify_arch arm64 x86_64 || fail "App-name library must be Universal: $appname"
done
# Check every native payload, including optional embedded helper executables.
NATIVE_COUNT=0
while IFS= read -r -d '' payload; do
  case "$(file -b "$payload")" in
    *Mach-O*)
      lipo "$payload" -verify_arch "$ARCH" || fail "Wrong native architecture: $payload"
      NATIVE_COUNT=$((NATIVE_COUNT + 1))
      ;;
  esac
done < <(find "$CONTENTS" -type f -print0)
codesign --verify --deep --strict --verbose=2 "$APP_BUNDLE"
printf '[INFO] Verified %s (%s, version %s; %s native files).\n' "$APP_BUNDLE" "$RID" "$VERSION" "$NATIVE_COUNT"
