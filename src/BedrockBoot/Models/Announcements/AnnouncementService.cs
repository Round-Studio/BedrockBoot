using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using BedrockBoot.Core.Models;
using BedrockBoot.Models.Global;

namespace BedrockBoot.Models.Announcements;

internal static class AnnouncementService
{
    private const string Endpoint = "https://bb.roundstudio.top/announcements.json";
    private static readonly Lazy<Task<IReadOnlyList<Announcement>>> Feed = new(() =>
        Task.Run(async () =>
        {
            try
            {
#if ANNOUNCEMENT_PREVIEW
                var path = Path.Combine(AppContext.BaseDirectory, "announcements.json");
                if (File.Exists(path)) return Announcement.ParseFeed(await File.ReadAllTextAsync(path));
                var assembly = typeof(AnnouncementService).Assembly;
                using var reader = new StreamReader(assembly.GetManifestResourceStream("BedrockBoot.Announcements.json")!);
                return Announcement.ParseFeed(await reader.ReadToEndAsync());
#else
                using var client = new HttpClient(LauncherHttp.CreateHandler())
                {
                    Timeout = TimeSpan.FromSeconds(8),
                    MaxResponseContentBufferSize = 1024 * 1024
                };
                return await LoadAsync(client, Path.Combine(PathsList.RootConfigPath, "BedrockBoot.Cache", "announcements.json"));
#endif
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Announcements] {ex.Message}");
                return Array.Empty<Announcement>();
            }
        }));

    public static async Task<IReadOnlyList<Announcement>> GetAsync() =>
        Announcement.ForVersion(await Feed.Value, CheckUpdate.GetBodyUpdateType(),
            typeof(AnnouncementService).Assembly.GetName().Version!);

    public static async Task<AnnouncementSummary?> GetUpdateSummaryAsync(string tag, string culture)
    {
        try
        {
            var feed = await Feed.Value.WaitAsync(TimeSpan.FromSeconds(2));
            return Announcement.UpdateSummary(feed, tag, culture);
        }
        catch (TimeoutException)
        {
            // A slow feed must not delay or prevent an update.
            return null;
        }
    }

    internal static async Task<IReadOnlyList<Announcement>> LoadAsync(HttpClient client, string cache)
    {
        string json;
        IReadOnlyList<Announcement> items;
        try
        {
            json = await client.GetStringAsync(Endpoint);
            items = Announcement.ParseFeed(json);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Announcements] Download failed: {ex.Message}");
            try
            {
                if (File.GetLastWriteTimeUtc(cache) >= DateTime.UtcNow.AddDays(-1))
                    return Announcement.ParseFeed(await File.ReadAllTextAsync(cache));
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
