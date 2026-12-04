using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ChessEmulator.UI;

/// <summary>Общие цвета и мелкие заготовки интерфейса.</summary>
internal static class Look
{
    public static readonly IBrush Window = new ImmutableSolidColorBrush(Color.FromRgb(30, 30, 32));
    public static readonly IBrush Panel = new ImmutableSolidColorBrush(Color.FromRgb(32, 32, 34));
    public static readonly IBrush Field = new ImmutableSolidColorBrush(Color.FromRgb(38, 38, 41));
    public static readonly IBrush Bar = new ImmutableSolidColorBrush(Color.FromRgb(45, 45, 48));
    public static readonly IBrush Splitter = new ImmutableSolidColorBrush(Color.FromRgb(24, 24, 26));
    public static readonly IBrush Text = new ImmutableSolidColorBrush(Colors.Gainsboro);
    public static readonly IBrush Dim = new ImmutableSolidColorBrush(Color.FromRgb(140, 140, 146));
    public static readonly IBrush Good = new ImmutableSolidColorBrush(Color.FromRgb(150, 210, 150));
    public static readonly IBrush Warning = new ImmutableSolidColorBrush(Color.FromRgb(230, 200, 110));
    public static readonly IBrush Error = new ImmutableSolidColorBrush(Color.FromRgb(230, 120, 110));

    /// <summary>
    /// Моноширинный шрифт для журнала: первый из списка, что найдётся в системе, —
    /// у Windows, macOS и Linux они разные.
    /// </summary>
    public static readonly FontFamily Mono =
        new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, Liberation Mono, monospace");

    public static IBrush Brush(Color color) => new ImmutableSolidColorBrush(color);

    /// <summary>Небольшая кнопка панели с подсказкой.</summary>
    public static Button Button(string text, Action onClick, string? tip = null)
    {
        var button = new Button
        {
            Content = text,
            Padding = new Thickness(10, 3),
            MinHeight = 26,
            Margin = new Thickness(0, 2, 6, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        button.Click += (_, _) => onClick();
        if (tip != null) ToolTip.SetTip(button, tip);
        return button;
    }

    /// <summary>Подпись с переносом строк.</summary>
    public static TextBlock Label(string text, IBrush? brush = null, double maxWidth = double.PositiveInfinity) => new()
    {
        Text = text,
        Foreground = brush ?? Text,
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = maxWidth,
        VerticalAlignment = VerticalAlignment.Center
    };
}
