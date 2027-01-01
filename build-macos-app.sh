#!/usr/bin/env bash
set -euo pipefail

# ======================================================
# 构建 macOS BedrockBoot.app（可选生成 .dmg / .pkg 安装程序）
# 用法:
#   ./build-macos-app.sh [选项]
# 选项:
#   --rid <osx-x64|osx-arm64>   目标架构（默认按当前机器自动选择）
#   --config <Release|Debug>    构建配置（默认 Release）
#   --build-type <Release|Preview> 发布通道（默认 Release）
#   --ci                        无界面 CI 模式，验证原生架构/签名并使用固定 DMG 名称
#   --version <版本号>           Bundle 版本号（默认 2.0.0）
#   --output <输出目录>          输出目录（默认 ./artifacts/macos）
#   --no-self-contained         使用框架依赖发布（减小体积，需目标机已装 .NET 10）
#   --dmg                       额外生成可拖拽安装的 .dmg
#   --pkg                       额外生成 macOS 原生向导式安装程序 .pkg
#   --no-build                  跳过编译与组装 .app，直接使用已有的 .app 打包 .dmg / .pkg
#   --no-sign                   跳过本地 ad-hoc codesign 签名
#   -h, --help                  显示帮助
# ======================================================

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$ROOT_DIR/src/BedrockBoot/BedrockBoot.csproj"
APP_NAME="BedrockBoot"
BUNDLE_ID="top.roundstudio.bedrockboot"
# macOS Dock 图标按 Apple 规范在 1024 画布内预留边距（主体 824×824）
ICON_SRC="$ROOT_DIR/src/BedrockBoot/Assets/Icon/macOS/BedrockBoot.Icon.macOS.1024.png"
CONFIG="Release"
BUILD_TYPE="Release"
CI_MODE=0
VERSION="2.0.0"
OUTPUT_DIR="$ROOT_DIR/artifacts/macos"
SELF_CONTAINED="true"
MAKE_DMG=0
MAKE_PKG=0
NO_BUILD=0
DO_SIGN=1
XODUS_DIR=""
if [[ -d "$HOME/needs" ]]; then
  XODUS_DIR="$HOME/needs"
fi

case "$(uname -m)" in
  arm64) RID="osx-arm64" ;;
  x86_64) RID="osx-x64" ;;
  *) RID="osx-x64" ;;
esac

while [[ $# -gt 0 ]]; do
  case "$1" in
    --rid|--config|-c|--version|-v|--output|-o|--build-type|--xodus-dir)
      if [[ $# -lt 2 || -z "$2" || "$2" == --* ]]; then
        printf '[ERROR] %s requires a value.\n' "$1" >&2
        exit 1
      fi
      ;;
  esac
  case "$1" in
    --build-type)
      BUILD_TYPE="$2"
      shift 2
      ;;
    --ci)
      CI_MODE=1
      shift
      ;;
    --rid)
      RID="$2"
      shift 2
      ;;
    --config|-c)
      CONFIG="$2"
      shift 2
      ;;
    --version|-v)
      VERSION="$2"
      shift 2
      ;;
    --output|-o)
      OUTPUT_DIR="$2"
      shift 2
      ;;
    --no-self-contained)
      SELF_CONTAINED="false"
      shift
      ;;
    --dmg)
      MAKE_DMG=1
      shift
      ;;
    --pkg)
      MAKE_PKG=1
      shift
      ;;
    --no-build)
      NO_BUILD=1
      shift
      ;;
    --no-sign)
      DO_SIGN=0
      shift
      ;;
    --xodus-dir)
      XODUS_DIR="$2"
      shift 2
      ;;
    -h|--help)
      sed -n '4,20p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'
      exit 0
      ;;
    *)
      echo "未知参数: $1" >&2
      exit 1
      ;;
  esac
done

case "$RID" in
  osx-arm64) NATIVE_ARCH="arm64"; DMG_ARCH="arm64" ;;
  osx-x64) NATIVE_ARCH="x86_64"; DMG_ARCH="x86_64" ;;
  *) echo "[ERROR] Unsupported RID: $RID" >&2; exit 1 ;;
