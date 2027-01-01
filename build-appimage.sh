#!/bin/bash

# ======================================================
# 构建 BedrockBoot Linux AppImage (DotnetPackaging.Tool)
# 用法: ./build-appimage.sh [-version <版本号>] [/p:Key=Value ...]
# 示例: ./build-appimage.sh
#       ./build-appimage.sh -version 1.2.3
#       ./build-appimage.sh -version 1.2.3 /p:BuildType=Preview
#       ./build-appimage.sh ./publish/linux-x64 -version 2.0.0   (兼容传入自定义发布目录或旧参数)
# ======================================================

set -e

# 颜色输出
GREEN='\033[0;32m'
BLUE='\033[0;34m'
RED='\033[0;31m'
YELLOW='\033[1;33m'
NC='\033[0m'

print_info() { echo -e "${GREEN}[INFO]${NC} $1"; }
print_step() { echo -e "${BLUE}==>${NC} $1"; }
print_error() { echo -e "${RED}[ERROR]${NC} $1"; exit 1; }
print_warning() { echo -e "${YELLOW}[WARNING]${NC} $1"; }

# 默认值（BedrockBoot 专用）
DEFAULT_CSPROJ="./src/BedrockBoot/BedrockBoot.csproj"
DEFAULT_APP_NAME="BedrockBoot"
DEFAULT_ICON_PATH="./assets/BedrockBoot.Icon.512x.png"

RUNTIME="linux-x64"
CONFIGURATION="Release"
OUTPUT_DIR="./artifacts"
PUBLISH_DIR="./publish/${RUNTIME}/${CONFIGURATION}"
VERSION=""
EXTRA_MSBUILD_ARGS=""

# 解析参数（全部可选，未传时使用 BedrockBoot 默认配置）
INPUT_PATH=""
APP_NAME=""
ICON_PATH=""

while [[ $# -gt 0 ]]; do
    case $1 in
        -h|--help)
            echo "用法: $0 [-version <版本号>] [/p:Key=Value ...]"
            echo "默认: 项目=${DEFAULT_CSPROJ}  名称=${DEFAULT_APP_NAME}  图标=${DEFAULT_ICON_PATH}"
            echo "示例: $0"
            echo "      $0 -version 1.2.3"
            echo "      $0 -version 1.2.3 /p:BuildType=Preview"
            echo "      $0 ./publish/linux-x64 -version 2.0.0"
            exit 0
            ;;
        -version)
            VERSION="$2"
            shift 2
            ;;
        -p:*|/p:*)
            EXTRA_MSBUILD_ARGS="${EXTRA_MSBUILD_ARGS} $1"
            shift
            ;;
        *)
            if [ -z "${INPUT_PATH}" ]; then
                INPUT_PATH="$1"
            elif [ -z "${APP_NAME}" ]; then
                APP_NAME="$1"
            elif [ -z "${ICON_PATH}" ]; then
                ICON_PATH="$1"
            else
                print_error "未知参数: $1"
            fi
            shift
            ;;
    esac
done

# 应用 BedrockBoot 默认值
INPUT_PATH="${INPUT_PATH:-${DEFAULT_CSPROJ}}"
APP_NAME="${APP_NAME:-${DEFAULT_APP_NAME}}"
ICON_PATH="${ICON_PATH:-${DEFAULT_ICON_PATH}}"

if [ ! -e "${INPUT_PATH}" ]; then
    print_error "未找到项目文件或发布目录: ${INPUT_PATH}"
fi

# 自动补充 ~/.dotnet 和 ~/.dotnet/tools 到 PATH（兼容 macOS / Linux 手动安装的 .NET SDK）
if [ -d "${HOME}/.dotnet" ]; then
    export DOTNET_ROOT="${DOTNET_ROOT:-${HOME}/.dotnet}"
    export PATH="${HOME}/.dotnet:${HOME}/.dotnet/tools:${PATH}"
fi
if ! command -v dotnet &> /dev/null; then
    print_error "未找到 dotnet 命令，请先安装 .NET SDK 或将其加入 PATH。"
fi

# 创建输出目录
mkdir -p "${OUTPUT_DIR}"

# ======================================================
# 步骤 1: 安装 DotnetPackaging.Tool
# ======================================================
install_tool() {
    print_step "[1/4] 安装 DotnetPackaging.Tool..."
    
    if ! command -v dotnetpackager &> /dev/null; then
        dotnet tool install --global DotnetPackaging.Tool
        print_info "工具安装完成"
    else
        print_info "工具已安装，尝试更新到最新版本..."
        dotnet tool update --global DotnetPackaging.Tool 2>/dev/null || true
    fi
}

