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

namespace BedrockBoot.Standard.Interface.Platform;

public interface ITrayService
{
    /// <summary>
    ///     在系统托盘创建图标。
    /// </summary>
    void Initialize();

    /// <summary>
    ///     通过托盘显示一条通知。
    /// </summary>
    void ShowNotification(string title, string message);

    /// <summary>
    ///     注册托盘右键菜单项，须在 Initialize 之前调用。
    /// </summary>
    void SetMenuItems(IReadOnlyList<TrayMenuItem> items);
}

/// <summary>
///     托盘右键菜单项。
/// </summary>
public sealed class TrayMenuItem
{
    /// <summary>菜单项文本；IsSeparator 时可为 null。</summary>
    public string? Text { get; init; }

    /// <summary>为 true 时渲染为分割线，忽略 Text 与 OnClick。</summary>
    public bool IsSeparator { get; init; }

    /// <summary>点击菜单项时触发，已在独立线程回调，调用方自行切换到 UI 线程。</summary>
    public Action? OnClick { get; init; }
}
