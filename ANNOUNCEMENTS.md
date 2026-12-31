# BedrockBoot `announcements.json` 编写与调试指南

公告数据保存在官网 `website` 分支的 [public/announcements.json](public/announcements.json)。部署后，官网与支持公告功能的启动器从 [announcements.json](https://bb.roundstudio.top/announcements.json) 读取数据。修改文案、调整推送范围和撤回公告都不需要重新编译启动器。

## 先选对文件

| 想做什么 | 编辑哪个文件 | 如何看到变更 |
| --- | --- | --- |
| 调试官网源码 | 官网项目的 `public/announcements.json` | 在官网目录运行 `npm run dev`，刷新首页或 `/announcements` |
| 调试公告测试包 | 与测试版 `BedrockBoot.exe` 同目录的 `announcements.json` | 完全退出测试版，再启动 |
| 同时调试两端 | 让本地预览服务和测试版读取同一个文件，或手动同步两份 JSON | 网页刷新，测试版重启 |
| 发布公告 | 官网项目的 `public/announcements.json` | 提交到官网发布分支并部署，检查线上 JSON 是否包含新 ID |

这几份文件不会自动同步。定制的本机联调服务可能直接读取 EXE 旁的 JSON。用浏览器打开当前预览站点的 `/announcements.json`，搜索公告 ID，可以确认该站点正在读取哪份数据。独立离线 HTML 使用生成时的快照。

## 快速示例

下面是一份可单独保存的测试文件，只有一条普通公告，面向预览版 `2026.12.26.0347`。要把它加入已有文件，只复制 `announcements` 数组中的对象，保留其他条目。使用 UTF-8、英文双引号和英文逗号，不要写注释或尾随逗号。

```json
{
  "schemaVersion": 1,
  "announcements": [
    {
      "id": "demo-thursday-01",
      "publishedAt": "2026-12-31T13:00:00+08:00",
      "severity": "normal",
      "showOnWebsite": true,
      "showInLauncher": true,
      "targets": [
        { "channel": "preview", "version": "2026.12.26.0347" }
      ],
      "translations": {
        "zh-CN": {
          "title": "疯狂星期四",
          "content": "今天是星期四！\n\n**这是一条本地测试公告。**"
        },
        "en-US": {
          "title": "Crazy Thursday",
          "content": "It’s Thursday!\n\n**This is a local test announcement.**"
        }
      },
      "actions": []
    }
  ]
}
```

**预期结果**　官网全部公告页和匹配版本的启动器小部件都能看到这条公告。若要测试弹窗，在“设置 → 通用 → 高级 → 公告等级”选择“显示所有公告”。要用默认设置测试一次性弹窗，把测试副本的 `severity` 改为 `notice`。已经确认过的测试公告可换一个新 ID 再试。

## 字段速查

根对象的 `schemaVersion` 固定为数字 `1`，`announcements` 是数组。下表中的必填项按官网仓库的发布约定列出。

| 字段 | 类型 | 必填 | 作用 |
| --- | --- | --- | --- |
| `id` | 字符串 | 是 | 非空、全局唯一、各语言共用。已读和不再提醒都按此 ID 保存 |
| `publishedAt` | 字符串 | 是 | 带时区的 ISO 8601 时间，用于排序和显示 |
| `severity` | 字符串 | 是 | `normal`、`notice`、`important`、`critical` 之一，控制弹窗等级 |
| `expiresAt` | 字符串或 `null` | 否 | 带时区的 ISO 8601 过期时间。到达该时刻即停止展示，省略或填 `null` 表示长期有效 |
| `category` | 字符串 | 否 | 常规公告可省略，更新日志填 `changelog` |
| `showOnWebsite` | 布尔值 | 是 | 为 `true` 时进入官网公开列表 |
| `showInLauncher` | 布尔值 | 是 | 为 `true` 时允许启动器读取，仍需匹配版本 |
| `targets` | 数组 | 是 | 启动器推送范围。仅官网展示时可填 `[]` |
| `translations` | 对象 | 是 | 以语言代码为键，每种语言提供标题与正文 |
| `actions` | 数组 | 否 | 外部链接按钮，不需要时省略或填 `[]` |

`true` 和 `false` 不加引号。两个可见性开关只控制界面，部署后的 JSON 可公开访问。不要把密钥、个人信息或未公开内容写进文件。

## 限时公告

在公告对象中添加 `expiresAt`，与 `publishedAt` 同级。例如，想让星期四的活动在北京时间星期五零点结束，可以在示例公告中使用下面两个时间字段。

```json
{
  "publishedAt": "2026-12-31T13:00:00+08:00",
  "expiresAt": "2027-01-01T00:00:00+08:00"
}
```

- `publishedAt` 用于排序和显示，填未来的时间不会推迟发布。只有 `expiresAt` 控制到期。
- 用大写 `Z` 表示 UTC，或明确写出时区偏移。示例中的截止时刻等同于 `2026-12-31T16:00:00Z`。两端按设备时钟比较，当前时间大于或等于截止时刻就隐藏公告。
- 省略 `expiresAt` 或填 `null` 时公告长期有效。空字符串、无时区的时间和无效日期会导致该条公告被跳过。官网仓库测试也会报告错误。
- 到期后，官网首页和全部公告页移除该条，首页可补上同类型中仍有效的最新公告。启动器不再弹出该条，小部件同步移除，过期的更新摘要会回退到原始日志。缓存不会延长有效期。
- 到期不会删除 JSON 中的原文，也不会清除已读记录。要发起新一轮活动，请使用新 ID。旧版启动器可能忽略新字段，若需要兼容旧版，请在活动结束后从发布文件撤回该条。

## 展示位置与提醒等级

官网的“全部公告”按发布时间从新到旧列出所有尚未过期的官网可见条目。首页按普通、通知、重要、安全漏洞、更新日志分别选最新的一条。更新日志单独占一个位置，不占用普通公告的位置。官网不根据用户的启动器版本筛选。

| `severity` | 界面等级 | 新配置默认弹出 | 确认后的行为 |
| --- | --- | --- | --- |
| `normal` | 普通 | 否 | 仅在“显示所有公告”下主动弹出，确认后不再提醒 |
| `notice` | 通知 | 是 | 确认后不再提醒 |
| `important` | 重要 | 是 | 确认后不再提醒 |
| `critical` | 安全漏洞 | 是 | 每次启动提醒，勾选“不再显示此公告”并确认后停止 |

新配置默认选择“通知”，已有设置会保留。其他选择包括显示全部、仅重要及安全漏洞、仅安全漏洞、关闭全部提醒。启动器先按等级从高到低排列，同级按发布时间倒序逐条弹出。同一条公告在一次启动中最多主动弹出一次。小部件仍可回看符合版本要求的公告，包括已读和已关闭提醒的条目。

活动、玩笑和日常动态建议用 `normal`。只在本地专门测试安全提醒时使用模拟的 `critical` 条目，避免将测试内容发布到真实用户的安全提醒中。

## 版本匹配

`targets` 中任意一个目标匹配即可。每个目标必须有 `channel`。启动器按运行中的程序版本判断渠道，切换更新源不会改变当前版本的公告。

| 渠道 | 适用版本 |
| --- | --- |
| `preview` | 日期形式的预览版，如 `2026.12.26.0347` |
| `release` | 非日期形式的发布版，如 `2.1.11.102` |
| `beta` | 当前与 `release` 共用数字版渠道，不能单独区分测试版 |

只有 `channel` 表示该渠道所有版本。覆盖全部发布版和预览版时，分别写 `release` 和 `preview` 两个目标。普通非日期 Debug 构建不会匹配这些发布渠道。

| 需求 | 单个目标对象 |
| --- | --- |
| 所有预览版 | `{"channel":"preview"}` |
| 仅指定版本 | `{"channel":"preview","version":"2026.12.26.0347"}` |
| 指定版本及以下 | `{"channel":"beta","maxVersion":"2.1.11.102"}` |
| 指定版本及以上 | `{"channel":"release","minVersion":"2.1.11.102"}` |
| 闭区间 | `{"channel":"release","minVersion":"2.1.10.0","maxVersion":"2.1.11.102"}` |

版本写为四段数字字符串，不带 `v`。比较按数字进行，`0347` 与 `347` 等价。上下限均包含边界。`version` 不能与 `minVersion` 或 `maxVersion` 混用。目标内只能使用这四个字段，多写未知字段可能导致启动器跳过整条公告。

## 多语言与按钮

每种译文的 `title` 和 `content` 都必须是非空字符串。如果暂时没有某种语言的翻译，省略对应语言对象，不要留下空白占位符。官网仓库测试要求至少提供 `zh-CN` 和 `en-US`，按钮标签也应提供这两种语言。

- 官网支持 `zh-CN`、`zh-TW`、`en-US`。启动器另支持 `yue-HK`、`ja-JP`、`ru-RU`。
- 普通展示优先使用当前语言，缺少时依次尝试简体中文、英语和第一份可用译文。官网优先使用同一译文中的 `websiteTitle`，缺省时使用 `title`。
- 正文支持 `\n` 换行、行首 `### ` 标题、`- ` 列表和 `**加粗**`。正文不解析 HTML。可点击链接应放在 `actions` 中。
- 主页小部件的正文预览保留换行、段落空行、标题、列表和粗体。拖动右下角可调整尺寸，宽 1 或 2 格，高 2 至 4 格，默认 2×2。文字超出可见区域时，末尾显示省略号。点击标题或正文可查看完整公告。

以下数组可直接作为 `actions` 的值。

```json
[
  {
    "url": "https://github.com/Round-Studio/BedrockBoot/releases",
    "labels": {
      "zh-CN": "查看发布记录",
      "en-US": "View releases"
    }
  }
]
```

启动器和官网的公告按钮只允许标准 HTTPS 地址，主机名须精确匹配 `github.com`、`bb.roundstudio.top` 或 `afdian.com`，不能携带用户名、密码或非默认端口。子域名和相似域名不会自动获得许可。其他地址会被过滤，公告正文仍可显示。

例如，在 `actions` 数组中加入以下对象可显示爱发电按钮。

```json
{
  "url": "https://afdian.com/a/yjq666",
  "labels": {
    "zh-CN": "打开爱发电",
    "en-US": "Open Afdian"
  }
}
```

## 更新日志与翻译摘要

将下面的对象加入 `announcements` 数组即可定义一条更新日志。示例使用独立 ID，实际发布时同一版本保留一条对应记录。

```json
{
  "id": "demo-preview-2026-12-26-0347",
  "publishedAt": "2026-12-26T03:50:46+08:00",
  "category": "changelog",
  "severity": "normal",
  "showOnWebsite": true,
  "showInLauncher": true,
  "targets": [
    { "channel": "preview", "version": "2026.12.26.0347" }
  ],
  "translations": {
    "zh-CN": {
      "title": "感谢更新到预览版 2026.12.26.0347",
      "websiteTitle": "预览版 2026.12.26.0347 已发布",
      "content": "### 新功能\n- 新增 CurseForge 资源简介中文翻译。\n### 修复\n- 修复多用户功能不可用的问题。"
    },
    "en-US": {
      "title": "Thank you for updating to preview 2026.12.26.0347",
      "websiteTitle": "Preview 2026.12.26.0347 is now available",
      "content": "### New features\n- Added Chinese translations for CurseForge summaries.\n### Fixes\n- Fixed multi-user functionality."
    }
  }
}
```

- **更新前**，启动器按准备安装的版本查找精确匹配的 `changelog`。当前语言有译文且有完整日志时，默认勾选“显示简略信息”，展示 `content`。复选框固定在弹窗内容区底部，只有上方正文可滚动。取消勾选可查看完整原始日志，重新勾选可返回摘要。没有对应译文时直接显示原始日志。只有译文时显示摘要和发布页链接。查看摘要不会把公告标记为已读。
- **更新后**，匹配当前运行版本时，启动器公告使用 `title` 和 `content`，弹窗仍受普通等级限制。
- **官网**使用 `websiteTitle` 和 `content`。正文要适用于这三种场景，把感谢语留在启动器标题里。

更新日志的每个目标都要用 `version` 精确匹配。官网仓库测试还要求 `severity` 为 `normal`，各译文均提供 `websiteTitle`。

## 发布、撤回与排错

1. 在官网仓库中编辑 [public/announcements.json](public/announcements.json)。新增公告使用新 ID。修改错字、补翻译时保留原 ID，需要重新推送时再换 ID。
2. 在官网根目录运行 `npm test` 和 `npm run build`。测试读取仓库的 `public` 文件，不会自动校验 EXE 旁的副本。测试通过后仍要检查按钮、语言切换和版本匹配。
3. 部署官网后打开 [线上数据](https://bb.roundstudio.top/announcements.json)，核对版本和 ID。撤回时删除对应条目，或将相应开关改为 `false`。空数组 `"announcements": []` 会撤回全部公告。
4. 正式启动器每次运行共用一份下载结果。下载或解析失败时，最多回退到 24 小时内的缓存。网络恢复后重启启动器可重新获取数据。

| 现象 | 优先检查 |
| --- | --- |
| 官网源码里找不到本机预览中的公告 | 核对预览服务实际读取的文件及 EXE 旁的副本 |
| 两端都看不到限时公告 | 检查 `expiresAt` 的日期、时区和设备时钟，确认尚未到期 |
| 全部公告里有，首页没有 | 查看同类型中是否有发布时间更晚的条目 |
| 官网能看到，启动器没有 | 检查 `showInLauncher`、实际版本、渠道、四段版本格式、非空译文 |
| 小部件有，启动时没弹窗 | 检查设置等级、是否已确认、是否勾选过不再显示、是否已在本次启动展示 |
| 正文有，按钮消失 | 检查 HTTPS 域名、端口和对应语言的 `labels` |
| 更新弹窗没有摘要 | 检查目标版本、`category`、当前语言原文、`showInLauncher` 和网络状态 |
| 测试版改完没变化 | 确认保存为 UTF-8，彻底退出再启动。缺少外部文件时测试版读取内置快照，文件存在但 JSON 损坏时会跳过加载 |

## 从源码构建公告测试版

在启动器项目根目录运行以下 PowerShell 命令。按本机目录调整官网文件路径，版本号改成需要验证的目标版本。使用独立输出目录，避免覆盖已有的本地测试文件。

```powershell
$feed = (Resolve-Path ../BedrockBoot-Website-Announcements/public/announcements.json).Path
dotnet publish src/BedrockBoot/BedrockBoot.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -p:Version=2026.12.26.0347 "-p:AnnouncementPreviewFile=$feed" -o ./preview
Copy-Item -LiteralPath $feed -Destination ./preview/announcements.json
```

测试版使用独立的 `BedrockBoot2.AnnouncementPreview` 配置目录。把完整原始日志保存为 EXE 旁的 `changelog.md`，再打开“设置 → 通用 → 软件更新 → 检查更新”，即可模拟当前测试版本的更新弹窗。此预览不会下载或安装更新。正式构建只读取线上数据和缓存。
