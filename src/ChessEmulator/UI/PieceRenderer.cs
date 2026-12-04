using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ChessEmulator.Chess;

namespace ChessEmulator.UI;

/// <summary>
/// Отрисовка фигур собственной векторной графикой. Каждая фигура нарисована в квадрате
/// 100×100 и вписывается в клетку целиком, поэтому вид не зависит от шрифтов системы,
/// а высоты фигур соотносятся правильно: пешка ниже ладьи, король выше всех.
/// </summary>
public static class PieceRenderer
{
    /// <summary>Сторона квадрата, в котором заданы координаты фигур.</summary>
    private const double Design = 100;

    /// <summary>Доля клетки, которую занимает фигура.</summary>
    private const double Fit = 0.92;

    private static readonly IBrush WhiteFill = new ImmutableSolidColorBrush(Color.FromRgb(252, 252, 250));
    private static readonly IBrush BlackFill = new ImmutableSolidColorBrush(Color.FromRgb(32, 32, 34));
    private static readonly IBrush WhiteOutline = new ImmutableSolidColorBrush(Color.FromRgb(28, 28, 30));
    private static readonly IBrush BlackOutline = new ImmutableSolidColorBrush(Color.FromRgb(232, 232, 232));
    private static readonly IBrush Shadow = new ImmutableSolidColorBrush(Color.FromArgb(60, 0, 0, 0));

    /// <summary>Контуры фигуры в координатах 100×100: заливаемая форма, штрихи и точки.</summary>
    private sealed record PieceArt(Geometry Shape, Geometry? Lines, Geometry? Dots);

    /// <summary>Контуры не зависят от размера клетки, поэтому строятся один раз на тип фигуры.</summary>
    private static readonly Dictionary<PieceType, PieceArt> Cache = new();