esac
case "$BUILD_TYPE" in
  Release|Preview) ;;
  *) echo "[ERROR] Build type must be Release or Preview." >&2; exit 1 ;;
esac
case "$CONFIG" in
  Release|Debug) ;;
  *) echo "[ERROR] Configuration must be Release or Debug." >&2; exit 1 ;;
esac
if [[ ! "$VERSION" =~ ^[0-9]+(\.[0-9]+){1,3}$ ]]; then
  echo "[ERROR] Version must contain 2-4 numeric components." >&2
  exit 1
fi
if [[ -z "$OUTPUT_DIR" || "$OUTPUT_DIR" == / ]]; then
  echo "[ERROR] An explicit non-root output directory is required." >&2
  exit 1
fi
if [[ "$CI_MODE" -eq 1 ]]; then
  if [[ "$(uname -s)" != Darwin || "$(uname -m)" != "$NATIVE_ARCH" ]]; then
    echo "[ERROR] CI packaging requires a native macOS $NATIVE_ARCH runner." >&2
    exit 1
  fi
  if [[ "$DO_SIGN" -ne 1 || "$SELF_CONTAINED" != true ]]; then
    echo "[ERROR] CI packaging requires a signed, self-contained app." >&2
    exit 1
  fi
fi

if [[ "$NO_BUILD" -eq 0 ]]; then
  if command -v dotnet >/dev/null 2>&1; then
    DOTNET_BIN="$(command -v dotnet)"
  elif [[ -x "$HOME/.dotnet/dotnet" ]]; then
    DOTNET_BIN="$HOME/.dotnet/dotnet"
    export PATH="$HOME/.dotnet:$PATH"
  else
    echo "[ERROR] 未找到 dotnet SDK，请先安装 .NET 10 SDK。" >&2
    exit 1
  fi
fi

TMP_DIR="$(mktemp -d "${TMPDIR:-/tmp}/bedrockboot-package.XXXXXX")"
MOUNT_DIR="$TMP_DIR/mount"
MOUNT_ACTIVE=0
detach_dmg() {
  if [[ "$MOUNT_ACTIVE" -eq 1 ]]; then
    hdiutil detach "$MOUNT_DIR" >/dev/null 2>&1 ||
      hdiutil detach "$MOUNT_DIR" -force >/dev/null 2>&1 || return 1
    MOUNT_ACTIVE=0
  fi
}
cleanup() {
  local result=$?
  if detach_dmg; then
    rm -rf -- "$TMP_DIR"
  else
    echo "[ERROR] Could not detach $MOUNT_DIR; leaving temporary files intact." >&2
    result=1
  fi
  return "$result"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

PUBLISH_DIR="$TMP_DIR/publish"
APP_BUNDLE="$OUTPUT_DIR/${APP_NAME}.app"
CONTENTS_DIR="$APP_BUNDLE/Contents"
MACOS_DIR="$CONTENTS_DIR/MacOS"
RESOURCES_DIR="$CONTENTS_DIR/Resources"

# Only replace our own bundle, never an arbitrary directory or a symlink target.
if [[ -L "$APP_BUNDLE" ]]; then
  echo "[ERROR] Refusing to replace a symlink: $APP_BUNDLE" >&2
  exit 1
fi
if [[ "$NO_BUILD" -eq 0 && -e "$APP_BUNDLE" ]]; then
  EXISTING_ID="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$CONTENTS_DIR/Info.plist" 2>/dev/null || true)"
  if [[ "$EXISTING_ID" != "$BUNDLE_ID" ]]; then
    echo "[ERROR] Refusing to replace an unrecognized bundle: $APP_BUNDLE" >&2
    exit 1
  fi
fi

if [[ "$NO_BUILD" -eq 1 ]]; then
  if [[ ! -d "$APP_BUNDLE" ]]; then
    echo "[ERROR] --no-build 需要先存在已构建的应用：$APP_BUNDLE" >&2
    exit 1
  fi
  echo "==> [SKIP] 跳过编译与组装，直接使用已有: $APP_BUNDLE"
