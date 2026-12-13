// Only the launcher's config access and legacy part-file location are replaced.
namespace BedrockBoot.Core.Global
{
    internal static class GlobalModel { public static FixtureConfig Config { get; } = new(); }
    internal sealed class FixtureConfig { public FixtureSettings Data { get; } = new(); }
    internal sealed class FixtureSettings { public bool IsUseStaticChunkDownload { get; set; } }
}

namespace BedrockBoot.Models.Global
{
    internal static class PathsList { public static string TempPath { get; set; } = null!; }
}