# ======================================================
# 步骤 2: 发布 .NET 项目（如果输入是 .csproj）
# ======================================================
publish_if_needed() {
    if [[ "${INPUT_PATH}" == *.csproj ]]; then
        print_step "[2/4] 发布 .NET 项目..."
        
        # 获取项目目录和名称
        PROJECT_DIR=$(dirname "${INPUT_PATH}")
        PROJECT_NAME=$(basename "${INPUT_PATH}" .csproj)
        
        # 如果未指定应用名称，使用项目名称
        if [ -z "${APP_NAME}" ]; then
            APP_NAME="${PROJECT_NAME}"
        fi
        
        # 构建发布命令
        PUBLISH_CMD="dotnet publish \"${INPUT_PATH}\" \
            -c ${CONFIGURATION} \
            -r ${RUNTIME} \
            --self-contained true \
            -p:PublishSingleFile=true \
            -p:DebugType=none \
            -o \"${PUBLISH_DIR}\""
        
        # 如果指定了版本，传递给发布过程
        if [ -n "${VERSION}" ]; then
            PUBLISH_CMD="${PUBLISH_CMD} -p:Version=${VERSION}"
            print_info "设置版本号: ${VERSION}"
        fi
        
        # 透传额外的 MSBuild 参数（如 /p:BuildType=Preview）
        if [ -n "${EXTRA_MSBUILD_ARGS}" ]; then
            PUBLISH_CMD="${PUBLISH_CMD} ${EXTRA_MSBUILD_ARGS}"
            print_info "额外 MSBuild 参数:${EXTRA_MSBUILD_ARGS}"
        fi
        
        eval ${PUBLISH_CMD}
        
        PUBLISH_DIR_ABS=$(realpath "${PUBLISH_DIR}")
        print_info "发布完成: ${PUBLISH_DIR_ABS}"
    else
        # 输入是目录，直接使用
        PUBLISH_DIR_ABS=$(realpath "${INPUT_PATH}")
        print_step "[2/4] 使用已有发布目录: ${PUBLISH_DIR_ABS}"
        
        # 如果未指定应用名称，尝试从目录名获取
        if [ -z "${APP_NAME}" ]; then
            APP_NAME=$(basename "${PUBLISH_DIR_ABS}")
        fi
    fi
}

# ======================================================
# 步骤 3: 打包为 AppImage
# ======================================================
package_appimage() {
    print_step "[3/4] 打包为 AppImage..."
    
    # 构建文件名（包含版本号）
    APP_NAME_SAFE="${APP_NAME// /_}"
    OUTPUT_APPIMAGE="${OUTPUT_DIR}/${APP_NAME_SAFE}-x86_64-linux.AppImage"
    
    # 构建命令参数
    CMD="dotnetpackager appimage \
        --directory \"${PUBLISH_DIR_ABS}\" \
        --output \"${OUTPUT_APPIMAGE}\" \
        --application-name \"${APP_NAME}\" \
        --summary \"Minecraft Bedrock Edition Launcher\""
    
    # 添加版本号参数
    if [ -n "${VERSION}" ]; then
        CMD="${CMD} --version \"${VERSION}\""
        print_info "设置 AppImage 版本: ${VERSION}"
    fi
    
    # 添加图标参数
    if [ -n "${ICON_PATH}" ] && [ -f "${ICON_PATH}" ]; then
        CMD="${CMD} --icon \"${ICON_PATH}\""
        MIME=$(file --mime-type -b "${ICON_PATH}")
        if [[ "${MIME}" != "image/png" ]]; then
            print_error "不受支持的图标格式"
        fi
        cp "${ICON_PATH}" "${PUBLISH_DIR_ABS}/bedrockboot.png"
        print_info "使用自定义图标: ${ICON_PATH}"
    fi
    
    eval ${CMD}
    
    if [ $? -eq 0 ]; then
        print_info "AppImage 生成成功: ${OUTPUT_APPIMAGE}"
    else
        print_error "打包失败"
    fi
}

# ======================================================
# 步骤 4: 设置权限并显示结果
# ======================================================
finalize() {
    print_step "[4/4] 完成..."
    
    chmod +x "${OUTPUT_APPIMAGE}"
    
    echo ""
    echo "=========================================="
    echo -e "${GREEN}✅ AppImage 构建完成！${NC}"
    echo "=========================================="
    echo "📦 输出文件: ${OUTPUT_APPIMAGE}"
    echo "📏 文件大小: $(du -h ${OUTPUT_APPIMAGE} | cut -f1)"
    if [ -n "${VERSION}" ]; then
        echo "🏷️  版本号: ${VERSION}"
    fi
    echo ""
    echo "🚀 测试运行:"
    echo "   ${OUTPUT_APPIMAGE}"
    echo "=========================================="
}

# ======================================================
# 主函数
# ======================================================
main() {
    echo "=========================================="
    echo "   BedrockBoot AppImage Builder"
    echo "=========================================="
    print_info "目标: ${INPUT_PATH} (${APP_NAME})"
    
    if [ -n "${VERSION}" ]; then
        print_info "目标版本: ${VERSION}"
    fi
    
    if [ -n "${EXTRA_MSBUILD_ARGS}" ]; then
        print_info "额外参数:${EXTRA_MSBUILD_ARGS}"
    fi
    
    install_tool
    publish_if_needed
    package_appimage
    finalize
}

main