<p align="center">
  <img src="assets/BedrockBoot.Icon.256x.png" alt="BedrockBoot Logo" width="120"/>
</p>

<h1 align="center">BedrockBoot v2</h1>

<p align="center">
  <b>Industrial Grade Minecraft Bedrock Edition Launcher for Windows & Linux</b>
  <br/>
  <b>一个基于 BedrockLauncher.Core 二次开发的基岩版启动器</b>
</p>
<div align="center">

[![Release](https://img.shields.io/github/v/release/Round-Studio/BedrockBoot?logo=github&style=flat-square&color=007ec6)](https://github.com/Round-Studio/BedrockBoot/releases)
[![Stars](https://img.shields.io/github/stars/Round-Studio/BedrockBoot?logo=github&style=flat-square&color=ffd700)](https://github.com/Round-Studio/BedrockBoot/stargazers)
[![Downloads](https://img.shields.io/github/downloads/Round-Studio/BedrockBoot/total?logo=github&style=flat-square&color=44cc12)](https://github.com/Round-Studio/BedrockBoot/releases)
[![License](https://img.shields.io/badge/License-GPL%203.0-ff7a35?style=flat-square)](LICENSE)

**社区与支持**

[![Discord](https://img.shields.io/badge/Discord-BedrockBoot-5865F2?style=flat-square&logo=discord)](https://discord.gg/AJ4KHXDV8v)
[![Afdian](https://img.shields.io/badge/Afdian-支持下我们-946ce6?style=flat-square&logo=afdian)](https://afdian.com/a/yjq666)
[![Bilibili](https://img.shields.io/badge/Bilibili-Dime12022-00A4DB?style=flat-square&logo=bilibili)](https://space.bilibili.com/1527364468)

**QQ 群**

[![一群](https://img.shields.io/badge/一群-245839607-00A4DB?style=flat-square&logo=qq)](...)
[![二群](https://img.shields.io/badge/二群-686090554-00A4DB?style=flat-square&logo=qq)](...)
[![三群](https://img.shields.io/badge/三群-1131735807-00A4DB?style=flat-square&logo=qq)](...)
[![开发交流群](https://img.shields.io/badge/Develop-开发交流群-00A4DB?style=flat-square&logo=qq)](...)

</div>

---
[English](README_EN.md) | 简体中文
---

# 简介

**BedrockBoot** 是一款为 **Windows** 与 **Linux** 构建的 Minecraft 基岩版高性能启动器。项目旨在帮助用户高效启动 Minecraft Bedrock。  
启动器内集成 **游戏** 与 **CurseForge** 资源下载入口，为用户提供快捷体验  
甚至还有 **PaperConnect** 联机服务，抛弃传统的 Xbox 联机，让联机体验更加舒适  
多目录管理，多实例并存，整合包、资源包、模组统统不在话下  

*\* PaperConnect 联机是与 **BMCBL** 共同开发的一款 Xbox 联机替代方案*

# 支持平台

## Windows

| 版本 | 架构 | 支持情况 |
|---|---|---|
|Windows 11 24H2 / 25H2 或以上|x64|✅ 完整支持|
|Windows 10 21H2 / 22H2|x64|✅ 完整支持|
|其他 Windows 8.x、7 或更低版本|x64|⚠️ 计划性支持|

## Linux

| 发行版 | 架构 | 支持情况 |
|---|---|---|
|Ubuntu 系发行版|x64|✅ 完整支持|
|Arch Linux 或其他发行版|x64|⚠️ 非主力支持|

## macOS

| 系统 | 架构 | 支持情况 |
|---|---|---|
| macOS | x64 | ✅ 完整支持 |
| macOS | arm64 | ⚠️ 未测试 |

✅ 完整支持：完整的提供支持，并优先修复此类系统所遇到的问题  
⚠️ 非主力支持：仅在开发者有余力时会考虑支持  
⚠️ 计划性支持：在计划范围内，并且已经有初步进度  
⚠️ 未测试：理论支持/能跑，但无实际完整测试  
❌ 不支持：这些平台基本无法正常使用，甚至可能无法启动。

# 特色功能

| 功能               | 支持性       | 简述                                                                                                                               |
|--------------------|--------------|------------------------------------------------------------------------------------------------------------------------------------|
| 下载游戏           | ✅️           | GDK，UWP 类型的游戏均支持，全版本均可完整支持                                                                                      |
| 下载资源           | ✅️           | 在 CurseForge 中下载游戏资源，基岩版启动器首创                                                                                     |
| 管理游戏支持包     | ✅️           | 在启动器内管理游戏内资源，包括资源包，行为包，皮肤包 (4D)，存档，世界模版，截图，服务器                                            |
| 资源转换           | ✅️ (Windows) | 可直接在启动器中使用 Java 与基岩版的资源转换。现已支持存档的相互转换，Java 资源包转换至基岩版。甚至还能翻译资源包，行为包          |
| 共享数据| ✅️ | 当多个实例处于同一个游戏目录下时，可对这些游戏进行资源共享。将重复的资源文件汇聚一堂，降低磁盘占用|
| 存档管理           | ✅️           | 在启动器内可直接对存档进行备份，设置                                                                                               |
| 鼠标锁             | ✅️ (Windows) | 进行鼠标锁，防止鼠标脱离游戏窗口                                                                                                   |
| 多目录，多实例共存 | ✅️           | 可添加多个游戏目录，并同时运行多个不同的 Minecraft 实例                                                                            |
| 联机               | ✅️           | 内置联机组件，可与 BMCBL 一同联机，可不使用 Xbox                                                                                   |
| 版本隔离           | ✅️ (Windows) | 将每一个不同的游戏实例隔离开，实现游戏资源不互通 (可理解为 Java 版的版本隔离)                                                      |
| 多账户管理，切换   | ✅️           | 在 Windows 与 Linux 平台均已支持在启动器内登录 XBOX 账户以及切换游戏使用的账户，并进行线上游戏模式                                 |
| 快捷启动           | ✅️            | 支持把单个版本导出启动快捷方式或作为小部件钉在主页，右键开始菜单或者任务栏上的启动器直接启动特定版本                                 |
| 跨平台支持         | ✅️           | 现支持 Windows 与 Linux 平台，Linux 平台使用 ProtonGDK 组件实现 GDK 运行                                                           |
| 兼容其他启动器     | ✅️           | 兼容其他第三方基岩版启动器，例如 BMCBL，LeviLauncher (未完全支持)                                                                  |
| 运行时补全         | ✅️           | 启动游戏前会自动检测当前的启动环境，自动补全缺失的运行组件，保证游戏运行                                                           |
| 启动器插件         | ✅️           | 可在启动器内下载到官方上架的插件，可用于拓展启动器                                                                                 |
| 高度个性化         | ✅️           | 可高度个性化启动器，包括显示字体，背景，背景音乐等等。甚至背景还能 3D 视差。还可以将您当前的个性化设置导出成主题包，分享给您的好友 |
| LeviLamina         | ✅️           | 支持在实例中安装，管理，加载 LeviLamina 及其模组                                                                                   |
| DllMods            | ✅️           | 支持在启动器内安装，下载，管理和启动各种 DllMod                                                                                    |
| 存档地图编辑与预览 | ❌️           | 在启动器内预览与编辑存档，在未来会支持（在做了.jpg）                                                                               |

✅️表示支持，❌️表示不支持

# 相关链接

* **官网**：[BedrockBoot 官方网站](https://roundstudio.top/bedrockboot)
* **文档**：[BedrockBoot 帮助文档](https://docs.roundstudio.top/docs/product/bb)
* **隐私策略**：[BedrockBoot 隐私策略](https://docs.roundstudio.top/docs/product/bb/privacyPolicy)

# 下载

你可以从以下官方渠道获取 BedrockBoot 的编译产物：

| 渠道 | 链接 |
| --- | --- |
| **官方下载门户** | [Round Studio Download](https://bb.roundstudio.top/download) |
| **GitHub Releases** | [GitHub Release Assets](https://github.com/Round-Studio/BedrockBoot/releases) |
| **Arch Linux ([AUR](https://aur.archlinux.org/packages/bedrockboot))** (非官方维护) | ```paru -S bedrockboot```|

# 参与贡献

BedrockBoot 是一个开源且社区驱动的项目，欢迎任何形式的贡献：

* **反馈**：通过 [GitHub Issues](https://github.com/Round-Studio/BedrockBoot/issues) 提交缺陷报告或功能建议。
* **贡献**：Fork 本仓库并提交 Pull Request。请在提交前确保代码通过基础单元测试。
* **技术栈**：C# / C++ / .NET / [Avalonia](https://github.com/avaloniaui/avalonia)。

# 构建项目

如果您希望自行编译或调试项目：

1. 安装 [Visual Studio 2022](https://visualstudio.microsoft.com/) 或 [Rider](https://www.jetbrains.com/rider/) 并确保以安装 `.NET 桌面开发` 负载。
2. 确保已安装 **.NET 10.0 SDK**。
3. 克隆并编译：
   ```bash
   git clone --recursive https://github.com/Round-Studio/BedrockBoot.git -b 2.0-develop
   cd ./BedrockBoot
   dotnet build -c Release
   ```

# 开源协议

该程序基于 **GPLv3** 开源协议发布，并包含以下附加条款：
1. **标识修改**：分发修改版本时，必须以合理方式修改程序名称或版本号。
2. **版权声明**：不得移除或遮盖程序内置的版权声明信息。

# 统计数据

![Alt](https://repobeats.axiom.co/api/embed/9cf3f2fb07cf8b3c64e0c91e887f24c85610d2e2.svg "Repobeats analytics image")

# 贡献者

[![](https://contrib.rocks/image?repo=Round-Studio/BedrockBoot)](https://github.com/PCL-Community/PCL-CE/graphs/contributors)

---
<p align="right"><i>Refined by Round Studio Architecture</i></p>
