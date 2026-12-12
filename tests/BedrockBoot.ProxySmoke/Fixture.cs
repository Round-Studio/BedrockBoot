using BedrockBoot.Standard.Enum.Config;

// Keep the production HTTP and download code, without the GUI or real mirror endpoints.
namespace BedrockBoot.Core.Global
{
    internal static class GlobalModel { public static FixtureConfig Config { get; } = new(); }
    internal sealed class FixtureConfig { public FixtureSettings Data { get; } = new(); }
    internal sealed class FixtureSettings
    {
        public bool IsUseStaticChunkDownload { get; set; }
        public GithubDownloadMode GithubDownloadMode { get; set; }
    }
}

namespace BedrockBoot.Localization
{
    internal static class Localizer
    {
        public static string Get(string key, params object[] args) => key + string.Join(" ", args);
    }
}

namespace BedrockBoot.Models.Global
{
    internal static class SourceList
    {
        public static string GetSourceDisplayName(string id) => id;
        public static Dictionary<string, string> UpdateDownloadSources { get; } = new()
        {
            ["Github"] = "{url}",
            ["Mirror"] = "https://mirror.invalid/{url}",
            ["Duplicate"] = "https://mirror.invalid/{url}",
            ["Route"] = "https://route.invalid/{route}"
        };
    }

    internal static class PathsList { public static string TempPath { get; set; } = null!; }
}
