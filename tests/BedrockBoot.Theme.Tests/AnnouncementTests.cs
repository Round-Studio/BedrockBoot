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

using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using BedrockBoot.Views.Pages.SettingSubPage;
using Avalonia.Layout;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Standard.Entity.Config;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Style.Widgets;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using BedrockBoot.Core.Global;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Navigation;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using BedrockBoot.Models.Announcements;
using BedrockBoot.Views.Pages;
using BedrockBoot.Views.Pages.MainSubPage;
using FontIcon = OnePointUI.Avalonia.Styling.Controls.OnePointControls.FontIcon;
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
    public void ExpiredItemsCannotReappearInCachedFeedsOrUpdates()
    {
        var past = Notice("old", "critical") with
        {
            Category = "changelog", Targets = [Preview with { Version = "2026.12.26.0347" }],
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1)
        };
        var future = Notice("future") with { ExpiresAt = DateTimeOffset.UtcNow.AddDays(1).ToOffset(TimeSpan.FromHours(8)) };
        var malformed = new { expiresAt = "not-a-date", id = "broken" };
        var parsed = Announcement.ParseFeed(Feed(past, future, malformed, Notice("forever")));
        Assert.Equal(new[] { "future", "forever" }, parsed.Select(item => item.Id));
        Assert.False(past.ShouldNotify(new ConfigEntry()));
        Assert.Empty(Announcement.ForVersion([past], UpdateType.Preview, Current));
        Assert.Null(Announcement.UpdateSummary([past], "v2026.12.26.0347", "zh_CN"));
        Assert.True(AnnouncementDialogs.ShowAsync(past).IsCompletedSuccessfully);
    }

    [AvaloniaFact]
    public void WidgetHomeUsesOnlyTheWorkspaceMenuAndRestoresThePageMenu()
    {
        var original = GlobalModel.Config;
        var path = Path.GetTempFileName();
        try
        {
            GlobalModel.Config = new ConfigEntity<ConfigEntry>(path);
            var home = new MainHomePage();
            var menu = home.ContextMenu;
            Assert.NotNull(menu);
            GlobalModel.Config.Data.HomeConfig.HomeType = HomeType.Widgets;
            home.UpdateHome();
            Assert.NotNull(home.DesktopWorkspace);
            Assert.Null(home.ContextMenu);
            GlobalModel.Config.Data.HomeConfig.HomeType = HomeType.None;
            home.UpdateHome();
            Assert.Same(menu, home.ContextMenu);
        }
        finally
        {
            GlobalModel.Config = original;
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void WidgetAndDialogUseMatchingFluentIconsForEachSeverity()
    {
        var widget = new WidgetAnnouncements();
        var items = new[] { Notice("A", "critical"), Notice("B", "important"), Notice("C", "notice"), Notice("D") };
        widget.SetItems(items);
        var badge = widget.FindControl<Border>("Badge")!;
        var pager = widget.FindControl<LotsPageFrame>("Pager")!;
        var glyphs = new[] { "\uEA18", "\uE7BA", "\uEA8F", "\uE946" };
        for (var i = 0; i < items.Length; i++)
        {
            var body = Assert.IsType<StackPanel>(AnnouncementDialogs.CreateContent(items[i]).Item1.Content);
            var header = Assert.IsType<Grid>(body.Children[0]);
            var compact = Assert.IsType<Grid>(badge.Child);
            foreach (var row in new[] { header, compact })
            {
                var icon = Assert.Single(row.Children.OfType<FontIcon>());
                var caption = Assert.Single(row.Children.OfType<TextBlock>());
                Assert.Equal(glyphs[i], icon.Glyph);
                Assert.Equal(caption.Foreground, icon.Foreground);
            }
            Assert.EndsWith(items[i].PublishedAt.ToLocalTime().ToString("yyyy-MM-dd"),
                Assert.Single(header.Children.OfType<TextBlock>()).Text);
            pager.DownAction();
        }
    }

    [AvaloniaFact]
    public void AfdianAllowsOnlyTheExactHttpsHost()
    {
        const string url = "https://afdian.com/a/yjq666";
        Assert.True(Announcement.TrustedLink(url));
        Assert.False(Announcement.TrustedLink("http://afdian.com/a/test"));
        Assert.False(Announcement.TrustedLink("https://afdian.com.example.com"));
        Assert.False(Announcement.TrustedLink("https://user@afdian.com/"));
        Assert.False(Announcement.TrustedLink("https://afdian.com:8443/"));
        var item = Notice("action") with { Actions = [new(url, new() { ["zh-CN"] = "爱发电" })] };
        var body = Assert.IsType<StackPanel>(AnnouncementDialogs.CreateContent(item).Item1.Content);
        Assert.Equal(new Uri(url), Assert.Single(body.Children.OfType<HyperlinkButton>()).NavigateUri);
    }

    [AvaloniaFact]
    public async Task ExpiryClosesTheAnnouncementWithoutMarkingItRead()
    {
        var original = GlobalModel.Config;
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var host = new DialogHost();
        var window = new Window { Content = host, Width = 820, Height = 580 };
        try
        {
            GlobalModel.Config = new ConfigEntity<ConfigEntry>(path);
            DialogHost.SetHost(host);
            window.Show();
            var item = Notice("expires") with { ExpiresAt = DateTimeOffset.UtcNow.AddMilliseconds(400) };
            var task = AnnouncementDialogs.ShowAsync(item);
            Assert.True(host.IsVisible);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await task.WaitAsync(timeout.Token);
            while (host.IsVisible) await Task.Delay(20, timeout.Token);
            Assert.Empty(GlobalModel.Config.Data.ReadAnnouncements);
        }
        finally
        {
            DialogHost.SetHost(null);
            GlobalModel.Config = original;
            window.Close();
            File.Delete(path);
        }
    }

    [Fact]
    public void MixedFeedIsIsolatedSortedAndDeduplicated()
    {
        var first = Notice("a") with { Targets = [Preview, Preview] };
        var json = Feed(first, null!, first, Notice("e", "notice"), new { targets = 123 }, Notice("unknown", "other"),
            Notice("hidden") with { ShowInLauncher = false }, Notice("b", "important"), Notice("c", "critical"),
            Notice("d", "important") with { PublishedAt = DateTimeOffset.UnixEpoch.AddDays(1) });
        var items = Announcement.ForVersion(Announcement.ParseFeed(json), UpdateType.Preview, Current);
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

    [Fact]
    public void SummaryMatchesOnlyExactTargetChannelVersionAndLanguage()
    {
        var notes = Notice("notes") with
        {
            Category = "changelog", Targets = [Preview with { Version = "2026.12.26.0347" }]
        };
        var feed = Announcement.ParseFeed(Feed(Notice("mac"), notes));
        var earlier = Announcement.ForVersion(feed, UpdateType.Preview, new Version(2026, 12, 20, 603));
        Assert.Equal("mac", Assert.Single(earlier).Id);
        Assert.Equal("Body", Announcement.UpdateSummary(feed, "v2026.12.26.347", "en_US")?.Content);
        Assert.Null(Announcement.UpdateSummary(feed, "v2026.12.26.0347", "ru_RU"));
        Assert.Null(Announcement.UpdateSummary(feed, "2026.12.26.0348", "en_US"));
        Assert.Null(Announcement.UpdateSummary(feed, "not-a-tag", "en_US"));
        Assert.Null(Announcement.UpdateSummary([notes with { Targets = [Preview] }], "2026.12.26.347", "en_US"));
        Assert.Null(Announcement.UpdateSummary([notes with { ShowInLauncher = false }], "2026.12.26.347", "en_US"));
        var stable = notes with { Targets = [new("release", "2.1.11.102", null, null)] };
        Assert.Equal("Body", Announcement.UpdateSummary([stable], "v2.1.11.102", "en_US")?.Content);
        Assert.Null(Announcement.UpdateSummary([stable with { Targets = [Preview with { Version = "2.1.11.102" }] }],
            "2.1.11.102", "en_US"));
    }

    [AvaloniaFact]
    public void UpdateNotesDefaultToSummaryAndSwitchBetweenExclusiveViews()
    {
        var url = new Uri("https://github.com/Round-Studio/BedrockBoot/releases");
        var panel = MainPage.BuildUpdateNotes(new("### Summary"), "Full changes", url);
        var toggle = Assert.Single(panel.Children.OfType<CheckBox>());
        Assert.True(toggle.IsChecked);
        var scroll = Assert.Single(panel.Children.OfType<ScrollViewer>());
        Assert.Equal(1, Grid.GetRow(toggle));
        Assert.Equal(0, Grid.GetRow(scroll));
        var summary = Assert.IsType<StackPanel>(scroll.Content);
        Assert.NotEmpty(summary.Children);
        toggle.IsChecked = false;
        var changes = Assert.IsType<StackPanel>(scroll.Content);
        Assert.NotSame(summary, changes);
        Assert.NotEmpty(changes.Children);
        toggle.IsChecked = true;
        Assert.Same(summary, scroll.Content);
        toggle.IsChecked = false;
        Assert.Same(changes, scroll.Content);
        Assert.Empty(MainPage.BuildUpdateNotes(new("Expired", DateTimeOffset.UnixEpoch), "Original", url)
            .Children.OfType<CheckBox>());
        var fallback = MainPage.BuildUpdateNotes(null, "Original", url);
        Assert.NotEmpty(fallback.Children);
        Assert.Empty(fallback.Children.OfType<CheckBox>());
        var only = MainPage.BuildUpdateNotes(new("Summary"), null, url);
        var notes = Assert.IsType<StackPanel>(Assert.Single(only.Children.OfType<ScrollViewer>()).Content);
        Assert.Single(notes.Children.OfType<HyperlinkButton>());
    }

    [AvaloniaFact]
    public void WidgetPreviewPreservesParagraphsAndReplacesFormattingWhenPaging()
    {
        var widget = new WidgetAnnouncements();
        var note = Notice("A") with
        {
            Translations = new() { ["zh-CN"] = new("Title", "### Heading\r\n- **First** item\n\nLast\rEnd") }
        };
        widget.SetItems([note, Notice("B") with { Translations = new() { ["zh-CN"] = new("Next", "Second") } }]);
        var details = widget.FindControl<Button>("Details")!;
        Assert.Equal(VerticalAlignment.Top, details.VerticalContentAlignment);
        Assert.Equal(HorizontalAlignment.Left, details.HorizontalContentAlignment);
        Assert.True(details.Padding.Left > 0 && details.Padding.Right > 0 &&
                    details.Padding.Top > 0 && details.Padding.Bottom > 0);
        var summary = widget.FindControl<TextBlock>("Summary")!;
        var lines = summary.Inlines!;
        Assert.Equal("Heading\n•  First item\n\nLast\nEnd",
            string.Concat(lines.Select(inline => inline is Run run ? run.Text : "\n")));
        Assert.Equal(4, lines.OfType<Run>().Count(run => run.Text == "\n"));
        Assert.Equal(new[] { "Heading", "First" },
            lines.OfType<Run>().Where(run => run.FontWeight == FontWeight.Bold).Select(run => run.Text));
        widget.FindControl<LotsPageFrame>("Pager")!.DownAction();
        Assert.Equal("Second", Assert.IsType<Run>(Assert.Single(lines)).Text);
    }

    [AvaloniaFact]
    public void GeneralSettingsRestoreAndSaveAnnouncementLevel()
    {
        var previous = GlobalModel.Config;
        var path = Path.GetTempFileName();
        try
        {
            GlobalModel.Config = new ConfigEntity<ConfigEntry>(path);
            GlobalModel.Config.Data.AnnouncementLevel = AnnouncementLevel.Important;
            var box = new SettingUniversal().FindControl<ComboBox>("AnnouncementBox")!;
            Assert.Equal(5, box.Items.Count);
            Assert.Equal(2, box.SelectedIndex);
            box.SelectedIndex = 4;
            GlobalModel.Config = new ConfigEntity<ConfigEntry>(path);
            Assert.Equal(AnnouncementLevel.None, GlobalModel.Config.Data.AnnouncementLevel);
            Assert.Equal(4, new SettingUniversal().FindControl<ComboBox>("AnnouncementBox")!.SelectedIndex);
        }
        finally
        {
            GlobalModel.Config = previous;
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public void AnnouncementWidgetUsesOneOrTwoColumnsAndTwoToFourRows()
    {
        var widget = new WidgetAnnouncements();
        var host = new DesktopWidgetTemplated { WidgetContent = widget };
        Assert.Equal(180, host.MinWidth);
        Assert.Equal(360, host.MinHeight);
        Assert.Equal(360, host.MaxWidth);
        Assert.Equal(720, host.MaxHeight);
        widget.SetItems([Notice("A"), Notice("B")]);
        var pager = widget.FindControl<Viewbox>("PagerBox")!;
        var date = widget.FindControl<TextBlock>("DateLabel")!;
        Assert.Equal(HorizontalAlignment.Right, pager.HorizontalAlignment);
        Assert.Equal(HorizontalAlignment.Left, date.HorizontalAlignment);
        Assert.Equal(6, widget.SupportWidgetSize.Count);
        Assert.DoesNotContain(WidgetSize.Small, widget.SupportWidgetSize);
        Assert.DoesNotContain(WidgetSize.Large, widget.SupportWidgetSize);
        foreach (var size in widget.SupportWidgetSize)
        {
            var (width, height) = DesktopWorkspace.GetSizeDimensions(size);
            var available = new Size(width - 42, height - 42);
            widget.Measure(available);
            widget.Arrange(new Rect(available));
            Assert.Equal(width == 180 ? 1 : 0, Grid.GetRow(pager));
            Assert.Equal(size, host.NearestSize(width - 25, height + 25));
            Assert.True(widget.FindControl<TextBlock>("Summary")!.IsVisible);
        }
    }

    [AvaloniaFact]
    public void AnnouncementLayoutRoundTripsTallSizesAndMigratesSingleRows()
    {
        var registration = new WidgetRegisterInfo
        {
            Type = WidgetType.Announcements, WidgetTypeof = typeof(WidgetAnnouncements), DefaultSize = WidgetSize.ExtraLarge
        };
        DesktopWorkspace.WidgetRegister(registration);
        try
        {
            var workspace = new DesktopWorkspace();
            var sizes = new[] { WidgetSize.Small, WidgetSize.Large, WidgetSize.OneByThree, WidgetSize.TwoByThree,
                WidgetSize.OneByFour, WidgetSize.TwoByFour };
            workspace.ImportLayout(JsonSerializer.Serialize(sizes.Select((size, i) => new WidgetLayoutData
                { WidgetType = WidgetType.Announcements, Size = size, GridY = i * 4 })));
            var saved = workspace.ExportLayout();
            var entries = JsonSerializer.Deserialize<WidgetLayoutData[]>(saved)!;
            Assert.Equal(WidgetSize.Medium, entries[0].Size);
            Assert.Equal(WidgetSize.ExtraLarge, entries[1].Size);
            Assert.Equal(sizes[2..], entries[2..].Select(item => item.Size));
            workspace.ImportLayout(saved);
            Assert.Equal(saved, workspace.ExportLayout());
        }
        finally { DesktopWorkspace.RegistedWidgets.Remove(registration); }
    }

    [AvaloniaFact]
    public void EllipsisTracksHardBreaksWrappingAndResizing()
    {
        var widget = new WidgetAnnouncements();
        var preview = widget.FindControl<AnnouncementPreview>("BodyPreview")!;
        var block = widget.FindControl<TextBlock>("Summary")!;
        string Visible() => string.Concat(block.Inlines!.OfType<Run>().Select(run => run.Text));
        preview.SetText("First\n**Second**\nThird", true);
        preview.Measure(new Size(260, 38));
        Assert.Equal("First\nSecond…", Visible());
        preview.Measure(new Size(260, 57));
        Assert.Equal("First\nSecond\nThird", Visible());
        preview.SetText(string.Concat(Enumerable.Repeat("Long wrapped line ", 20)), true);
        preview.Measure(new Size(95, 57));
        Assert.EndsWith("…", Visible());
        Assert.InRange(block.TextLayout.TextLines.Count, 1, 3);
        preview.SetText("Short", true);
        preview.Measure(new Size(95, 57));
        Assert.Equal("Short", Visible());
    }

    [AvaloniaFact]
    public void UpdateFooterStaysFixedWhenDialogIsShort()
    {
        var text = string.Join("\n", Enumerable.Repeat("A long change", 45));
        var panel = MainPage.BuildUpdateNotes(new(text), text, new Uri("https://github.com/"));
        var dialog = new OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog.DialogContent(
            new DialogInfo { Title = "Update", Content = panel, CloseButtonText = "OK" });
        var window = new Window { Content = dialog, Width = 520, Height = 330 };
        try
        {
            window.Show();
            window.UpdateLayout();
            var toggle = Assert.Single(panel.Children.OfType<CheckBox>());
            var scroll = Assert.Single(panel.Children.OfType<ScrollViewer>());
            var outer = panel.FindAncestorOfType<ScrollViewer>()!;
            Assert.Equal(Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, outer.VerticalScrollBarVisibility);
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            var before = toggle.TranslatePoint(default, window)!.Value;
            Assert.True(before.Y + toggle.Bounds.Height <= window.Bounds.Height);
            scroll.Offset = new Vector(0, 100);
            window.UpdateLayout();
            Assert.True(scroll.Offset.Y > 0);
            Assert.Equal(before, toggle.TranslatePoint(default, window)!.Value);
            toggle.IsChecked = false;
            Assert.Equal(0, scroll.Offset.Y);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PagerAndSecurityCheckboxFollowContent()
    {
        var widget = new WidgetAnnouncements();
        var pager = widget.FindControl<LotsPageFrame>("Pager")!;
        var headline = widget.FindControl<TextBlock>("Headline")!;
        widget.SetItems([]);
        Assert.True(widget.FindControl<TextBlock>("Empty")!.IsVisible);
        widget.SetItems([Notice("A")]);
        Assert.False(pager.IsVisible);
        widget.SetItems([Notice("A"), Notice("B")]);
        Assert.True(pager.IsVisible);
        var previous = pager.FindControl<Button>("LeftBtn")!;
        var next = pager.FindControl<Button>("RightBtn")!;
        var count = pager.FindControl<TextBlock>("CountText")!;
        Assert.Equal("1 / 2", count.Text);
        Assert.True(previous.IsEnabled);
        previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("B", headline.Text);
        Assert.Equal("2 / 2", count.Text);
        next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("A", headline.Text);
        Assert.Equal("1 / 2", count.Text);
        next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("B", headline.Text);
        Assert.Equal("2 / 2", count.Text);
        Assert.True(next.IsEnabled);
        previous.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("A", headline.Text);
        widget.SetItems([Notice("A") with { ExpiresAt = DateTimeOffset.UnixEpoch }, Notice("B")]);
        Assert.False(pager.IsVisible);
        Assert.Equal("B", headline.Text);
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
            AnnouncementService.LoadAsync(client, path);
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
