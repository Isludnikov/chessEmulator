using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Xunit;
using ChessEmulator.UI;

namespace ChessEmulator.UiTests;

/// <summary>Шкала оценки: заполнение белой части и подпись.</summary>
public class EvalBarTests
{
    private const int Height = 400;
    private const int Width = 28;

    [Fact(DisplayName = "Шкала оценки")]
    public Task Заполнение_и_подпись() => Ui.Run(() =>
    {
        var bar = UiHarness.Sized(new EvalBar(), Width, Height);

        // ReSharper disable once AccessToDisposedClosure
        Assert.Null(Record.Exception(() => UiHarness.Render(bar)));  // пустая шкала рисуется

        Assert.Equal(0.5, WhitePart(bar, 0, null), 0.05);  // равная позиция — шкала пополам
        Assert.True(WhitePart(bar, 300, null) > 0.75, "перевес белых поднимает шкалу");
        Assert.True(WhitePart(bar, -300, null) < 0.25, "перевес чёрных опускает шкалу");
        Assert.True(Math.Abs(WhitePart(bar, 30, null) - 0.5) < 0.1, "небольшой перевес сдвигает шкалу чуть-чуть");
        Assert.True(WhitePart(bar, null, 3) > 0.97, "мат за белых заполняет шкалу");
        Assert.True(WhitePart(bar, null, -3) < 0.03, "мат за чёрных опустошает шкалу");
        Assert.True(WhitePart(bar, 20000, null) <= 1.0, "огромный перевес не выходит за края");
        Assert.Equal(0.5, WhitePart(bar, null, null), 0.05);  // сброс возвращает шкалу в середину

        // Подпись меняется вместе с оценкой
        bar.SetEvaluation(0, null);
        Settle(bar);
        var equal = UiHarness.Render(bar);
        bar.SetEvaluation(0, null);
        Settle(bar);
        var equalAgain = UiHarness.Render(bar);
        Assert.Equal(0, UiHarness.Difference(equal, equalAgain));  // одинаковая оценка рисуется одинаково

        bar.SetEvaluation(37, null);
        Settle(bar);
        var slight = UiHarness.Render(bar);
        Assert.True(UiHarness.Difference(equal, slight) > 20, "другая оценка рисуется иначе");

        // узкая шкала рисуется
        Assert.Null(Record.Exception(() =>
        {
            var narrow = UiHarness.Sized(new EvalBar(), 8, 60);
            narrow.SetEvaluation(50, null);
            UiHarness.Render(narrow);
        }));
    });

    [Fact(DisplayName = "Шкала оценки: подпись мата")]
    public Task ПодписьМата() => Ui.Run(() =>
    {
        var bar = UiHarness.Sized(new EvalBar(), Width, Height);

        bar.SetEvaluation(null, 3);
        Assert.Equal("#3", Caption(bar));  // мат за белых

        bar.SetEvaluation(null, -3);
        Assert.Equal("#-3", Caption(bar));  // мат за чёрных

        // «Мат в ноль» приходит от движка в уже заматованной позиции: знака у нуля нет.
        bar.SetEvaluation(null, 0);
        Assert.Equal("#0", Caption(bar));  // не «#-0»

        bar.Clear();
        Assert.Equal("—", Caption(bar));  // без оценки подписи нет
    });

    /// <summary>Подпись шкалы: текст рисуется в картинку, поэтому читаем его у самой шкалы.</summary>
    private static string Caption(EvalBar bar) => bar.Caption;

    /// <summary>Доля высоты шкалы, занятая белым цветом, после завершения анимации.</summary>
    private static double WhitePart(EvalBar bar, int? centipawns, int? mateIn)
    {
        bar.SetEvaluation(centipawns, mateIn);
        Settle(bar);

        var image = UiHarness.Render(bar);
        var white = 0;
        for (var y = 0; y < image.Height; y++)
        {
            // Столбец у края: подпись рисуется по центру и не мешает
            if (image.GetPixel(1, y).R > 150) white++;
        }
        return (double)white / image.Height;
    }

    /// <summary>Доводит анимацию шкалы до конца: ждать таймера тесту незачем.</summary>
    private static void Settle(EvalBar bar) => bar.FinishAnimation();
}
