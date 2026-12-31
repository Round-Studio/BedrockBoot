using System.Net;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using BedrockBoot.Core.Global;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using BedrockBoot.Models.Announcements;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Views.Control.Widgets.DesktopWidgets;
using Round.SDK.Entity;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public class AnnouncementTests
{
    private static readonly Version Current = new(2026, 12, 26, 347);
    private static readonly AnnouncementTarget Preview = new("preview", null, null, null);

    private static Announcement Notice(string id, string severity = "normal") =>
        new(id, DateTimeOffset.UnixEpoch, severity, true, [Preview],
            new() { ["zh-CN"] = new(id, "### 标题\n- **内容**"), ["en-US"] = new(id, "Body") }, []);

    private static string Feed(params object[] entries) =>
        JsonSerializer.Serialize(new { schemaVersion = 1, announcements = entries }, JsonSerializerOptions.Web);

    [Fact]
    public void VersionRangesUseNumericInclusiveBoundsAndActualBuildChannel()
    {
        const string same = "2026.12.26.0347";
        Assert.True((Preview with { Version = same }).Matches(UpdateType.Preview, Current));
        Assert.True((Preview with { MinVersion = same, MaxVersion = same }).Matches(UpdateType.Preview, Current));
        Assert.False((Preview with { MaxVersion = "2026.12.20.0603" }).Matches(UpdateType.Preview, Current));
        Assert.False((Preview with { MinVersion = "2026.12.26.1000" }).Matches(UpdateType.Preview, Current));
        Assert.False((Preview with { Version = "bad" }).Matches(UpdateType.Preview, Current));
        Assert.False((Preview with { MinVersion = "1.0" }).Matches(UpdateType.Preview, Current));
        Assert.False((Preview with { Version = same, MaxVersion = same }).Matches(UpdateType.Preview, Current));
        Assert.False(Preview.Matches(UpdateType.Release, Current));
        Assert.False(Preview.Matches(UpdateType.Debug, Current));
        var beta = new AnnouncementTarget("beta", null, null, "2.1.11.102");
        Assert.True(beta.Matches(UpdateType.Release, new Version(2, 1, 11, 102)));
        Assert.False(beta.Matches(UpdateType.Release, new Version(2, 1, 11, 103)));
        Assert.True((beta with { Channel = "release" }).Matches(UpdateType.Release, new Version(2, 1, 11, 9)));
    }

    [Fact]
    public void MixedFeedIsIsolatedSortedAndDeduplicated()
    {
        var first = Notice("a") with { Targets = [Preview, Preview] };
        var json = Feed(first, null!, first, Notice("e", "notice"), new { targets = 123 }, Notice("unknown", "other"),
            Notice("hidden") with { ShowInLauncher = false }, Notice("b", "important"), Notice("c", "critical"),
            Notice("d", "important") with { PublishedAt = DateTimeOffset.UnixEpoch.AddDays(1) });
        var items = Announcement.ParseFeed(json, UpdateType.Preview, Current);
        Assert.Equal(new[] { "c", "d", "b", "e", "a" }, items.Select(a => a.Id));
        Assert.Equal("Body", items[0].Localize("en_US").Content);
        Assert.Equal(items[0].Localize("zh_CN"), items[0].Localize("unknown"));
        Assert.False(Announcement.TrustedLink("file:///bad"));
        Assert.False(Announcement.TrustedLink("https://github.com.example.org/"));
        Assert.True(Announcement.TrustedLink("https://github.com/Round-Studio/BedrockBoot/releases"));
    }

    [Theory]
    [InlineData(AnnouncementLevel.All, 4)]
    [InlineData(AnnouncementLevel.Notice, 3)]
    [InlineData(AnnouncementLevel.Important, 2)]
    [InlineData(AnnouncementLevel.Critical, 1)]
    [InlineData(AnnouncementLevel.None, 0)]
    public void NotificationLevelIsIndependentOfWidget(AnnouncementLevel level, int count)
    {
        var config = new ConfigEntry { AnnouncementLevel = level };
        var items = new[] { Notice("1"), Notice("2", "important"), Notice("3", "critical"), Notice("4", "notice") };
        Assert.Equal(count, items.Count(a => a.ShouldNotify(config)));
    }

    [Theory]
    [InlineData(0, AnnouncementLevel.All, 0)]
    [InlineData(1, AnnouncementLevel.Important, 2)]
    [InlineData(2, AnnouncementLevel.Critical, 3)]
    [InlineData(3, AnnouncementLevel.None, 4)]
    [InlineData(4, AnnouncementLevel.Notice, 1)]
    public void PersistedLevelsKeepTheirMeaning(int stored, AnnouncementLevel expected, int index)
    {
        var config = JsonSerializer.Deserialize<ConfigEntry>($"{{\"announcementLevel\":{stored}}}")!;
        Assert.Equal(expected, config.AnnouncementLevel);
        Assert.Equal(index, config.AnnouncementLevel.Rank());
        Assert.Equal(expected, AnnouncementLevels.Ordered[index]);
    }

    [AvaloniaFact]
    public void ConfirmationAndOptOutSurviveRestart()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var config = new ConfigEntity<ConfigEntry>(path);
            Assert.Equal(AnnouncementLevel.Notice, config.Data.AnnouncementLevel);
            var notice = Notice("updates", "notice");
            Assert.True(notice.ShouldNotify(config.Data));
            Assert.False(Notice("general").ShouldNotify(config.Data));
            Assert.True(notice.Confirm(config.Data, false));
            config.Data.AnnouncementLevel = AnnouncementLevel.All;
            var normal = Notice("normal");
            var important = Notice("important", "important");
            var alert = Notice("alert", "critical");
            Assert.True(normal.Confirm(config.Data, false));
            Assert.True(important.Confirm(config.Data, false));
            Assert.False(alert.Confirm(config.Data, false));
            config.Save();
            config = new ConfigEntity<ConfigEntry>(path);
            Assert.False(notice.ShouldNotify(config.Data));
            Assert.False(normal.ShouldNotify(config.Data));
            Assert.False(important.ShouldNotify(config.Data));
            Assert.True(alert.ShouldNotify(config.Data));
            Assert.True(alert.Confirm(config.Data, true));
            config.Save();
            config = new ConfigEntity<ConfigEntry>(path);
            Assert.False(alert.ShouldNotify(config.Data));
            Assert.True(Notice("another", "critical").ShouldNotify(config.Data));
        }
        finally { File.Delete(path); }
    }

    [AvaloniaFact]
    public void PagerAndSecurityCheckboxFollowContent()
    {
        var widget = new WidgetAnnouncements();
        var pager = widget.FindControl<StackPanel>("Pager")!;
        var headline = widget.FindControl<TextBlock>("Headline")!;
        widget.SetItems([]);
        Assert.True(widget.FindControl<TextBlock>("Empty")!.IsVisible);
        widget.SetItems([Notice("A")]);
        Assert.False(pager.IsVisible);
        widget.SetItems([Notice("A"), Notice("B")]);
        Assert.True(pager.IsVisible);
        widget.FindControl<Button>("Next")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("B", headline.Text);
        var pip = Assert.IsType<Button>(widget.FindControl<StackPanel>("Pips")!.Children[0]);
        pip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("A", headline.Text);
        Assert.False(AnnouncementDialogs.CreateContent(Notice("A")).Item2.IsVisible);
        var (_, mute) = AnnouncementDialogs.CreateContent(Notice("B", "critical"));
        Assert.True(mute.IsVisible);
        Assert.False(mute.IsChecked);
    }

    [AvaloniaFact]
    public async Task HostWaitsForExistingDialogAndAcknowledgesEachNoticeOnce()
    {
        var original = GlobalModel.Config;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var host = new DialogHost();
        var window = new Window { Content = host, Width = 820, Height = 580 };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var alert = Notice("queue-alert", "critical");
        var important = Notice("queue-important", "important");
        Task<IReadOnlyList<Announcement>> Load() =>
            Task.FromResult<IReadOnlyList<Announcement>>([alert, important, Notice("queue-notice", "notice"), Notice("queue-general")]);

        async Task Dismiss(string title)
        {
            var box = host.FindControl<ContentControl>("DialogBox")!;
            while (box.Content == null) await Task.Delay(20, timeout.Token);
            window.UpdateLayout();
            var dialog = Assert.Single(host.GetVisualDescendants().OfType<DialogBorder>());
            var controls = dialog.GetVisualDescendants().ToArray();
            Assert.Contains(controls.OfType<TextBlock>(), t => t.Text == title);
            var close = Assert.Single(controls.OfType<Button>(), b => b.Name == "CloseBtn");
            close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        try
        {
            GlobalModel.Config = new ConfigEntity<ConfigEntry>(path);
            var config = GlobalModel.Config.Data;
            config.IsAgreeTerms = true;
            DialogHost.SetHost(host);
            window.Show();
            DialogHost.Show(new DialogInfo { Title = "existing", CloseButtonText = "OK" });
            var sequence = AnnouncementDialogs.ShowPendingAsync(Load);
            await AnnouncementDialogs.ShowPendingAsync(Load);
            await Dismiss("existing");
            Assert.Empty(config.ReadAnnouncements);
            await Dismiss(alert.Id);
            Assert.True(alert.ShouldNotify(config));
            Assert.Empty(config.ReadAnnouncements);
            await Dismiss(important.Id);
            await Dismiss("queue-notice");
            await sequence.WaitAsync(timeout.Token);
            Assert.Contains(important.Id, config.ReadAnnouncements);
            while (host.IsVisible) await Task.Delay(20, timeout.Token);
            await AnnouncementDialogs.ShowPendingAsync(Load).WaitAsync(timeout.Token);
            Assert.False(host.IsVisible);
        }
        finally
        {
            DialogHost.SetHost(null);
            GlobalModel.Config = original;
            window.Close();
            File.Delete(path);
        }
    }

    private sealed class Handler : HttpMessageHandler
    {
        public string? Body { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(Body == null ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body) });
    }

    [Fact]
    public async Task CacheExpiresAndAnEmptyFeedWithdrawsNotices()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var handler = new Handler { Body = Feed(Notice("alert", "critical")) };
        using var client = new HttpClient(handler);
        Task<IReadOnlyList<Announcement>> Load() =>
            AnnouncementService.LoadAsync(client, path, UpdateType.Preview, Current);
        try
        {
            Assert.Single(await Load());
            handler.Body = "broken";
            Assert.Single(await Load());
            handler.Body = null;
            Assert.Single(await Load());
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddHours(-25));
            Assert.Empty(await Load());
            handler.Body = Feed(Notice("A"));
            Assert.Single(await Load());
            handler.Body = Feed();
            Assert.Empty(await Load());
            handler.Body = null;
            Assert.Empty(await Load());
        }
        finally { File.Delete(path); }
    }
}
