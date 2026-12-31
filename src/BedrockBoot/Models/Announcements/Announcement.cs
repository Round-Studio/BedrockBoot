using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Enum.Config;

namespace BedrockBoot.Models.Announcements;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record AnnouncementTarget(string Channel, string? Version, string? MinVersion, string? MaxVersion)
{
    // Beta and release builds share the launcher's numeric (non-date) version stream.
    public bool Matches(UpdateType build, Version current)
    {
        if (Channel switch
            {
                "preview" => build != UpdateType.Preview,
                "release" or "beta" => build != UpdateType.Release,
                _ => true
            }) return false;

        if (Version != null)
            return MinVersion == null && MaxVersion == null && Parse(Version) == current;

        return (MinVersion == null || Parse(MinVersion) is { } min && current >= min)
            && (MaxVersion == null || Parse(MaxVersion) is { } max && current <= max);
    }

    private static Version? Parse(string value) =>
        System.Version.TryParse(value, out var version) && version.Revision >= 0 ? version : null;
}

internal sealed record AnnouncementText(string Title, string Content);
internal sealed record AnnouncementAction(string Url, Dictionary<string, string> Labels);

internal sealed record Announcement(string Id, DateTimeOffset PublishedAt, string Severity, bool ShowInLauncher,
    AnnouncementTarget[] Targets, Dictionary<string, AnnouncementText> Translations, AnnouncementAction[]? Actions,
    string Category = "announcement")
{
    public AnnouncementLevel Level => Severity switch
    {
        "critical" => AnnouncementLevel.Critical,
        "important" => AnnouncementLevel.Important,
        "notice" => AnnouncementLevel.Notice,
        _ => AnnouncementLevel.All
    };

    public bool ShouldNotify(ConfigEntry config)
    {
        var dismissed = Severity == "critical" ? config.MutedSecurityAnnouncements : config.ReadAnnouncements;
        return config.AnnouncementLevel.Rank() <= Level.Rank() && !dismissed.Contains(Id);
    }

    public bool Confirm(ConfigEntry config, bool mute) => Severity == "critical"
        ? mute && config.MutedSecurityAnnouncements.Add(Id)
        : config.ReadAnnouncements.Add(Id);

    public AnnouncementText Localize(string culture) => Translate(Translations, culture)!;

    public static T? Translate<T>(Dictionary<string, T> values, string culture) where T : class =>
        values.GetValueOrDefault(culture.Replace('_', '-')) ?? values.GetValueOrDefault("zh-CN")
            ?? values.GetValueOrDefault("en-US") ?? values.Values.FirstOrDefault();

    public static bool TrustedLink(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Host is "github.com" or "bb.roundstudio.top";

    public static IReadOnlyList<Announcement> ForVersion(IEnumerable<Announcement> feed, UpdateType build, Version current) =>
        feed.Where(item => item.Targets.Any(t => t?.Matches(build, current) == true))
            .OrderByDescending(item => item.Level.Rank()).ThenByDescending(item => item.PublishedAt)
            .DistinctBy(item => item.Id).ToArray();

    // An update targets a different version from the running launcher. Only an exact
    // version and an actual translation for the selected language can replace the original notes.
    public static string? UpdateSummary(IEnumerable<Announcement> feed, string tag, string culture)
    {
        var raw = tag.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(raw, out var version) || version.Revision < 0) return null;
        var channel = CheckUpdate.IsPreviewVersion(raw) ? UpdateType.Preview : UpdateType.Release;
        var locale = culture.Replace('_', '-');
        return feed.Where(item => item.Category == "changelog" && item.ShowInLauncher &&
                    item.Targets.Any(t => t?.Version != null && t.Matches(channel, version)))
            .OrderByDescending(item => item.PublishedAt)
            .Select(item => item.Translations.GetValueOrDefault(locale)?.Content)
            .FirstOrDefault(content => !string.IsNullOrWhiteSpace(content));
    }

    public static IReadOnlyList<Announcement> ParseFeed(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1)
            throw new InvalidDataException("Unsupported announcement schema");

        var items = new List<Announcement>();
        foreach (var element in root.GetProperty("announcements").EnumerateArray())
        {
            try
            {
                var item = element.Deserialize(AnnouncementJson.Default.Announcement);
                if (item is not { ShowInLauncher: true,
                        Severity: "normal" or "notice" or "important" or "critical", Translations.Count: > 0 }
                    || item.PublishedAt == default || string.IsNullOrWhiteSpace(item.Id)
                    || item.Translations.Values.Any(t => string.IsNullOrWhiteSpace(t?.Title)
                        || string.IsNullOrWhiteSpace(t.Content))
                    || item.Targets is not { Length: > 0 }
                    || (item.Category == "changelog" && item.Targets.Any(t => t?.Version == null))) continue;
                items.Add(item);
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"[Announcements] Skipping invalid entry: {ex.Message}");
            }
        }
        return items;
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Announcement))]
internal partial class AnnouncementJson : JsonSerializerContext;
