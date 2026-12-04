using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using ChessEmulator.Engine;

namespace ChessEmulator.UI;

/// <summary>Вертикальная шкала оценки позиции: белая часть снизу, чёрная сверху.</summary>
public sealed class EvalBar : Control
{
    private double _target = 0.5;
    private double _shown = 0.5;
    private string _text = "0.00";
    private readonly DispatcherTimer _animation;

    private static readonly IBrush BlackPart = new ImmutableSolidColorBrush(Color.FromRgb(48, 48, 52));
    private static readonly IBrush WhitePart = new ImmutableSolidColorBrush(Color.FromRgb(238, 238, 238));
    private static readonly IPen MidLine = new ImmutablePen(new ImmutableSolidColorBrush(Color.FromArgb(90, 150, 150, 160)));
    private static readonly IBrush TextOnWhite = new ImmutableSolidColorBrush(Color.FromRgb(40, 40, 42));
    private static readonly IBrush TextOnBlack = new ImmutableSolidColorBrush(Colors.Gainsboro);
    private static readonly Typeface BoldFace = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

    public EvalBar()
    {
        Width = 28;
        ClipToBounds = true;

        _animation = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _animation.Tick += (_, _) =>
        {
            var delta = _target - _shown;
            if (Math.Abs(delta) < 0.002) FinishAnimation();
            else _shown += delta * 0.25;
            InvalidateVisual();
        };
    }

    /// <summary>Подпись шкалы: «+0.37», «#3», «—».</summary>
    internal string Caption => _text;

    /// <summary>Доводит шкалу до целевого положения сразу, без плавного движения.</summary>
    internal void FinishAnimation()
    {
        _shown = _target;
        _animation.Stop();
        InvalidateVisual();
    }

    /// <summary>Оценка в сантипешках с точки зрения белых.</summary>
    public void SetEvaluation(int? centipawns, int? mateIn)
    {
        if (mateIn.HasValue)
        {
            _target = mateIn.Value > 0 ? 1.0 : 0.0;
            // «Мат в ноль» — мат уже на доске. Знака у нуля нет, писать «#-0» незачем.
            _text = (mateIn.Value < 0 ? "#-" : "#") + Math.Abs(mateIn.Value);
        }
        else if (centipawns.HasValue)
        {
            var pawns = centipawns.Value / 100.0;
            // Сигмоида: перевес в 4 пешки ≈ 90 % шкалы.
            _target = 1.0 / (1.0 + Math.Exp(-pawns * 0.55));
            _text = EngineInfo.FormatPawns(centipawns.Value);
        }
        else
        {
            _target = 0.5;
            _text = "—";
        }

        if (!_animation.IsEnabled) _animation.Start();
        InvalidateVisual();
    }

    public void Clear() => SetEvaluation(null, null);

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        // Таймер держит контрол живым: без окна двигать шкалу незачем.
        FinishAnimation();
    }

    public override void Render(DrawingContext g)
    {
        var h = Bounds.Height;
        var w = Bounds.Width;
        var whiteHeight = Math.Round(h * Math.Clamp(_shown, 0, 1));

        g.FillRectangle(BlackPart, new Rect(0, 0, w, h - whiteHeight));
        g.FillRectangle(WhitePart, new Rect(0, h - whiteHeight, w, whiteHeight));

        var middle = Math.Floor(h / 2) + 0.5;
        g.DrawLine(MidLine, new Point(0, middle), new Point(w, middle));

        var whiteAhead = _shown >= 0.5;
        var text = new FormattedText(_text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            BoldFace, 10, whiteAhead ? TextOnWhite : TextOnBlack);
        var top = whiteAhead ? h - 18 : 2;
        g.DrawText(text, new Point((w - text.Width) / 2, top + (16 - text.Height) / 2));
    }
}
