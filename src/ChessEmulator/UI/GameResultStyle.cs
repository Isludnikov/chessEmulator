using Avalonia.Media;
using ChessEmulator.App;
using ChessEmulator.Chess;

namespace ChessEmulator.UI;

/// <summary>Цвета, которыми интерфейс показывает результат партии. Слова — в <see cref="GameResultText"/>.</summary>
internal static class GameResultStyle
{
    /// <summary>
    /// Цвет надписи в строке состояния. Тёмная полоса внизу окна не терпит цвета плашки
    /// (белая плашка на ней сливается, чёрная пропадает), поэтому у всякого финала
    /// он один — янтарный: «партия окончена, смотрите на доску».
    /// </summary>
    public static Color StatusColor(GameResultState state) =>
        GameResultText.IsFinished(state) ? Color.FromRgb(220, 180, 90) : Colors.Gainsboro;

    /// <summary>
    /// Оформление плашки: цвет самой плашки показывает, кто выиграл, — белая у белых,
    /// почти чёрная у чёрных, тёмная с янтарной каймой у ничьей.
    /// </summary>
    public static BoardBannerStyle BannerStyle(GameResultState state) => state switch
    {
        GameResultState.WhiteWins => new BoardBannerStyle(
            Color.FromRgb(237, 233, 224), Color.FromRgb(30, 30, 32), Color.FromRgb(140, 105, 70)),
        GameResultState.BlackWins => new BoardBannerStyle(
            Color.FromRgb(26, 26, 28), Color.FromRgb(235, 235, 238), Color.FromRgb(190, 190, 196)),
        _ => new BoardBannerStyle(
            Color.FromRgb(34, 34, 38), Color.FromRgb(235, 235, 238), Color.FromRgb(220, 180, 90))
    };
}
