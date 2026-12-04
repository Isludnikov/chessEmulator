using ChessEmulator.Chess;
using ChessEmulator.UI;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Xunit;

namespace ChessEmulator.UiTests;

/// <summary>Выбор фигуры при превращении пешки — без показа окна.</summary>
public class PromotionDialogTests
{
    private const int Cell = 68;

    /// <summary>Середина клетки с фигурой номер index.</summary>
    private static Point Center(int index) => new(index * Cell + Cell / 2, Cell / 2);

    [Fact(DisplayName = "Превращение: выбор мышью")]
    public Task Выбор() => Ui.Run(() =>
    {
        (int Index, PieceType Expected)[] cases =
        [
            (0, PieceType.Queen), (1, PieceType.Rook), (2, PieceType.Bishop), (3, PieceType.Knight)
        ];

        foreach (var (index, expected) in cases)
        {
            var dialog = UiHarness.Sized(new PromotionPanel(PieceColor.White), Cell * 4, Cell);
            UiHarness.Click(dialog, Center(index));
            Assert.Equal(expected, dialog.Selected);  // выбрана фигура из клетки {index}
            Assert.True(dialog.Accepted);  // выбор принят
        }
    });

    [Fact(DisplayName = "Превращение: щелчок мимо фигур ничего не выбирает")]
    public Task ЩелчокМимо() => Ui.Run(() =>
    {
        // Правая и средняя кнопки — не выбор: превращение необратимо, случайный щелчок
        // не должен ставить ферзя.
        var rightClick = UiHarness.Sized(new PromotionPanel(PieceColor.White), Cell * 4, Cell);
        UiHarness.Click(rightClick, Center(1), MouseButton.Right);
        Assert.Null(rightClick.Accepted);  // правая кнопка не выбирает

        var middleClick = UiHarness.Sized(new PromotionPanel(PieceColor.White), Cell * 4, Cell);
        UiHarness.Click(middleClick, Center(1), MouseButton.Middle);
        Assert.Null(middleClick.Accepted);  // средняя тоже

        // Точка левее доски: целочисленное деление округляет к нулю, и без проверки
        // она попала бы в первую клетку, то есть в ферзя.
        var leftOfBoard = UiHarness.Sized(new PromotionPanel(PieceColor.White), Cell * 4, Cell);
        UiHarness.Click(leftOfBoard, new Point(-10, Cell / 2));
        Assert.Null(leftOfBoard.Accepted);  // слева от доски выбора нет

        var belowBoard = UiHarness.Sized(new PromotionPanel(PieceColor.White), Cell * 4, Cell);
        UiHarness.Click(belowBoard, new Point(Cell / 2, Cell + 20));
        Assert.Null(belowBoard.Accepted);  // ниже доски тоже

        var rightOfBoard = UiHarness.Sized(new PromotionPanel(PieceColor.White), Cell * 4, Cell);
        UiHarness.Click(rightOfBoard, new Point(Cell * 4 + 10, Cell / 2));
        Assert.Null(rightOfBoard.Accepted);  // и правее последней клетки
    });

    [Fact(DisplayName = "Превращение: выбор с клавиатуры")]
    public Task Клавиатура() => Ui.Run(() =>
    {
        (Key Key, PieceType Expected)[] cases =
        [
            (Key.Q, PieceType.Queen), (Key.R, PieceType.Rook),
            (Key.B, PieceType.Bishop), (Key.N, PieceType.Knight),
            (Key.Enter, PieceType.Queen)
        ];

        foreach (var (key, expected) in cases)
        {
            var dialog = UiHarness.Sized(new PromotionPanel(PieceColor.Black), Cell * 4, Cell);
            UiHarness.KeyDown(dialog, key);
            Assert.Equal(expected, dialog.Selected);  // клавиша {key} выбирает фигуру
            Assert.True(dialog.Accepted);  // выбор принят
        }

        var escape = UiHarness.Sized(new PromotionPanel(PieceColor.Black), Cell * 4, Cell);
        UiHarness.KeyDown(escape, Key.Escape);
        Assert.False(escape.Accepted);  // Esc отменяет превращение

        var other = UiHarness.Sized(new PromotionPanel(PieceColor.Black), Cell * 4, Cell);
        UiHarness.KeyDown(other, Key.Z);
        Assert.Null(other.Accepted);  // посторонняя клавиша ничего не делает
    });

    [Fact(DisplayName = "Превращение: все четыре фигуры нарисованы")]
    public Task Отрисовка() => Ui.Run(() =>
    {
        var dialog = UiHarness.Sized(new PromotionPanel(PieceColor.White), Cell * 4, Cell);
        var image = UiHarness.Render(dialog);

        for (var i = 0; i < 4; i++)
        {
            var cell = new Rectangle(i * Cell, 0, Cell, Cell);
            var background = image.GetPixel(cell.Left + 2, cell.Top + 2);
            Assert.True(UiHarness.InkFraction(image, cell, background) > 0.05,
                $"в клетке {i} нарисована фигура");
        }
    });

    [Fact(DisplayName = "Превращение: фигура под курсором подсвечена")]
    public Task Подсветка() => Ui.Run(() =>
    {
        var dialog = UiHarness.Sized(new PromotionPanel(PieceColor.White), Cell * 4, Cell);
        var plain = UiHarness.Render(dialog);

        UiHarness.MouseMove(dialog, Center(2), MouseButton.None);
        var hovered = UiHarness.Render(dialog);
        var cell = new Rectangle(2 * Cell, 0, Cell, Cell);
        Assert.True(UiHarness.Difference(plain, hovered, cell) > 500, "клетка под курсором перекрашена");
        // Перекрашена только она; сглаживание задевает по пикселю от соседних клеток.
        Assert.Equal(UiHarness.Difference(plain, hovered),
            UiHarness.Difference(plain, hovered, Rectangle.Inflate(cell, 1, 1)));

        // Курсор ушёл ниже фигур — подсветка погасла.
        UiHarness.MouseMove(dialog, new Point(Cell / 2, Cell + 20), MouseButton.None);
        var away = UiHarness.Render(dialog);
        Assert.Equal(0, UiHarness.Difference(plain, away));
    });
}
