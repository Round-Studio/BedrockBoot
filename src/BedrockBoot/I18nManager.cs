/*
 * BedrockBoot - A launcher for Minecraft Bedrock Edition.
 * Copyright (C) 2025-2026 Round-Studio
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using BedrockBoot.Localization;
using BedrockBoot.Localization.Avalonia;

namespace BedrockBoot;

/// <summary>
///     兼容门面：保留既有调用点（<c>Instance["Key"]</c>），实现委托给
///     <see cref="BedrockBoot.Localization.LocalizationContext" /> 与
///     <see cref="BedrockBoot.Localization.Avalonia.LanguageService" />。
/// </summary>
/// <remarks>
///     新代码请直接使用 <see cref="BedrockBoot.Localization.Localizer" />（核心库，UI 框架无关），
///     这样库项目（BedrockBoot.Core / Windows / Linux 等）无需引用主程序即可查串。
/// </remarks>
public class I18nManager : INotifyPropertyChanged
{
    /// <summary>清单异常时的兜底语言。</summary>
    private static string DefaultCulture => LanguageService.Current.Options.BaselineCulture;

    /// <summary>
    ///     "跟随系统"的语言键：不是真实语言代码，只作为选择项存储在配置里，
    ///     实际生效语言在启动 / 切换时通过 <see cref="ResolveSystemCulture" /> 解析。
    /// </summary>
    public const string FollowSystemKey = "auto";

    /// <summary>一门语言的注册项。</summary>
    public class LanguageItem : INotifyPropertyChanged
    {
        private string _displayName = string.Empty;

        /// <summary>在语言选择器中显示的文本。</summary>
        public string DisplayName
        {
            get => _displayName;
            set
            {
                if (_displayName == value) return;
                _displayName = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
            }
        }

        /// <summary>语言代码，如 <c>zh_CN</c>；"跟随系统"为 <see cref="FollowSystemKey" />。</summary>
        public string Code { get; set; } = string.Empty;

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>已注册语言，按 <see cref="AddLanguage" /> 的注册顺序排列。</summary>
    public static Dictionary<string, LanguageItem> LanguageDict { get; } = new();

    /// <summary>进程级单例，仅用于保持旧的调用写法。</summary>
    public static I18nManager Instance { get; } = new();

    /// <summary>查串，缺失时返回键名。</summary>
    public string this[string key] => Localizer.Get(key);

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>切换语言。</summary>
    public void SystemLanguage(string key)
    {
        var culture = ResolveLanguage(key);
        var service = LanguageService.Current;

        // 切到常规语言就意味着退出调试预览：覆盖层的优先级高于所有来源，
        // 不清掉的话选完语言界面还是预览文件里的旧文案。
        if (service.IsDebugging)
            service.StopDebugLanguage();

        if (!service.Cultures.Contains(culture))
        {
            var displayName = LanguageDict.TryGetValue(culture, out var item) ? item.DisplayName : culture;
            service.Cultures.Register(culture, displayName);
        }

        var application = Application.Current;
        if (application is null)
        {
            LocalizationLog.Warn($"切换语言 {culture} 失败：Application 尚未初始化");
            return;
        }

        if (service.IsStarted)
            service.SetCulture(culture);
        else
            service.Start(application, culture);

        OnPropertyChanged("Item[]");
    }

    /// <summary>以 URI 的形式指定语言。</summary>
    [Obsolete("改用 SystemLanguage(culture) 或 DebugLanguage(path)")]
    public void SystemLanguageUri(Uri uri)
    {
        if (uri.IsFile)
        {
            DebugLanguage(uri.LocalPath);
            return;
        }

        SystemLanguage(Path.GetFileNameWithoutExtension(uri.ToString()));
    }

    /// <summary>用本地语言文件预览并开启热重载。</summary>
    public void DebugLanguage(string pathOrUri)
    {
        var localPath = pathOrUri.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            ? new Uri(pathOrUri).LocalPath
            : Path.GetFullPath(pathOrUri);

        LanguageService.Current.DebugLanguage(localPath);
    }

    /// <summary>把语言清单搬成界面可绑定的结构，并订阅查串变化。</summary>
    /// <remarks>
    ///     语言清单已外置到 <c>BedrockBoot.Localization/Resources/I18n/cultures.json</c>，
    ///     文案来源也已由 <see cref="LocalizationContext" /> 自动注册；
    ///     因此本方法不再硬编码语言，也不需要注册任何 <c>avares</c> 目录——加一门语言
    ///     只需在清单里加一行并放一个 <c>{code}.axaml</c>。
    /// </remarks>
    public static void AddLanguage()
    {
        var service = LanguageService.Current;
        var cultures = service.Cultures;

        // "跟随系统"排在第一个：它不是清单里的真实语言，仅作为选择项存在，
        // 实际生效语言由 <see cref="ResolveLanguage" /> 在切换 / 启动时解析。
        LanguageDict[FollowSystemKey] = new LanguageItem
        {
            DisplayName = Localizer.Get(FollowSystemDisplayNameKey),
            Code = FollowSystemKey
        };

        foreach (var entry in cultures.Entries)
        {
            LanguageDict[entry.Culture] = new LanguageItem
            {
                DisplayName = entry.DisplayName,
                Code = entry.Culture,
            };
        }

        if (LanguageDict.Count == 1)
        {
            // 清单损坏且兜底清单也失效时的最后一道防线：至少留一条可选。
            LocalizationLog.Warn("语言清单为空，退回基准语");
            LanguageRegister(cultures.GetDisplayName(DefaultCulture), DefaultCulture);
        }

        service.CultureChanged += (_, _) =>
        {
            Instance.OnPropertyChanged("Item[]");

            // "跟随系统"的显示名要跟着当前语言走（跟随系统 / Follow System），
            // LanguageItem 实现了 INPC，下拉框里那一项会就地刷新。
            if (LanguageDict.TryGetValue(FollowSystemKey, out var item))
                item.DisplayName = Localizer.Get(FollowSystemDisplayNameKey);
        };
    }

    /// <summary>"跟随系统"显示名使用的键。</summary>
    public const string FollowSystemDisplayNameKey = "Setting.Language.FollowSystem";

    /// <summary>
    ///     解析配置里存储的语言键：<see cref="FollowSystemKey" /> 解析为系统语言，
    ///     未注册的代码回退到基准语。需要拿真实语言代码的消费点
    ///     （翻译目标语、README 选语、启动提示等）都应经过这里，不要直接读配置值。
    /// </summary>
    public static string ResolveLanguage(string? key)
    {
        if (string.Equals(key, FollowSystemKey, StringComparison.OrdinalIgnoreCase))
            return ResolveSystemCulture();

        return !string.IsNullOrEmpty(key) && LanguageService.Current.Cultures.Contains(key)
            ? key
            : DefaultCulture;
    }

    /// <summary>
    ///     把系统 UI 语言映射到已注册的启动器语言：先精确匹配（zh-CN → zh_CN），
    ///     再退到同语种的第一个变体（zh-HK → yue_HK、en-GB → en_US），
    ///     都没有时用回退语言兜底。
    /// </summary>
    public static string ResolveSystemCulture()
    {
        var cultures = LanguageService.Current.Cultures;

        try
        {
            var name = System.Globalization.CultureInfo.CurrentUICulture.Name;
            if (!string.IsNullOrWhiteSpace(name))
            {
                var normalized = name.Replace('-', '_');
                if (cultures.Contains(normalized))
                    return normalized;

                var neutral = normalized.Split('_')[0];
                var variant = cultures.Entries
                    .Select(entry => entry.Culture)
                    .FirstOrDefault(culture => culture != null &&
                                               culture.StartsWith(neutral + "_", StringComparison.OrdinalIgnoreCase));
                if (variant != null)
                    return variant;
            }
        }
        catch (Exception ex)
        {
            LocalizationLog.Warn($"解析系统语言失败：{ex.Message}");
        }

        return LanguageService.Current.Options.FallbackCulture;
    }

    /// <summary>登记一门清单之外的语言（供外部模块使用）。</summary>
    public static void LanguageRegister(string languageName, string key)
    {
        LanguageService.Current.Cultures.Register(key, languageName);
        LanguageDict[key] = new LanguageItem
        {
            DisplayName = languageName,
            Code = key,
        };
    }

    /// <summary>触发属性变更通知。</summary>
    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
