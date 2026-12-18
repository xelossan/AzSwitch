using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AzSwitch;

/// <summary>Small pieces shared by the panel, so that its parts look alike.</summary>
internal static class Ui {
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public const string RefreshGlyph = "";
    public const string AddGlyph = "";
    public const string MoreGlyph = "";
    public const string CopyGlyph = "";
    public const string GlobeGlyph = "";
    public const string SignOutGlyph = "";
    public const string KeyGlyph = "";

    public static Brush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color) ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    public static string StatusHex(AuthState state) => state switch {
        AuthState.Ok => Icons.OkHex,
        AuthState.LoginRequired => Icons.ProblemHex,
        AuthState.Checking => Icons.CheckingHex,
        _ => Icons.UnknownHex
    };

    /// <summary>A tenant's badge: its letters on its color, in a rounded square.</summary>
    public static Border Badge(string text, string hex, double size) => new() {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size / 4.5),
        Background = Brush(hex),
        VerticalAlignment = VerticalAlignment.Top,
        Child = new TextBlock {
            Text = text,
            Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold,
            FontSize = text.Length >= 3 ? size * 0.32 : size * 0.4,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        }
    };

    public static Ellipse Dot(AuthState state, double size = 8) => new() {
        Width = size,
        Height = size,
        Fill = Brush(StatusHex(state)),
        VerticalAlignment = VerticalAlignment.Center
    };

    public static TextBlock Caption(string text) => new() {
        Text = text, FontSize = 12, Opacity = 0.7, Margin = new Thickness(2, 4, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis
    };

    public static Button Accent(Button button)
    {
        if (Application.Current.TryFindResource("AccentButtonStyle") is Style accent) button.Style = accent;
        return button;
    }

    /// <summary>A borderless icon button, like the ones in the system flyouts' headers.</summary>
    public static Button IconButton(string glyph, string toolTip) => new() {
        Content = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 14 },
        ToolTip = toolTip,
        Padding = new Thickness(8, 6, 8, 6),
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        VerticalAlignment = VerticalAlignment.Center
    };

    public static MenuItem Item(string header, string? glyph, Action onClick)
    {
        var item = new MenuItem { Header = header };
        if (glyph != null) item.Icon = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = 14 };
        item.Click += (_, _) => onClick();
        return item;
    }

    public static Border Card(UIElement child)
    {
        var border = new Border {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 8),
            Child = child
        };
        border.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        border.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        return border;
    }
}
