#!/usr/bin/env bash
set -euo pipefail

# ======================================================
# 构建 macOS BedrockBoot.app（可选生成 .dmg）
# 用法:
#   ./build-macos-app.sh [选项]
# 选项:
#   --rid <osx-x64|osx-arm64>   目标架构（默认按当前机器自动选择）
#   --config <Release|Debug>    构建配置（默认 Release）
#   --version <版本号>           Bundle 版本号（默认 2.0.0）
#   --output <输出目录>          输出目录（默认 ./artifacts/macos）
#   --no-self-contained         使用框架依赖发布（减小体积，需目标机已装 .NET 10）
#   --dmg                       额外生成可拖拽安装的 .dmg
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
VERSION="2.0.0"
OUTPUT_DIR="$ROOT_DIR/artifacts/macos"
SELF_CONTAINED="true"
MAKE_DMG=0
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
    --no-sign)
      DO_SIGN=0
      shift
      ;;
    --xodus-dir)
      XODUS_DIR="$2"
      shift 2
      ;;
    -h|--help)
      sed -n '4,18p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'
      exit 0
      ;;
    *)
      echo "未知参数: $1" >&2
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
  echo "[ERROR] 未找到 dotnet SDK，请先安装 .NET 10 SDK。" >&2
  exit 1
fi

TMP_DIR="$(mktemp -d)"
cleanup() {
  rm -rf "$TMP_DIR"
}
trap cleanup EXIT

PUBLISH_DIR="$TMP_DIR/publish"
APP_BUNDLE="$OUTPUT_DIR/${APP_NAME}.app"
CONTENTS_DIR="$APP_BUNDLE/Contents"
MACOS_DIR="$CONTENTS_DIR/MacOS"
RESOURCES_DIR="$CONTENTS_DIR/Resources"

echo "==> [1/5] 发布 ${APP_NAME} (${CONFIG}, ${RID}, self-contained=${SELF_CONTAINED})..."
"$DOTNET_BIN" publish "$PROJECT" \
  -c "$CONFIG" \
  -r "$RID" \
  --self-contained "$SELF_CONTAINED" \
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

echo "==> [5/5] 签名与打包..."
if [[ "$DO_SIGN" -eq 1 ]]; then
  codesign --force --deep --sign - "$APP_BUNDLE"
else
  echo "[INFO] 已跳过 codesign 签名。"
fi

echo "[INFO] 已生成: $APP_BUNDLE"

if [[ "$MAKE_DMG" -eq 1 ]]; then
  echo "==> [DMG] 生成美化拖拽安装镜像..."
  DMG_STAGE="$TMP_DIR/dmg_stage"
  DMG_RW="$TMP_DIR/${APP_NAME}-rw.dmg"
  DMG_PATH="$OUTPUT_DIR/${APP_NAME}-${VERSION}-${RID}.dmg"
  DMG_BG="$ROOT_DIR/assets/dmg-background.png"
  MOUNT_DIR="/Volumes/${APP_NAME}"

  mkdir -p "$DMG_STAGE"
  cp -R "$APP_BUNDLE" "$DMG_STAGE/"
  ln -s /Applications "$DMG_STAGE/Applications"

  if [[ -f "$DMG_BG" ]]; then
    mkdir -p "$DMG_STAGE/.background"
    cp "$DMG_BG" "$DMG_STAGE/.background/background.png"
  fi

  if [[ -f "$RESOURCES_DIR/AppIcon.icns" ]]; then
    cp "$RESOURCES_DIR/AppIcon.icns" "$DMG_STAGE/.VolumeIcon.icns"
  fi

  rm -f "$DMG_RW" "$DMG_PATH"

  # 尝试先卸载同名残留挂载卷
  if [[ -d "$MOUNT_DIR" ]]; then
    hdiutil detach "$MOUNT_DIR" -force >/dev/null 2>&1 || true
  fi

  hdiutil create -volname "$APP_NAME" -srcfolder "$DMG_STAGE" -ov -format UDRW -fs HFS+ "$DMG_RW" >/dev/null

  ATTACH_OUT="$(hdiutil attach -readwrite -noverify -noautoopen "$DMG_RW")"
  DEVICE="$(echo "$ATTACH_OUT" | awk '/\/Volumes\// {print $1; exit}')"
  VOL_PATH="$(echo "$ATTACH_OUT" | awk '/\/Volumes\// {for(i=3;i<=NF;i++) printf "%s%s", $i, (i==NF?"":" "); exit}')"

  if [[ -n "$VOL_PATH" && -d "$VOL_PATH" ]]; then
    if command -v SetFile >/dev/null 2>&1 && [[ -f "$VOL_PATH/.VolumeIcon.icns" ]]; then
      SetFile -a C "$VOL_PATH" >/dev/null 2>&1 || true
    fi
    if [[ -d "$VOL_PATH/.background" ]] && command -v chflags >/dev/null 2>&1; then
      chflags hidden "$VOL_PATH/.background" >/dev/null 2>&1 || true
    fi

    # 通过 Finder AppleScript 固定窗口大小、背景图与图标位置（无 GUI 的 CI 环境自动跳过）
    if command -v osascript >/dev/null 2>&1; then
      osascript <<EOF >/dev/null 2>&1 || echo "[WARNING] 跳过 Finder 窗口布局设置（可能处于无图形界面环境）。"
tell application "Finder"
  tell disk "$(basename "$VOL_PATH")"
    open
    set current view of container window to icon view
    set toolbar visible of container window to false
    set statusbar visible of container window to false
    set the bounds of container window to {200, 120, 860, 520}
    set viewOptions to the icon view options of container window
    set arrangement of viewOptions to not arranged
    set icon size of viewOptions to 104
    set text size of viewOptions to 13
    try
      set background picture of viewOptions to file ".background:background.png"
    end try
    set position of item "${APP_NAME}.app" of container window to {170, 196}
    set position of item "Applications" of container window to {490, 196}
    close
    open
    update without registering applications
    delay 1
    close
  end tell
end tell
EOF
    fi

    sync
    hdiutil detach "$DEVICE" >/dev/null 2>&1 || hdiutil detach "$VOL_PATH" -force >/dev/null 2>&1 || true
  fi

  hdiutil convert "$DMG_RW" -format UDZO -imagekey zlib-level=9 -o "$DMG_PATH" >/dev/null
  echo "[INFO] 已生成美化 DMG: $DMG_PATH"
fi

echo "[INFO] 完成！"