else
echo "==> [1/5] 发布 ${APP_NAME} (${CONFIG}, ${RID}, self-contained=${SELF_CONTAINED})..."
"$DOTNET_BIN" publish "$PROJECT" \
  -c "$CONFIG" \
  -r "$RID" \
  --self-contained "$SELF_CONTAINED" \
  -p:Version="$VERSION" \
  -p:BuildType="$BUILD_TYPE" \
  -o "$PUBLISH_DIR"

echo "==> [2/5] 组装 ${APP_BUNDLE}..."
mkdir -p "$OUTPUT_DIR"
rm -rf "$APP_BUNDLE"
mkdir -p "$MACOS_DIR" "$RESOURCES_DIR"
cp -R "$PUBLISH_DIR"/. "$MACOS_DIR/"
chmod +x "$MACOS_DIR/$APP_NAME"

if [[ -n "$XODUS_DIR" && -d "$XODUS_DIR" && -f "$XODUS_DIR/xgameruntime.dll" ]]; then
  echo "==> [2.5/5] 嵌入 Xodus 联机认证组件（来源: ${XODUS_DIR}）..."
  XODUS_RES_DIR="$RESOURCES_DIR/xodus"
  mkdir -p "$XODUS_RES_DIR"
  cp -f "$XODUS_DIR/xgameruntime.dll" "$XODUS_RES_DIR/xgameruntime.dll"
  if [[ "$RID" == "osx-arm64" && -f "$XODUS_DIR/xodus-service-arm64" ]]; then
    cp -f "$XODUS_DIR/xodus-service-arm64" "$XODUS_RES_DIR/xodus-service"
    chmod +x "$XODUS_RES_DIR/xodus-service"
  elif [[ "$RID" == "osx-x64" && -f "$XODUS_DIR/xodus-service-x86_64" ]]; then
    cp -f "$XODUS_DIR/xodus-service-x86_64" "$XODUS_RES_DIR/xodus-service"
    chmod +x "$XODUS_RES_DIR/xodus-service"
  elif [[ -f "$XODUS_DIR/xodus-service" ]]; then
    cp -f "$XODUS_DIR/xodus-service" "$XODUS_RES_DIR/xodus-service"
    chmod +x "$XODUS_RES_DIR/xodus-service"
  fi
  if [[ -f "$XODUS_DIR/xodus-cli" ]]; then
    cp -f "$XODUS_DIR/xodus-cli" "$XODUS_RES_DIR/xodus-cli"
    chmod +x "$XODUS_RES_DIR/xodus-cli"
  fi
  echo "macrock-xodus" > "$XODUS_RES_DIR/.xgameruntime-flavor"
else
  echo "[INFO] 未检测到本地 Xodus 组件目录（可用 --xodus-dir 指定离线嵌入）；运行时将在「一键配置 macOS Wine 环境」中自动从 Release 下载。"
fi

APPNAME_DYLIB_SRC="$MACOS_DIR/Native/libbb_appname.dylib"
if [[ ! -f "$APPNAME_DYLIB_SRC" ]]; then
  echo "[ERROR] 发布输出缺少本次编译的应用名注入库: $APPNAME_DYLIB_SRC" >&2
  exit 1
fi
echo "==> [2.6/5] 嵌入 Universal 应用名注入库 libbb_appname.dylib..."
lipo "$APPNAME_DYLIB_SRC" -verify_arch arm64 x86_64
NATIVE_RES_DIR="$RESOURCES_DIR/Native"
mkdir -p "$NATIVE_RES_DIR"
cp -f "$APPNAME_DYLIB_SRC" "$NATIVE_RES_DIR/libbb_appname.dylib"
chmod +x "$NATIVE_RES_DIR/libbb_appname.dylib"
if [[ "$DO_SIGN" -eq 1 ]]; then
  codesign --force --sign - "$APPNAME_DYLIB_SRC"
  codesign --force --sign - "$NATIVE_RES_DIR/libbb_appname.dylib"
fi

