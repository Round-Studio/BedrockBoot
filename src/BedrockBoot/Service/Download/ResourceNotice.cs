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
using BedrockBoot.Models.Global;
using OnePointUI.Avalonia.Base.Entry;

namespace BedrockBoot.Service.Download;

internal static class ResourceNotice
{
    public static void Installed(string name) => Show("Resource.Notice.Installed", name, NoticeType.Success);

    public static void Downloaded(string name) => Show("Resource.Notice.Downloaded", name, NoticeType.Success);

    public static void Failed(string name, Exception? error = null) =>
        Show("Shared.Status.Error.Title", error == null ? name : $"{name}\n{error.Message}", NoticeType.Error);

    private static void Show(string title, string message, NoticeType type) =>
        GlobalModel.MainWindow?.Notice.AddNotice(new NoticeInfo
        {
            Title = I18nManager.Instance[title],
            Message = message,
            NoticeType = type
        });
}
