using System;

namespace BedrockBoot.Standard.Enum.Config;

[Flags]
public enum CacheCleanupCategories
{
    None = 0,
    Images = 1,
    Versions = 2,
    Translations = 4,
    GamePackages = 8,
    Default = Images | Versions | Translations,
    All = Default | GamePackages
}
