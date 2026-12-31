using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using BedrockBoot.Core.Global;
using BedrockBoot.Localization.Avalonia;
using BedrockBoot.Standard.Enum.Config;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using FontIcon = OnePointUI.Avalonia.Styling.Controls.OnePointControls.FontIcon;

namespace BedrockBoot.Models.Announcements;

internal static class AnnouncementDialogs
{
    private static readonly HashSet<string> Presented = [];
    private static bool _running;
    private static I18nManager Text => I18nManager.Instance;

    // UI thread only. Submit one item at a time to the host's existing dialog queue.
    public static Task ShowPendingAsync() => ShowPendingAsync(AnnouncementService.GetAsync);

    internal static async Task ShowPendingAsync(Func<Task<IReadOnlyList<Announcement>>> load)
    {
        if (_running || !GlobalModel.Config.Data.IsAgreeTerms ||
            GlobalModel.Config.Data.AnnouncementLevel == AnnouncementLevel.None) return;
        _running = true;
        try
        {
            var items = await load();
            var count = 0;
            while (true)
            {
                var pending = items.Where(a => !Presented.Contains(a.Id) && a.ShouldNotify(GlobalModel.Config.Data))
                    .ToArray();
                if (pending.Length == 0) return;
                var progress = count + pending.Length > 1 ? $"    {count + 1} / {count + pending.Length}" : "";
                await ShowAsync(pending[0], progress);
                count++;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Announcements] {ex.Message}");
        }
        finally
        {
            _running = false;
        }
    }

    public static Task ShowAsync(Announcement item, string progress = "")
    {
        if (item.IsExpired) return Task.CompletedTask;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (content, mute) = CreateContent(item);
        AnnouncementExpiry.Watch(content, item.ExpiresAt, () =>
        {
            if (!closed.TrySetResult()) return;
            _ = DialogHost.Close();
        });
        DialogHost.Show(new DialogInfo
        {
            Title = Text["Announcement.Name"] + progress,
            Content = content,
            CloseButtonText = Text["Announcement.Confirm"],
            CloseAction = () =>
            {
                try
                {
                    Presented.Add(item.Id);
                    if (item.Confirm(GlobalModel.Config.Data, mute.IsChecked == true))
                        GlobalModel.Config.Save();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Announcements] {ex.Message}");
                }
                finally
                {
                    closed.TrySetResult();
                }
            }
        });
        return closed.Task;
    }

    internal static Grid CreateBadge(Announcement item, bool compact = false)
    {
        var (glyph, brush) = item.Severity switch
        {
            "critical" => ("\uEA18", "SystemFillColorCriticalBrush"),   // Shield
            "important" => ("\uE7BA", "SystemFillColorCautionBrush"),  // Warning
            "notice" => ("\uEA8F", "SystemFillColorSuccessBrush"),     // Ringer
            _ => ("\uE946", "AccentBackgroundBrush")                  // Info
        };
        var label = item.Category == "changelog" && item.Severity == "normal" ? "changelog" : item.Severity;
        var icon = new FontIcon { Glyph = glyph, FontSize = compact ? 12 : 16, VerticalAlignment = VerticalAlignment.Center };
        var caption = new TextBlock
        {
            Text = Text["Announcement." + label],
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (compact) caption.FontSize = 12;
        else
        {
            caption.FontWeight = FontWeight.SemiBold;
            caption.Text += $"    {item.PublishedAt.ToLocalTime():yyyy-MM-dd}";
        }
        var badge = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 5 };
        icon.Bind(FontIcon.ForegroundProperty, badge.GetResourceObservable(brush));
        caption.Bind(TextBlock.ForegroundProperty, badge.GetResourceObservable(brush));
        Grid.SetColumn(caption, 1);
        badge.Children.Add(icon);
        badge.Children.Add(caption);
        return badge;
    }

    // Both surfaces support the same Markdown subset, without HTML or external resources.
    private static void AddLine(TextBlock block, string line)
    {
        var heading = line.StartsWith('#');
        if (heading) line = line.TrimStart('#', ' ');
        else if (line.StartsWith("- ")) line = "•  " + line[2..];
        var bold = false;
        foreach (var part in line.Split("**"))
        {
            if (part.Length > 0)
                block.Inlines!.Add(new Run(part) { FontWeight = heading || bold ? FontWeight.Bold : block.FontWeight });
            bold = !bold;
        }
    }

    internal static void SetPreview(TextBlock block, string content)
    {
        var inlines = block.Inlines!;
        inlines.Clear();
        foreach (var line in content.Trim().ReplaceLineEndings("\n").Split('\n'))
        {
            if (inlines.Count > 0) inlines.Add(new Run("\n"));
            AddLine(block, line.Trim());
        }
    }

    internal static void AddBody(StackPanel body, string content)
    {
        foreach (var line in content.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var block = new TextBlock { TextWrapping = TextWrapping.Wrap };
            if (line.StartsWith('#')) block.FontSize = 16;
            AddLine(block, line);
            body.Children.Add(block);
        }
    }

    internal static (ScrollViewer, CheckBox) CreateContent(Announcement item)
    {
        var language = LanguageService.Current.Culture;
        var text = item.Localize(language);
        var body = new StackPanel { Spacing = 10, MaxWidth = 520, Margin = new Thickness(20, 0, 20, 16) };
        body.Children.Add(CreateBadge(item));
        body.Children.Add(new TextBlock
        {
            Text = text.Title, FontSize = 19, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap
        });
        AddBody(body, text.Content);
        foreach (var action in item.Actions ?? [])
        {
            if (action?.Labels == null || !Announcement.TrustedLink(action.Url)) continue;
            var label = Announcement.Translate(action.Labels, language);
            if (string.IsNullOrWhiteSpace(label)) continue;
            var link = new TextBlock { TextWrapping = TextWrapping.Wrap };
            link.Inlines!.Add(new Run(label + " "));
            link.Inlines.Add(new InlineUIContainer(new FontIcon { Glyph = "\uE8A7", FontSize = 12 }));
            body.Children.Add(new HyperlinkButton { NavigateUri = new Uri(action.Url), Content = link });
        }
        var mute = new CheckBox
        {
            Content = Text["Announcement.Mute"], IsChecked = false, IsVisible = item.Severity == "critical"
        };
        body.Children.Add(mute);
        return (new ScrollViewer
        {
            Content = body, MaxHeight = 420, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        }, mute);
    }
}
