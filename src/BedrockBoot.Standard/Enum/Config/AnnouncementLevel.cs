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
using System.Collections.ObjectModel;

namespace BedrockBoot.Standard.Enum.Config;

// Values are persisted in Config.json. They are not severity ranks.
public enum AnnouncementLevel
{
    All = 0,
    Notice = 4,
    Important = 1,
    Critical = 2,
    None = 3
}

public static class AnnouncementLevels
{
    public static ReadOnlyCollection<AnnouncementLevel> Ordered { get; } =
        Array.AsReadOnly<AnnouncementLevel>([AnnouncementLevel.All, AnnouncementLevel.Notice,
            AnnouncementLevel.Important, AnnouncementLevel.Critical, AnnouncementLevel.None]);

    public static int Rank(this AnnouncementLevel level)
    {
        var index = Ordered.IndexOf(level);
        return index >= 0 ? index : Ordered.IndexOf(AnnouncementLevel.Notice);
    }
}
