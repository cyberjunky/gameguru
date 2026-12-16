using GameGuru.App.Helpers;
using GameGuru.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace GameGuru.App.Controls;

/// <summary>Minimal area chart of the last N samples.</summary>
public sealed partial class Sparkline : Grid
{
    private readonly Polygon _area = new() { Opacity = 0.14 };
    private readonly Polyline _line = new() { StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
    private double[] _values = [];

    public double? FixedMax { get; set; }

    public Sparkline()
    {
        Children.Add(_area);
        Children.Add(_line);
        SizeChanged += (_, _) => Draw();
        SetBrush(Ui.Res("AccentFillColorDefaultBrush"));
    }

    public void SetBrush(Brush brush)
    {
        _line.Stroke = brush;
        _area.Fill = brush;
    }

    public void SetValues(double[] values)
    {
        _values = values;
        Draw();
    }

    private void Draw()
    {
        double w = ActualWidth, h = ActualHeight;
        var line = new PointCollection();
        var area = new PointCollection();
        if (_values.Length >= 2 && w > 0 && h > 0)
        {
            var vals = _values.Select(v => double.IsNaN(v) || double.IsInfinity(v) ? 0 : v).ToArray();
            double max = FixedMax ?? Math.Max(vals.Max() * 1.15, 1e-6);
            double step = w / (vals.Length - 1);
            double Y(double v) => h - 1 - Math.Min(1, v / max) * (h - 3);
            area.Add(new Point(0, h));
            for (int i = 0; i < vals.Length; i++)
            {
                var p = new Point(i * step, Y(vals[i]));
                line.Add(p);
                area.Add(p);
            }
            area.Add(new Point(w, h));
        }
        _line.Points = line;
        _area.Points = area;
    }
}

/// <summary>Dashboard card: title, big value, detail text and a sparkline.</summary>
public sealed partial class Tile : UserControl
{
    private readonly FontIcon _icon = new() { FontSize = 14, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _value = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _sub = new() { Margin = new Thickness(0, 2, 0, 10), MinHeight = 34 };

    public Sparkline Chart { get; } = new() { Height = 44 };

    public Tile(string title)
    {
        var card = new Border { Style = (Style)Application.Current.Resources["CardStyle"] };
        Content = card;
        var name = new TextBlock { Text = title, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] };
        _value.Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"];
        _sub.Style = (Style)Application.Current.Resources["SecondaryTextStyle"];

        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_icon, 1);
        head.Children.Add(name);
        head.Children.Add(_icon);

        var panel = new StackPanel();
        panel.Children.Add(head);
        panel.Children.Add(_value);
        panel.Children.Add(_sub);
        panel.Children.Add(Chart);
        card.Child = panel;
    }

    public void Set(string value, string sub, Severity sev = Severity.Good)
    {
        _value.Text = value;
        _sub.Text = sub;
        Chart.SetBrush(sev is Severity.Good or Severity.Info ? Ui.Res("AccentFillColorDefaultBrush") : Look.For(sev));
        if (sev is Severity.Warn or Severity.Bad)
        {
            _icon.Glyph = Look.Glyph(sev);
            _icon.Foreground = Look.For(sev);
            _icon.Visibility = Visibility.Visible;
        }
        else _icon.Visibility = Visibility.Collapsed;
    }
}

/// <summary>Windows 11 status colours and Segoe Fluent Icons glyphs for a severity.</summary>
public static class Look
{
    public static Brush For(Severity s) => Ui.Res(s switch
    {
        Severity.Bad => "SystemFillColorCriticalBrush",
        Severity.Warn => "SystemFillColorCautionBrush",
        Severity.Info => "SystemFillColorAttentionBrush",
        _ => "SystemFillColorSuccessBrush",
    });

    public static string Glyph(Severity s) => s switch
    {
        Severity.Bad => "",    // ErrorBadge
        Severity.Warn => "",   // Warning
        Severity.Info => "",   // Info
        _ => "",               // CheckMark
    };

    public static InfoBarSeverity InfoBar(Severity s) => s switch
    {
        Severity.Bad => InfoBarSeverity.Error,
        Severity.Warn => InfoBarSeverity.Warning,
        Severity.Info => InfoBarSeverity.Informational,
        _ => InfoBarSeverity.Success,
    };

    /// <summary>Findings as cards (or compact rows inside one card) with a coloured icon.</summary>
    public static void RenderFindings(Panel panel, IEnumerable<Finding> findings, bool compact)
    {
        panel.Children.Clear();
        int i = 0;
        foreach (var f in findings)
        {
            if (compact && i++ > 0)
                panel.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 10, 0, 10), Background = Ui.Res("DividerStrokeColorDefaultBrush") });
            var g = new Grid { ColumnSpacing = 12 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = new FontIcon { Glyph = Glyph(f.Severity), FontSize = 16, Foreground = For(f.Severity), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
            var sp = new StackPanel { Spacing = 2 };
            sp.Children.Add(new TextBlock { Text = f.Title, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"] });
            sp.Children.Add(new TextBlock { Text = f.Detail, Style = (Style)Application.Current.Resources["SecondaryTextStyle"], IsTextSelectionEnabled = true });
            Grid.SetColumn(sp, 1);
            g.Children.Add(icon);
            g.Children.Add(sp);
            if (compact) panel.Children.Add(g);
            else panel.Children.Add(new Border { Style = (Style)Application.Current.Resources["CardStyle"], Child = g, Margin = new Thickness(0, 0, 0, 4) });
        }
    }
}
