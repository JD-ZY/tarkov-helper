using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using TarkovHelper.Core;

namespace TarkovHelper.App;

// A short message over the game that goes away by itself, e.g. what an item
// is worth.
public sealed class OverlayCard : OverlayWindow
{
    private static readonly TimeSpan ShownFor = TimeSpan.FromSeconds(7);

    private readonly DispatcherTimer _timer = new() { Interval = ShownFor };
    private readonly Border _frame = new() { Padding = new Thickness(14, 11, 16, 12), BorderThickness = new Thickness(3, 0, 0, 0), Opacity = 0.96 };
    private readonly System.Windows.Controls.Image _icon = new() { Width = 54, Height = 54, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _title = new() { FontSize = 16, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _text = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
    private readonly TextBlock _more = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
    private readonly StackPanel _lines = new() { Width = 330 };

    public OverlayCard()
    {
        _title.SetResourceReference(TextBlock.FontFamilyProperty, "HeadingFont");
        _more.SetResourceReference(TextBlock.ForegroundProperty, "DimBrush");
        _frame.SetResourceReference(Border.BackgroundProperty, "PanelBrush");

        _lines.Children.Add(_title);
        _lines.Children.Add(_text);
        _lines.Children.Add(_more);
        var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        row.Children.Add(_icon);
        row.Children.Add(_lines);
        _frame.Child = row;
        Content = _frame;

        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Hide();
        };
        Closed += (_, _) => _timer.Stop();
    }

    public void ShowOver(Int32Rect? game, string title, string text, string more, string? itemId, bool isKeep)
    {
        _title.Text = title;
        _text.Text = text;
        _text.Visibility = Visibility.Visible;
        _more.Text = more;
        _more.Visibility = more.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _icon.Source = ItemIcons.Find(itemId);
        _icon.Visibility = _icon.Source is null ? Visibility.Collapsed : Visibility.Visible;
        _frame.SetResourceReference(Border.BorderBrushProperty, isKeep ? "AccentBrush" : itemId is null ? "InfoBrush" : "GoodBrush");
        _text.SetResourceReference(TextBlock.ForegroundProperty, isKeep ? "AccentBrush" : "TextBrush");

        // At the top in the middle, where the game shows nothing of its own.
        ShowOver(game, (area, size) => new System.Windows.Point(area.X + (area.Width - size.Width) / 2, area.Y + area.Height * 0.06));
        _timer.Stop();
        _timer.Start();
    }

    // Stays until it's hidden.
    public void ShowBriefing(Int32Rect? game, RaidBriefing briefing)
    {
        _lines.Width = 420;
        _title.Text = briefing.Title;
        _text.Text = briefing.ToBring;
        _text.Visibility = briefing.ToBring.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _more.Inlines.Clear();
        _more.LineHeight = 20;
        foreach (var line in briefing.Lines)
        {
            if (_more.Inlines.Count > 0)
            {
                _more.Inlines.Add(new LineBreak());
            }
            var name = new Run($"{line.Name}  ") { FontWeight = FontWeights.SemiBold };
            name.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
            _more.Inlines.Add(name);
            _more.Inlines.Add(new Run(line.Text));
        }
        _icon.Visibility = Visibility.Collapsed;
        _frame.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");

        // At the side, clear of the characters in the middle.
        ShowOver(game, (area, size) => new System.Windows.Point(area.X + area.Width * 0.02, area.Y + (area.Height - size.Height) / 2));
    }
}
