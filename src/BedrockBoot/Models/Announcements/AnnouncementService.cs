using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using BedrockBoot.Core.Models;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Enum.Config;

namespace BedrockBoot.Models.Announcements;

internal static class AnnouncementService
{
    private const string Endpoint = "https://bb.roundstudio.top/announcements.json";
    private static readonly Lazy<Task<IReadOnlyList<Announcement>>> Feed = new(() =>
        Task.Run(async () =>
        {
            try
            {
                var assembly = typeof(AnnouncementService).Assembly;
                var build = CheckUpdate.GetBodyUpdateType();
                var version = assembly.GetName().Version!;
#if ANNOUNCEMENT_PREVIEW
                using var reader = new StreamReader(assembly.GetManifestResourceStream("BedrockBoot.Announcements.json")!);
                return Announcement.ParseFeed(await reader.ReadToEndAsync(), build, version);
#else
                using var client = new HttpClient(LauncherHttp.CreateHandler())
                {
                    Timeout = TimeSpan.FromSeconds(8),
                    MaxResponseContentBufferSize = 1024 * 1024
                };
                return await LoadAsync(client, Path.Combine(PathsList.RootConfigPath, "BedrockBoot.Cache", "announcements.json"),
                    build, version);
#endif
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Announcements] {ex.Message}");
                return Array.Empty<Announcement>();
            }
        }));

    public static Task<IReadOnlyList<Announcement>> GetAsync() => Feed.Value;

    internal static async Task<IReadOnlyList<Announcement>> LoadAsync(HttpClient client, string cache,
        UpdateType build, Version current)
    {
        string json;
        IReadOnlyList<Announcement> items;
        try
        {
            json = await client.GetStringAsync(Endpoint);
            items = Announcement.ParseFeed(json, build, current);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Announcements] Download failed: {ex.Message}");
            try
            {
                if (File.GetLastWriteTimeUtc(cache) >= DateTime.UtcNow.AddDays(-1))
                    return Announcement.ParseFeed(await File.ReadAllTextAsync(cache), build, current);
            }
            catch (Exception error)
            {
                Console.WriteLine($"[Announcements] Cache unavailable: {error.Message}");
            }
            return [];
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            await File.WriteAllTextAsync(cache + ".tmp", json);
            File.Move(cache + ".tmp", cache, true);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Announcements] Cache write failed: {ex.Message}");
        }
        return items;
    }
}
