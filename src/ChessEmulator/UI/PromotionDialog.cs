using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ChessEmulator.Chess;

namespace ChessEmulator.UI;

/// <summary>Четыре клетки с фигурами, из которых выбирают превращение пешки.</summary>
public sealed class PromotionPanel : PointerControl
{
    private static readonly PieceType[] Choices =
    [
        PieceType.Queen, PieceType.Rook, PieceType.Bishop, PieceType.Knight
    ];

    internal const int Cell = 68;

    private static readonly IBrush Hovered = new ImmutableSolidColorBrush(Color.FromRgb(70, 120, 200));
    private static readonly IBrush Light = new ImmutableSolidColorBrush(Color.FromRgb(240, 217, 181));
    private static readonly IBrush Dark = new ImmutableSolidColorBrush(Color.FromRgb(205, 175, 130));

    private readonly PieceColor _color;
    private int _hovered = -1;

    public PromotionPanel(PieceColor color)
    {
        _color = color;
        Width = Cell * Choices.Length;
        Height = Cell;
        Focusable = true;
    }

    /// <summary>Выбранная фигура; имеет смысл, когда <see cref="Accepted"/> равно true.</summary>
    public PieceType Selected { get; private set; } = PieceType.Queen;

    /// <summary>true — фигура выбрана, false — превращение отменено, null — выбор ещё не сделан.</summary>
    public bool? Accepted { get; private set; }

    /// <summary>Выбор сделан или отменён.</summary>
    public event EventHandler? Completed;

    private void Complete(bool accepted, PieceType selected = PieceType.Queen)
    {
        if (Accepted.HasValue) return;
        if (accepted) Selected = selected;
        Accepted = accepted;
        Completed?.Invoke(this, EventArgs.Empty);
    }

    public override void Render(DrawingContext g)
    {
        for (var i = 0; i < Choices.Length; i++)
        {
            var rect = new Rect(i * Cell, 0, Cell, Cell);
            g.FillRectangle(i == _hovered ? Hovered : i % 2 == 0 ? Light : Dark, rect);
            PieceRenderer.Draw(g, new Piece(_color, Choices[i]), rect);
        }
    }

    /// <summary>
    /// Номер фигуры под курсором или -1. Обычное деление здесь не годится: оно округляет
    /// к нулю, и точка левее доски попала бы в первую клетку.
    /// </summary>
    private static int IndexAt(Point point)
    {
        if (point.X < 0 || point.Y < 0 || point.Y >= Cell) return -1;
        var index = (int)(point.X / Cell);
        return index < Choices.Length ? index : -1;
    }

    protected internal override void MouseMove(Point at, MouseButton held)
    {
        var index = IndexAt(at);
        if (index == _hovered) return;
        _hovered = index;
        InvalidateVisual();
    }

    protected internal override void MouseLeave()
    {
        if (_hovered < 0) return;
        _hovered = -1;
        InvalidateVisual();
    }

    protected internal override void MouseUp(Point at, MouseButton button)
    {
        // Превращение — выбор без возврата, поэтому случайная правая кнопка его не делает.
        if (button != MouseButton.Left) return;
        var index = IndexAt(at);
        if (index < 0) return;
        Complete(true, Choices[index]);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        PieceType? choice = e.Key switch
        {
            Key.Q => PieceType.Queen,
            Key.R => PieceType.Rook,
            Key.B => PieceType.Bishop,
            Key.N => PieceType.Knight,
            Key.Enter => PieceType.Queen,
            _ => null
        };

        if (choice.HasValue)
        {
            Complete(true, choice.Value);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Complete(false);
            e.Handled = true;
        }
    }
}

/// <summary>Окно выбора фигуры при превращении пешки.</summary>
public sealed class PromotionDialog : Window
{
    private readonly PromotionPanel _panel;

    public PromotionDialog(PieceColor color)
    {
        _panel = new PromotionPanel(color);
        Title = "Превращение пешки";
        Content = _panel;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new ImmutableSolidColorBrush(Color.FromRgb(45, 45, 48));

        _panel.Completed += (_, _) => Close(_panel.Accepted == true ? _panel.Selected : (PieceType?)null);
        Opened += (_, _) => _panel.Focus();
    }

    /// <summary>Показывает окно поверх владельца и возвращает выбранную фигуру; null — отмена.</summary>
    public static Task<PieceType?> AskAsync(Window owner, PieceColor color) =>
        new PromotionDialog(color).ShowDialog<PieceType?>(owner);
}
