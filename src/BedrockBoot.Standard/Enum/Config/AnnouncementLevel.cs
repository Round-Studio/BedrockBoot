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