echo "==> [3/5] 生成应用图标 (.icns)..."
if [[ -f "$ICON_SRC" ]] && command -v sips >/dev/null 2>&1 && command -v iconutil >/dev/null 2>&1; then
  ICONSET_DIR="$TMP_DIR/${APP_NAME}.iconset"
  mkdir -p "$ICONSET_DIR"
  sips -z 16 16     "$ICON_SRC" --out "$ICONSET_DIR/icon_16x16.png" >/dev/null
  sips -z 32 32     "$ICON_SRC" --out "$ICONSET_DIR/icon_16x16@2x.png" >/dev/null
  sips -z 32 32     "$ICON_SRC" --out "$ICONSET_DIR/icon_32x32.png" >/dev/null
  sips -z 64 64     "$ICON_SRC" --out "$ICONSET_DIR/icon_32x32@2x.png" >/dev/null
  sips -z 128 128   "$ICON_SRC" --out "$ICONSET_DIR/icon_128x128.png" >/dev/null
  sips -z 256 256   "$ICON_SRC" --out "$ICONSET_DIR/icon_128x128@2x.png" >/dev/null
  sips -z 256 256   "$ICON_SRC" --out "$ICONSET_DIR/icon_256x256.png" >/dev/null
  sips -z 512 512   "$ICON_SRC" --out "$ICONSET_DIR/icon_256x256@2x.png" >/dev/null
  sips -z 512 512   "$ICON_SRC" --out "$ICONSET_DIR/icon_512x512.png" >/dev/null
  sips -z 1024 1024 "$ICON_SRC" --out "$ICONSET_DIR/icon_512x512@2x.png" >/dev/null
  iconutil -c icns "$ICONSET_DIR" -o "$RESOURCES_DIR/${APP_NAME}.icns"
else
  echo "[WARNING] 跳过图标生成（未找到图标源或 sips/iconutil）。"
fi

echo "==> [4/5] 写入 Info.plist..."
cat > "$CONTENTS_DIR/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>
    <string>${APP_NAME}</string>
    <key>CFBundleDisplayName</key>
    <string>${APP_NAME}</string>
    <key>CFBundleIdentifier</key>
    <string>${BUNDLE_ID}</string>
    <key>CFBundleExecutable</key>
    <string>${APP_NAME}</string>
    <key>CFBundleIconFile</key>
    <string>${APP_NAME}</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>CFBundleShortVersionString</key>
    <string>${VERSION}</string>
    <key>CFBundleVersion</key>
    <string>${VERSION}</string>
    <key>LSMinimumSystemVersion</key>
    <string>12.0</string>
    <key>NSHighResolutionCapable</key>
    <true/>
    <key>NSSupportsAutomaticGraphicsSwitching</key>
    <true/>
</dict>
</plist>
EOF

echo "==> [5/5] 签名&打包..."
if [[ "$DO_SIGN" -eq 1 ]]; then
  codesign --force --deep --sign - "$APP_BUNDLE"
else
  echo "[INFO] 已跳过 codesign 签名。"
fi

echo "[INFO] 已生成: $APP_BUNDLE"
fi

if [[ "$CI_MODE" -eq 1 ]]; then
  bash "$ROOT_DIR/tools/verify-macos-app.sh" "$APP_BUNDLE" "$RID" "$VERSION"
fi