    public static void Draw(DrawingContext g, Piece piece, Rect rect)
    {
        if (piece.IsEmpty || rect.Height < 4) return;

        var art = ArtFor(piece.Type);
        var white = piece.Color == PieceColor.White;
        var fill = white ? WhiteFill : BlackFill;
        var outline = white ? WhiteOutline : BlackOutline;

        var scale = Math.Min(rect.Width, rect.Height) * Fit / Design;
        if (scale <= 0) return;

        // Толщина линии задана в координатах фигуры: на экране выходит не тоньше одной точки.
        var pen = new Pen(outline, Math.Max(1 / scale, 2.4), lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        var origin = new Point(
            rect.X + (rect.Width - Design * scale) / 2,
            rect.Y + (rect.Height - Design * scale) / 2);
        var fit = Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(origin.X, origin.Y);

        using (g.PushTransform(fit * Matrix.CreateTranslation(rect.Height * 0.02, rect.Height * 0.03)))
            g.DrawGeometry(Shadow, null, art.Shape);

        using (g.PushTransform(fit))
        {
            g.DrawGeometry(fill, pen, art.Shape);
            if (art.Lines != null) g.DrawGeometry(null, pen, art.Lines);
            if (art.Dots != null) g.DrawGeometry(outline, null, art.Dots);
        }
    }

    // ------------------------------------------------------------ Сборка

    private static PieceArt ArtFor(PieceType type)
    {
        if (Cache.TryGetValue(type, out var cached)) return cached;

        var shape = new Shape();
        Shape? lines = null;
        Shape? dots = null;

        switch (type)
        {
            case PieceType.Pawn: Pawn(shape); break;
            case PieceType.Rook: Rook(shape); break;
            case PieceType.Bishop: Bishop(shape, out lines); break;
            case PieceType.Knight: Knight(shape, out lines, out dots); break;
            case PieceType.Queen: Queen(shape); break;
            case PieceType.King: King(shape); break;
        }

        var art = new PieceArt(shape.Build(), lines?.Build(), dots?.Build());
        Cache[type] = art;
        return art;
    }

    /// <summary>
    /// Накопитель контуров: фигуры описаны отрезками, кривыми Безье, многоугольниками и
    /// кругами, а в геометрию Avalonia превращаются одним проходом.
    /// </summary>
    private sealed class Shape
    {
        private readonly StreamGeometry _geometry = new();
        private readonly StreamGeometryContext _context;
        private Point? _last;
        private bool _open;

        public Shape()
        {
            _context = _geometry.Open();
            // Части фигуры перекрываются (корпус и воротник): заливка должна быть сплошной.
            _context.SetFillRule(FillRule.NonZero);
        }

        public void StartFigure()
        {
            if (_open) _context.EndFigure(false);
            _open = false;
            _last = null;
        }

        public void CloseFigure()
        {
            if (_open) _context.EndFigure(true);
            _open = false;
            _last = null;
        }

        private void MoveOrLineTo(Point point)
        {
            if (!_open)
            {
                _context.BeginFigure(point, true);
                _open = true;
            }
            else if (_last != point)
            {
                _context.LineTo(point);
            }
            _last = point;
        }

        public void AddLine(Point from, Point to)
        {
            MoveOrLineTo(from);
            _context.LineTo(to);
            _last = to;
        }

        public void AddBezier(Point start, Point control1, Point control2, Point end)
        {
            MoveOrLineTo(start);
            _context.CubicBezierTo(control1, control2, end);
            _last = end;
        }

        public void AddPolygon(Point[] points)
        {
            StartFigure();
            _context.BeginFigure(points[0], true);
            for (var i = 1; i < points.Length; i++) _context.LineTo(points[i]);
            _context.EndFigure(true);
        }

        public void AddEllipse(double x, double y, double width, double height)
        {
            StartFigure();
            var radius = new Size(width / 2, height / 2);
            var left = new Point(x, y + height / 2);
            var right = new Point(x + width, y + height / 2);
            _context.BeginFigure(left, true);
            _context.ArcTo(right, radius, 0, false, SweepDirection.Clockwise);
            _context.ArcTo(left, radius, 0, false, SweepDirection.Clockwise);
            _context.EndFigure(true);
        }

        public Geometry Build()
        {
            if (_open) _context.EndFigure(false);
            _open = false;
            _context.Dispose();
            return _geometry;
        }
    }

    // ------------------------------------------------------------ Фигуры

    private static void Pawn(Shape p)
    {
        // Пешка заметно ниже прочих фигур — по ней сразу видно ряд пешек на доске
        Pedestal(p, halfBase: 26, halfStep: 20);
        Body(p, bottomHalf: 18, topHalf: 9, topY: 58, c1: (17, 71), c2: (10, 64));
        Collar(p, topHalf: 15, bottomHalf: 11, top: 49, bottom: 56);
        Circle(p, 50, 35, 12);
    }

    private static void Rook(Shape p)
    {
        Pedestal(p, halfBase: 30, halfStep: 24);
        Body(p, bottomHalf: 22, topHalf: 16, topY: 46, c1: (21, 68), c2: (16, 56));
        Collar(p, topHalf: 20, bottomHalf: 16, top: 37, bottom: 44);

        // Зубцы: три выступа с двумя прорезями между ними
        p.StartFigure();
        p.AddPolygon(new Point[]
        {
            new Point(27, 35), new Point(27, 13), new Point(37, 13), new Point(37, 21),
            new Point(45, 21), new Point(45, 13), new Point(55, 13), new Point(55, 21),
            new Point(63, 21), new Point(63, 13), new Point(73, 13), new Point(73, 35)
        });
    }

    private static void Bishop(Shape p, out Shape? lines)
    {
        Pedestal(p, halfBase: 28, halfStep: 22);
        Body(p, bottomHalf: 20, topHalf: 10, topY: 50, c1: (19, 68), c2: (11, 58));
        Collar(p, topHalf: 17, bottomHalf: 12, top: 41, bottom: 48);

        // Митра: капля с остриём вверху
        p.StartFigure();
        p.AddBezier(new Point(50, 8), new Point(40, 19), new Point(32, 26), new Point(32, 32));
        p.AddBezier(new Point(32, 32), new Point(32, 36), new Point(36, 39), new Point(39, 40));
        p.AddLine(new Point(39, 40), new Point(61, 40));
        p.AddBezier(new Point(61, 40), new Point(64, 39), new Point(68, 36), new Point(68, 32));
        p.AddBezier(new Point(68, 32), new Point(68, 26), new Point(60, 19), new Point(50, 8));
        p.CloseFigure();

        // Прорезь на митре — главная примета слона
        lines = new Shape();
        lines.AddLine(new Point(43, 34), new Point(58, 19));
    }

    private static void Knight(Shape p, out Shape? lines, out Shape? dots)
    {
        Pedestal(p, halfBase: 29, halfStep: 23);

        // Голова коня в профиль: морда смотрит вправо, грива уходит назад
        p.StartFigure();
        p.AddBezier(new Point(27, 76), new Point(24, 58), new Point(26, 40), new Point(33, 28));
        p.AddBezier(new Point(33, 28), new Point(35, 22), new Point(36, 16), new Point(38, 10));
        p.AddLine(new Point(38, 10), new Point(44, 23));
        p.AddBezier(new Point(44, 23), new Point(50, 17), new Point(58, 16), new Point(65, 21));
        p.AddBezier(new Point(65, 21), new Point(73, 27), new Point(79, 34), new Point(81, 41));
        p.AddBezier(new Point(81, 41), new Point(82, 45), new Point(78, 47), new Point(72, 46));
        p.AddBezier(new Point(72, 46), new Point(64, 45), new Point(58, 48), new Point(56, 55));
        p.AddBezier(new Point(56, 55), new Point(55, 64), new Point(62, 70), new Point(70, 76));
        p.CloseFigure();

        // Грива тремя штрихами вдоль загривка
        lines = new Shape();
        lines.AddLine(new Point(34, 31), new Point(43, 36));
        lines.StartFigure();
        lines.AddLine(new Point(30, 43), new Point(40, 47));
        lines.StartFigure();
        lines.AddLine(new Point(28, 55), new Point(38, 58));

        dots = new Shape();
        dots.AddEllipse(58, 27, 5, 5);
    }

    private static void Queen(Shape p)
    {
        Pedestal(p, halfBase: 30, halfStep: 24);
        Body(p, bottomHalf: 22, topHalf: 12, topY: 48, c1: (21, 68), c2: (13, 57));
        Collar(p, topHalf: 20, bottomHalf: 14, top: 38, bottom: 46);

        // Корона из пяти зубцов
        p.StartFigure();
        p.AddPolygon(new Point[]
        {
            new Point(30, 36), new Point(30, 27), new Point(34, 16), new Point(38, 26),
            new Point(43, 13), new Point(47, 25), new Point(50, 11), new Point(53, 25),
            new Point(57, 13), new Point(62, 26), new Point(66, 16), new Point(70, 27),
            new Point(70, 36)
        });

        Circle(p, 50, 8, 5);
    }

    private static void King(Shape p)
    {
        Pedestal(p, halfBase: 30, halfStep: 24);
        Body(p, bottomHalf: 22, topHalf: 12, topY: 48, c1: (21, 68), c2: (13, 57));
        Collar(p, topHalf: 20, bottomHalf: 14, top: 38, bottom: 46);

        // Корона
        p.StartFigure();
        p.AddPolygon(new Point[]
        {
            new Point(31, 36), new Point(36, 22), new Point(64, 22), new Point(69, 36)
        });

        // Крест
        p.StartFigure();
        p.AddPolygon(new Point[]
        {
            new Point(46, 22), new Point(46, 14), new Point(39, 14), new Point(39, 8),
            new Point(46, 8), new Point(46, 2), new Point(54, 2), new Point(54, 8),
            new Point(61, 8), new Point(61, 14), new Point(54, 14), new Point(54, 22)
        });
    }

    // ------------------------------------------------- Строительные блоки

    /// <summary>Плита и ступенька под корпусом — общее основание всех фигур.</summary>
    private static void Pedestal(Shape p, double halfBase, double halfStep)
    {
        p.StartFigure();
        p.AddPolygon(new Point[]
        {
            new Point(50 - halfBase, 85), new Point(50 + halfBase, 85),
            new Point(50 + halfBase, 94), new Point(50 - halfBase, 94)
        });

        p.StartFigure();
        p.AddPolygon(new Point[]
        {
            new Point(50 - halfStep, 76), new Point(50 + halfStep, 76),
            new Point(50 + halfBase - 1, 83), new Point(50 - halfBase + 1, 83)
        });
    }

    /// <summary>Корпус — симметричная вогнутая ножка от ступеньки вверх.</summary>
    private static void Body(Shape p, double bottomHalf, double topHalf, double topY,
        (double Half, double Y) c1, (double Half, double Y) c2)
    {
        p.StartFigure();
        p.AddBezier(
            new Point(50 - bottomHalf, 76), new Point(50 - c1.Half, c1.Y),
            new Point(50 - c2.Half, c2.Y), new Point(50 - topHalf, topY));
        p.AddLine(new Point(50 - topHalf, topY), new Point(50 + topHalf, topY));
        p.AddBezier(
            new Point(50 + topHalf, topY), new Point(50 + c2.Half, c2.Y),
            new Point(50 + c1.Half, c1.Y), new Point(50 + bottomHalf, 76));
        p.CloseFigure();
    }

    /// <summary>Воротник — трапеция, расширяющаяся кверху.</summary>
    private static void Collar(Shape p, double topHalf, double bottomHalf, double top, double bottom)
    {
        p.StartFigure();
        p.AddPolygon(new Point[]
        {
            new Point(50 - topHalf, top), new Point(50 + topHalf, top),
            new Point(50 + bottomHalf, bottom), new Point(50 - bottomHalf, bottom)
        });
    }

    private static void Circle(Shape p, double centerX, double centerY, double radius)
    {
        p.StartFigure();
        p.AddEllipse(centerX - radius, centerY - radius, radius * 2, radius * 2);
    }
}
