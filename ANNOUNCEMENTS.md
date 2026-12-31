# 发布 BedrockBoot 公告

在 `website` 分支编辑 [public/announcements.json](public/announcements.json)。官网部署后，主页和带公告功能的启动器读取 [公告数据](https://bb.roundstudio.top/announcements.json)。后续发布或撤回只需更新该文件并部署官网。旧版启动器不会自动获得公告功能。

1. 复制一条现有公告，分配从未使用过的 `id`。修正措辞或补翻译时保留 ID，需要重新提醒时使用新 ID。
2. 填写带时区的 ISO 8601 时间、等级、可见性、适用范围及各语言原文。时间用于排序和展示，不能用来预约发布。
3. 在官网目录运行 `npm test` 和 `npm run build`，用 `npm run dev` 检查首页及语言切换。部署后检查上面的数据地址是否返回 JSON。
4. 撤回时删除条目或关闭对应显示开关。空的 `announcements` 数组可撤回全部公告。启动器每次运行共用一次下载，失败时最多使用 24 小时内的本地缓存。

## 字段与推送规则

根对象包含 `schemaVersion: 1` 及 `announcements` 数组。每条公告的字段如下。

| 字段 | 填写方式 |
| --- | --- |
| `id` | 唯一且稳定的非空字符串，所有翻译共用 |
| `publishedAt` | 例如 `2026-12-26T03:50:46+08:00` |
| `severity` | `normal` 普通、`notice` 通知、`important` 重要、`critical` 安全漏洞 |
| `showOnWebsite` | 仅为 `true` 时出现在官网，不受版本和已读记录限制 |
| `showInLauncher` | 仅为 `true` 且命中目标版本时进入启动器 |
| `targets` | 目标数组，任意一项匹配即可，空数组不向启动器推送 |
| `translations` | 以语言代码为键，每种语言有 `title` 和 `content` |
| `actions` | 可选操作数组，每项为 HTTPS `url` 和多语言 `labels`。仅允许 github.com 和 bb.roundstudio.top 的标准 HTTPS 地址 |

两个显示开关都只控制界面。JSON 是公开文件，不能包含密钥或未公开信息。

## 版本

按实际运行的程序版本筛选。用户选择的更新源不会改变匹配结果。日期版用 `preview`，普通数字版用 `release`。目前启动器没有独立的测试版构建标记，`beta` 与 `release` 匹配同一数字版渠道。调试构建不模拟发布版。

每个目标都要指定 `channel`。版本是四段数字组成的字符串，按数字比较，前导零保留用于展示。只填渠道即命中该渠道所有版本。精确匹配用 `version`，范围用 `minVersion` 和 / 或 `maxVersion`，上下界都包含在内。两种写法不能混用。

```json
[
  { "channel": "preview", "version": "2026.12.26.0347" },
  { "channel": "release", "minVersion": "2.1.10.0", "maxVersion": "2.1.11.102" }
]
```

## 内容与通知

语言代码为 `zh-CN`、`zh-TW`、`en-US`、`ja-JP`、`ru-RU`、`yue-HK`。缺少本地化时依次尝试简体中文、英语和第一份可用译文。正文支持换行、行首 `### ` 标题、`- ` 列表和 `**加粗**`。链接统一用 `actions` 提供，正文不解析 HTML。

新配置默认选择“通知”，弹出通知、重要及安全漏洞公告。已有配置保留原来的选择。按安全漏洞、重要、通知、普通的顺序展示，同级按时间倒序排列。普通、通知及重要公告确认一次后不再主动弹出。安全漏洞每次启动提醒，直至勾选“不再显示此公告”并确认。用户可在“设置 → 通用 → 软件更新”调整等级。主页的“启动器公告”小部件可主动回看所有适用公告，包括已读或已关闭提醒的公告。