if [[ "$MAKE_DMG" -eq 1 ]]; then
  echo "==> [DMG] 生成安装镜像..."
  DMG_STAGE="$TMP_DIR/dmg_stage"
  DMG_RW="$TMP_DIR/${APP_NAME}-rw.dmg"
  DMG_PATH="$OUTPUT_DIR/${APP_NAME}-${VERSION}-${RID}.dmg"
  if [[ "$CI_MODE" -eq 1 ]]; then
    DMG_PATH="$OUTPUT_DIR/${APP_NAME}-${DMG_ARCH}-macos.dmg"
  fi
  DMG_BG="$ROOT_DIR/assets/dmg-background.png"

  mkdir -p "$DMG_STAGE"
  cp -R "$APP_BUNDLE" "$DMG_STAGE/"
  ln -s /Applications "$DMG_STAGE/Applications"

  if [[ -f "$DMG_BG" ]]; then
    mkdir -p "$DMG_STAGE/.background"
    cp "$DMG_BG" "$DMG_STAGE/.background/background.png"
  fi

  if [[ -f "$RESOURCES_DIR/${APP_NAME}.icns" ]]; then
    cp "$RESOURCES_DIR/${APP_NAME}.icns" "$DMG_STAGE/.VolumeIcon.icns"
  fi

  hdiutil create -volname "$APP_NAME" -srcfolder "$DMG_STAGE" -ov -format UDRW -fs HFS+ "$DMG_RW" >/dev/null

  mkdir -p "$MOUNT_DIR"
  # Set before attaching so the EXIT trap also covers an interrupted attach.
  MOUNT_ACTIVE=1
  ATTACH_ARGS=(-readwrite -noverify -noautoopen -mountpoint "$MOUNT_DIR")
  if [[ "$CI_MODE" -eq 1 || "${CI:-false}" == true || "${GITHUB_ACTIONS:-false}" == true ]]; then
    ATTACH_ARGS+=(-nobrowse)
  fi
  hdiutil attach "${ATTACH_ARGS[@]}" "$DMG_RW" >/dev/null
  VOL_PATH="$MOUNT_DIR"

  if [[ -d "$VOL_PATH" ]]; then
    if command -v SetFile >/dev/null 2>&1 && [[ -f "$VOL_PATH/.VolumeIcon.icns" ]]; then
      SetFile -a C "$VOL_PATH" >/dev/null 2>&1 || true
    fi
    if [[ -d "$VOL_PATH/.background" ]] && command -v chflags >/dev/null 2>&1; then
      chflags hidden "$VOL_PATH/.background" >/dev/null 2>&1 || true
    fi

    # CI must never invoke Finder (hosted runners have no interactive desktop).
    if [[ "$CI_MODE" -eq 0 && "${CI:-false}" != true && "${GITHUB_ACTIONS:-false}" != true ]] && command -v osascript >/dev/null 2>&1; then
      OSA_ERR=""
      if ! OSA_ERR="$(osascript <<EOF 2>&1 >/dev/null
delay 1
tell application "Finder"
  set targetDisk to disk (name of (info for (POSIX file "$VOL_PATH" as alias)))
  tell targetDisk
    open
    set current view of container window to icon view
    set toolbar visible of container window to false
    set statusbar visible of container window to false
    set the bounds of container window to {200, 120, 860, 548}
    set viewOptions to the icon view options of container window
    set arrangement of viewOptions to not arranged
    set icon size of viewOptions to 112
    set text size of viewOptions to 13
    try
      set background picture of viewOptions to file ".background:background.png"
    end try
    set position of item "${APP_NAME}.app" of container window to {175, 195}
    set position of item "Applications" of container window to {485, 195}
    close
    open
    update without registering applications
    delay 1
    close
  end tell
end tell
EOF
)"; then
        echo "[WARNING] 跳过 Finder 窗口布局设置：${OSA_ERR:-未知错误}"
        if [[ "$OSA_ERR" == *"-1743"* ]]; then
          echo "[HINT] 请在「系统设置 → 隐私与安全性 → 自动化」中允许当前终端控制 Finder。"
        fi
      fi
    fi

    sync
    detach_dmg
  fi

  hdiutil convert "$DMG_RW" -format UDZO -imagekey zlib-level=9 -ov -o "$DMG_PATH" >/dev/null
  if [[ "$CI_MODE" -eq 1 ]]; then
    hdiutil verify "$DMG_PATH" >/dev/null
    MOUNT_ACTIVE=1
    hdiutil attach -readonly -noverify -noautoopen -nobrowse -mountpoint "$MOUNT_DIR" "$DMG_PATH" >/dev/null
    bash "$ROOT_DIR/tools/verify-macos-app.sh" "$MOUNT_DIR/${APP_NAME}.app" "$RID" "$VERSION"
    [[ -L "$MOUNT_DIR/Applications" && "$(readlink "$MOUNT_DIR/Applications")" == /Applications ]]
    [[ -s "$MOUNT_DIR/.VolumeIcon.icns" ]]
    detach_dmg
  fi
  echo "[INFO] 已生成 DMG: $DMG_PATH"
fi

if [[ "$MAKE_PKG" -eq 1 ]]; then
  echo "==> [PKG] 生成 macOS 原生安装程序..."
  PKG_STAGE="$TMP_DIR/pkg_stage"
  PKG_RES="$TMP_DIR/pkg_resources"
  PKG_COMP="$TMP_DIR/${APP_NAME}-component.pkg"
  PKG_PLIST="$TMP_DIR/component.plist"
  PKG_DIST="$TMP_DIR/distribution.xml"
  PKG_PATH="$OUTPUT_DIR/${APP_NAME}-${VERSION}-${RID}.pkg"

  mkdir -p "$PKG_STAGE/Applications" "$PKG_RES"
  cp -R "$APP_BUNDLE" "$PKG_STAGE/Applications/"

  # 禁用自动重定位，确保始终安装到 /Applications/BedrockBoot.app
  pkgbuild --analyze --root "$PKG_STAGE" "$PKG_PLIST" >/dev/null
  /usr/libexec/PlistBuddy -c "Set :0:BundleIsRelocatable false" "$PKG_PLIST" >/dev/null 2>&1 || true

  pkgbuild \
    --root "$PKG_STAGE" \
    --component-plist "$PKG_PLIST" \
    --identifier "$BUNDLE_ID" \
    --version "$VERSION" \
    --install-location "/" \
    "$PKG_COMP" >/dev/null

  cat > "$PKG_RES/welcome.html" <<HTML
<!DOCTYPE html>
<html>
<head><meta charset="utf-8"><style>
body { font-family: -apple-system, BlinkMacSystemFont, sans-serif; font-size: 13px; color: #1d1d1f; line-height: 1.6; }
h2 { margin: 0 0 8px; font-size: 18px; }
</style></head>
<body>
<h2>欢迎使用 BedrockBoot ${VERSION}! </h2>
<p>本向导将为您安装 <b>BedrockBoot.app</b>。</p>
<p>安装完成后，可在「应用程序」或启动台中打开BedrockBoot, 然后就可开始您的Minecraft BE之旅! </p>
</body>
</html>
HTML

  cat > "$PKG_RES/conclusion.html" <<HTML
<!DOCTYPE html>
<html>
<head><meta charset="utf-8"><style>
body { font-family: -apple-system, BlinkMacSystemFont, sans-serif; font-size: 13px; color: #1d1d1f; line-height: 1.6; }
h2 { margin: 0 0 8px; font-size: 18px; color: #1e7a48; }
</style></head>
<body>
<h2>安装完成！</h2>
<p><b>BedrockBoot</b> 已成功安装。</p>
<p>现在就开始您的 Minecraft BE 之旅吧！</p>
</body>
</html>
HTML

  LICENSE_XML=""
  if [[ -f "$ROOT_DIR/LICENSE" ]]; then
    cp "$ROOT_DIR/LICENSE" "$PKG_RES/LICENSE.txt"
    LICENSE_XML='<license file="LICENSE.txt"/>'
  fi

  cat > "$PKG_DIST" <<XML
<?xml version="1.0" encoding="utf-8"?>
<installer-gui-script minSpecVersion="2">
    <title>BedrockBoot ${VERSION}</title>
    <welcome file="welcome.html"/>
    ${LICENSE_XML}
    <conclusion file="conclusion.html"/>
    <options customize="never" require-scripts="false" hostArchitectures="$( [[ "$RID" == "osx-arm64" ]] && echo "arm64" || echo "x86_64" )"/>
    <domains enable_anywhere="true" enable_currentUserHome="true" enable_localSystem="true"/>
    <choices-outline>
        <line choice="default">
            <line choice="app"/>
        </line>
    </choices-outline>
    <choice id="default"/>
    <choice id="app" visible="false">
        <pkg-ref id="${BUNDLE_ID}"/>
    </choice>
    <pkg-ref id="${BUNDLE_ID}" version="${VERSION}" onConclusion="none">${APP_NAME}-component.pkg</pkg-ref>
</installer-gui-script>
XML

  rm -f "$PKG_PATH"
  productbuild \
    --distribution "$PKG_DIST" \
    --resources "$PKG_RES" \
    --package-path "$TMP_DIR" \
    "$PKG_PATH" >/dev/null

  echo "[INFO] 已生成安装程序: $PKG_PATH"
fi

echo "[INFO] 完成！"
