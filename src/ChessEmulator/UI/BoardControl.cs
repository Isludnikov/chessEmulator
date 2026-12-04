using System.Globalization;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ChessEmulator.Chess;

namespace ChessEmulator.UI;

public sealed class MoveMadeEventArgs(Move move) : EventArgs
{
    public Move Move { get; } = move;
}

/// <summary>Стрелка на доске (подсказка движка).</summary>
public readonly record struct BoardArrow(int From, int To, Color Color, double Weight = 1);

/// <summary>Цвета плашки с результатом партии: сама плашка, её текст и кайма со счётом.</summary>
public readonly record struct BoardBannerStyle(Color Plate, Color Text, Color Accent);

/// <summary>Режим доски: игра по правилам или свободная расстановка фигур.</summary>
public enum BoardMode
{
    Play,
    Edit
}

/// <summary>Щелчок по клетке в режиме редактирования.</summary>
public sealed class EditSquareEventArgs(int square, MouseButton button) : EventArgs
{
    public int Square { get; } = square;
    public MouseButton Button { get; } = button;
}

/// <summary>Перетаскивание фигуры в режиме редактирования. <see cref="To"/> = Sq.None — фигуру сбросили мимо доски.</summary>
public sealed class EditDragEventArgs(int from, int to) : EventArgs
{
    public int From { get; } = from;
    public int To { get; } = to;
}

/// <summary>Интерактивная шахматная доска: отрисовка позиции, ходы мышью, подсветки и стрелки.</summary>
public sealed class BoardControl : PointerControl
{
    /// <summary>На столько точек надо сдвинуть мышь, чтобы щелчок стал перетаскиванием.</summary>
    internal const int DragThreshold = 4;

    private Position _position = Position.FromFen(Position.StartFen);
    private bool _flipped;
    private int _selected = Sq.None;
    private int _hover = Sq.None;
    private int _dragFrom = Sq.None;
    private Point _dragPoint;
    private bool _dragging;
    private readonly List<int> _targets = [];
    private readonly List<BoardArrow> _arrows = [];
    private Move _lastMove = Move.None;
    private Point _dragOrigin;

    /// <summary>Открыт выбор фигуры превращения: пока он не закрыт, доска ходов не принимает.</summary>
    private bool _choosingPromotion;

    private string? _bannerHeadline;
    private string _bannerScore = string.Empty;
    private BoardBannerStyle _bannerStyle;

    private int _squareSize = 64;
    private Rect _boardRect;

    internal static readonly Color BackColor = Color.FromRgb(40, 40, 42);
    internal static readonly Color LightSquare = Color.FromRgb(240, 217, 181);
    internal static readonly Color DarkSquare = Color.FromRgb(181, 136, 99);

    private static readonly IBrush Background = new ImmutableSolidColorBrush(BackColor);
    private static readonly IBrush LightBrush = new ImmutableSolidColorBrush(LightSquare);
    private static readonly IBrush DarkBrush = new ImmutableSolidColorBrush(DarkSquare);
    private static readonly IBrush LastMoveTint = new ImmutableSolidColorBrush(Color.FromArgb(120, 255, 214, 92));
    private static readonly IBrush SelectedTint = new ImmutableSolidColorBrush(Color.FromArgb(140, 106, 190, 255));
    private static readonly IBrush CheckTint = new ImmutableSolidColorBrush(Color.FromArgb(150, 220, 70, 60));
    private static readonly IBrush HoverTint = new ImmutableSolidColorBrush(Color.FromArgb(60, 255, 255, 255));
    private static readonly IBrush TargetDot = new ImmutableSolidColorBrush(Color.FromArgb(70, 20, 20, 20));
    private static readonly IBrush TargetRing = new ImmutableSolidColorBrush(Color.FromArgb(90, 20, 20, 20));
    private static readonly IBrush PlayBorder = new ImmutableSolidColorBrush(Color.FromRgb(25, 25, 27));
    private static readonly IBrush EditBorder = new ImmutableSolidColorBrush(Color.FromRgb(230, 160, 70));

    // Плашка с результатом: доска под ней приглушена, сама плашка почти непрозрачна.
    private static readonly IBrush BannerVeil = new ImmutableSolidColorBrush(Color.FromArgb(120, 16, 16, 18));
    private static readonly IBrush BannerShadow = new ImmutableSolidColorBrush(Color.FromArgb(70, 0, 0, 0));
    private const byte BannerPlateAlpha = 240;

    private static readonly Typeface BoldFace = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

    public BoardControl()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    public event EventHandler<MoveMadeEventArgs>? MoveMade;
    public event EventHandler<EditSquareEventArgs>? EditSquareClicked;
    public event EventHandler<EditDragEventArgs>? EditPieceDragged;

    /// <summary>Пользователь убрал плашку с результатом щелчком по доске.</summary>
    public event EventHandler? ResultBannerDismissed;

    /// <summary>
    /// Спрашивает, в какую фигуру превратить пешку; null — превращение отменено. Диалог в Avalonia
    /// не блокирует поток, поэтому это не событие, а асинхронный запрос. Без него пешка
    /// превращается в ферзя.
    /// </summary>
    public Func<PieceColor, Task<PieceType?>>? PromotionPicker { get; set; }

    /// <summary>
    /// В режиме <see cref="BoardMode.Edit"/> доска не знает правил: она лишь сообщает о щелчках
    /// и перетаскиваниях, а расстановку меняет владелец. <see cref="InteractionEnabled"/> при этом не действует.
    /// </summary>
    public BoardMode Mode
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            _selected = Sq.None;
            _targets.Clear();
            _dragging = false;
            _dragFrom = Sq.None;
            // В редакторе расставляют фигуры, а не доигрывают партию: результата там нет.
            _bannerHeadline = null;
            _bannerScore = string.Empty;
            InvalidateVisual();
        }
    } = BoardMode.Play;

    /// <summary>Фигура, которую ставит щелчок в режиме редактирования. Пустая фигура — ластик.</summary>
    public Piece EditBrush { get; set; } = Piece.Empty;

    public Position Position
    {
        get => _position;
        set
        {
            _position = value;
            _selected = Sq.None;
            _targets.Clear();
            _dragging = false;
            _dragFrom = Sq.None;
            InvalidateVisual();
        }
    }

    public bool Flipped
    {
        get => _flipped;
        set { _flipped = value; InvalidateVisual(); }
    }

    public bool ShowCoordinates
    {
        get;
        set { field = value; InvalidateVisual(); }
    } = true;

    public bool ShowLegalMoveHints
    {
        get;
        set { field = value; InvalidateVisual(); }
    } = true;

    public bool InteractionEnabled { get; set; } = true;

    public Move LastMove
    {
        get => _lastMove;
        set { _lastMove = value; InvalidateVisual(); }
    }

    /// <summary>Стрелки, которые сейчас на доске.</summary>
    internal IReadOnlyList<BoardArrow> Arrows => _arrows;

    public void SetArrows(IEnumerable<BoardArrow> arrows)
    {
        _arrows.Clear();
        _arrows.AddRange(arrows);
        InvalidateVisual();
    }

    public void ClearArrows()
    {
        if (_arrows.Count == 0) return;
        _arrows.Clear();
        InvalidateVisual();
    }

    private void ClearSelection()
    {
        _selected = Sq.None;
        _targets.Clear();
        InvalidateVisual();
    }

    // -------------------------------------------- Плашка с результатом партии

    public bool HasResultBanner => _bannerHeadline != null;

    /// <summary>
    /// Показывает поверх доски плашку с результатом партии. Повторный вызов с тем же текстом
    /// ничего не перерисовывает: владелец зовёт это после каждого обновления доски.
    /// </summary>
    public void ShowResultBanner(string headline, string score, BoardBannerStyle style)
    {
        if (_bannerHeadline == headline && _bannerScore == score && _bannerStyle == style) return;
        _bannerHeadline = headline;
        _bannerScore = score;
        _bannerStyle = style;
        InvalidateVisual();
    }

    /// <summary>Убирает плашку молча — так её снимает сама программа.</summary>
    public void ClearResultBanner()
    {
        if (_bannerHeadline == null) return;
        _bannerHeadline = null;
        _bannerScore = string.Empty;
        InvalidateVisual();
    }

    /// <summary>Плашку убрал пользователь: гасим и сообщаем, чтобы её не вернули тут же обратно.</summary>
    private void DismissResultBanner()
    {
        _bannerHeadline = null;
        _bannerScore = string.Empty;
        InvalidateVisual();
        ResultBannerDismissed?.Invoke(this, EventArgs.Empty);
    }

    // ----------------------------------------------------------- Геометрия

    /// <summary>
    /// Поле считается в целых точках: клетки одного размера стыкуются без щелей, а попадание
    /// мышью совпадает с тем, что нарисовано.
    /// </summary>
    private void RecalculateLayout()
    {
        int width = (int)Bounds.Width, height = (int)Bounds.Height;
        var side = Math.Max(64, Math.Min(width, height));
        _squareSize = Math.Max(8, side / 8);
        var boardSide = _squareSize * 8;
        _boardRect = new Rect((width - boardSide) / 2, (height - boardSide) / 2, boardSide, boardSide);
    }

    private Rect SquareRect(int square)
    {
        int file = Sq.File(square), rank = Sq.Rank(square);
        var col = _flipped ? 7 - file : file;
        var row = _flipped ? rank : 7 - rank;
        return new Rect(
            _boardRect.X + col * _squareSize,
            _boardRect.Y + row * _squareSize,
            _squareSize, _squareSize);
    }

    private Point SquareCenter(int square) => SquareRect(square).Center;

    private int SquareAt(Point point)
    {
        RecalculateLayout();
        if (!_boardRect.Contains(point) || point.X >= _boardRect.Right || point.Y >= _boardRect.Bottom) return Sq.None;
        var col = (int)((point.X - _boardRect.X) / _squareSize);
        var row = (int)((point.Y - _boardRect.Y) / _squareSize);
        if (col is < 0 or > 7 || row is < 0 or > 7) return Sq.None;
        var file = _flipped ? 7 - col : col;
        var rank = _flipped ? row : 7 - row;
        return Sq.Of(file, rank);
    }

    // ---------------------------------------------------------- Отрисовка

    public override void Render(DrawingContext g)
    {
        RecalculateLayout();

        g.FillRectangle(Background, new Rect(Bounds.Size));

        var edit = Mode == BoardMode.Edit;
        var borderWidth = edit ? 3 : 2;
        g.DrawRectangle(null, new Pen(edit ? EditBorder : PlayBorder, borderWidth),
            _boardRect.Inflate(borderWidth / 2.0 + 0.5));

        var checkedKing = _position.IsInCheck() ? _position.FindKing(_position.SideToMove) : Sq.None;

        for (var square = 0; square < 64; square++)
        {
            var rect = SquareRect(square);
            var isLight = (Sq.File(square) + Sq.Rank(square)) % 2 == 1;
            g.FillRectangle(isLight ? LightBrush : DarkBrush, rect);

            if (!_lastMove.IsNone && (square == _lastMove.From || square == _lastMove.To))
                g.FillRectangle(LastMoveTint, rect);

            if (square == checkedKing) g.FillRectangle(CheckTint, rect);
            if (square == _selected) g.FillRectangle(SelectedTint, rect);

            if (square == _hover && InteractionEnabled && _hover != _selected)
                g.FillRectangle(HoverTint, rect);
        }

        if (ShowCoordinates) DrawCoordinates(g);
        if (ShowLegalMoveHints && Mode == BoardMode.Play) DrawTargets(g);

        for (var square = 0; square < 64; square++)
        {
            if (_dragging && square == _dragFrom) continue;
            var piece = _position[square];
            if (!piece.IsEmpty) PieceRenderer.Draw(g, piece, SquareRect(square));
        }

        foreach (var arrow in _arrows) DrawArrow(g, arrow);

        // Плашка ложится поверх позиции и стрелок, но под перетаскиваемую фигуру:
        // ничья по повторению партию не заканчивает, играть можно и с плашкой на экране.
        if (_bannerHeadline != null) DrawResultBanner(g);

        if (_dragging && _dragFrom != Sq.None)
        {
            var piece = _position[_dragFrom];
            if (!piece.IsEmpty)
            {
                var rect = new Rect(
                    _dragPoint.X - _squareSize / 2.0,
                    _dragPoint.Y - _squareSize / 2.0,
                    _squareSize, _squareSize);
                PieceRenderer.Draw(g, piece, rect);
            }
        }
    }

    private static FormattedText Text(string text, double pixels, IBrush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, BoldFace, pixels, brush);

    private void DrawCoordinates(DrawingContext g)
    {
        var fontSize = Math.Max(9, _squareSize * 0.21);
        var pad = Math.Max(1, _squareSize * 0.04);

        for (var i = 0; i < 8; i++)
        {
            var file = _flipped ? 7 - i : i;
            var rank = _flipped ? i : 7 - i;

            // Буквы на нижней горизонтали
            var bottomSquare = Sq.Of(file, _flipped ? 7 : 0);
            var bottomRect = SquareRect(bottomSquare);
            var bottomLight = (Sq.File(bottomSquare) + Sq.Rank(bottomSquare)) % 2 == 1;
            var letter = Text(((char)('a' + file)).ToString(), fontSize, bottomLight ? DarkBrush : LightBrush);
            g.DrawText(letter, new Point(bottomRect.Right - letter.Width - pad, bottomRect.Bottom - letter.Height - pad / 2));

            // Цифры на левой вертикали
            var leftSquare = Sq.Of(_flipped ? 7 : 0, rank);
            var leftRect = SquareRect(leftSquare);
            var leftLight = (Sq.File(leftSquare) + Sq.Rank(leftSquare)) % 2 == 1;
            var digit = Text((rank + 1).ToString(), fontSize, leftLight ? DarkBrush : LightBrush);
            g.DrawText(digit, new Point(leftRect.X + pad, leftRect.Y + pad / 2));
        }
    }

    private void DrawTargets(DrawingContext g)
    {
        if (_targets.Count == 0) return;
        var ring = new Pen(TargetRing, Math.Max(3, _squareSize * 0.08));

        foreach (var target in _targets)
        {
            var rect = SquareRect(target);
            if (_position[target].IsEmpty && !_position.IsEnPassantMove(new Move(_selected, target)))
            {
                var radius = (int)(_squareSize * 0.28) / 2.0;
                g.DrawEllipse(TargetDot, null, rect.Center, radius, radius);
            }
            else
            {
                var radius = _squareSize / 2.0 - (int)(_squareSize * 0.06);
                g.DrawEllipse(null, ring, rect.Center, radius, radius);
            }
        }
    }

    private void DrawArrow(DrawingContext g, BoardArrow arrow)
    {
        var from = SquareCenter(arrow.From);
        var to = SquareCenter(arrow.To);

        var width = Math.Max(4, _squareSize * 0.16 * arrow.Weight);
        var head = Math.Max(10, _squareSize * 0.34 * arrow.Weight);

        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1) return;

        double ux = dx / len, uy = dy / len;
        var start = new Point(from.X + ux * _squareSize * 0.28, from.Y + uy * _squareSize * 0.28);
        var tip = new Point(to.X - ux * _squareSize * 0.08, to.Y - uy * _squareSize * 0.08);
        var baseCenter = new Point(tip.X - ux * head, tip.Y - uy * head);

        // Стрелка — один контур: древко и наконечник полупрозрачны, и внахлёст на стыке
        // получилось бы тёмное пятно.
        double hs = width / 2, hw = head * 0.55;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(start.X - uy * hs, start.Y + ux * hs), true);
            path.LineTo(new Point(baseCenter.X - uy * hs, baseCenter.Y + ux * hs));
            path.LineTo(new Point(baseCenter.X - uy * hw, baseCenter.Y + ux * hw));
            path.LineTo(tip);
            path.LineTo(new Point(baseCenter.X + uy * hw, baseCenter.Y - ux * hw));
            path.LineTo(new Point(baseCenter.X + uy * hs, baseCenter.Y - ux * hs));
            path.LineTo(new Point(start.X + uy * hs, start.Y - ux * hs));
            path.EndFigure(true);
        }

        g.DrawGeometry(new ImmutableSolidColorBrush(arrow.Color), null, geometry);
    }

    private void DrawResultBanner(DrawingContext g)
    {
        var headline = _bannerHeadline!;
        var score = _bannerScore;

        double padX = _squareSize * 0.5, padY = _squareSize * 0.32, gap = _squareSize * 0.08;
        var maxWidth = _boardRect.Width - _squareSize * 0.5 - 2 * padX;

        var headlineText = FitText(headline, maxWidth, _squareSize * 0.34, new ImmutableSolidColorBrush(_bannerStyle.Text));
        var scoreText = FitText(score, maxWidth, _squareSize * 0.52, new ImmutableSolidColorBrush(_bannerStyle.Accent));

        var headlineSize = new Size(headlineText.Width, headlineText.Height);
        var scoreSize = score.Length == 0 ? default : new Size(scoreText.Width, scoreText.Height);

        var width = Math.Min(_boardRect.Width - _squareSize * 0.5,
            Math.Max(headlineSize.Width, scoreSize.Width) + 2 * padX);
        var height = Math.Min(_boardRect.Height - _squareSize * 0.5,
            headlineSize.Height + (score.Length == 0 ? 0 : gap + scoreSize.Height) + 2 * padY);

        var plate = new Rect(
            _boardRect.X + (_boardRect.Width - width) / 2,
            _boardRect.Y + (_boardRect.Height - height) / 2,
            width, height);
        var radius = Math.Clamp(_squareSize * 0.2, 4, Math.Min(width, height) / 2);

        // Притенение — ровно по доске: рамку оно не задевает.
        g.FillRectangle(BannerVeil, _boardRect);

        var shift = Math.Max(1, _squareSize * 0.06);
        g.DrawRectangle(BannerShadow, null, plate.Translate(new Vector(0, shift)), radius, radius);

        var plateColor = Color.FromArgb(BannerPlateAlpha, _bannerStyle.Plate.R, _bannerStyle.Plate.G, _bannerStyle.Plate.B);
        g.DrawRectangle(new ImmutableSolidColorBrush(plateColor),
            new Pen(new ImmutableSolidColorBrush(_bannerStyle.Accent), Math.Max(2, _squareSize * 0.04)),
            plate, radius, radius);

        g.DrawText(headlineText, new Point(plate.X + (plate.Width - headlineSize.Width) / 2, plate.Y + padY));

        if (score.Length > 0)
        {
            g.DrawText(scoreText, new Point(
                plate.X + (plate.Width - scoreSize.Width) / 2,
                plate.Y + padY + headlineSize.Height + gap));
        }
    }

    /// <summary>
    /// Надпись такого кегля, при котором строка укладывается в заданную ширину: плашка обязана
    /// остаться внутри доски при любом размере окна.
    /// </summary>
    private static FormattedText FitText(string text, double maxWidth, double pixels, IBrush brush)
    {
        const double minPixels = 8;
        var size = Math.Max(minPixels, pixels);
        while (size > minPixels)
        {
            var candidate = Text(text, size, brush);
            if (text.Length == 0 || candidate.Width <= maxWidth) return candidate;
            size = Math.Max(minPixels, size - Math.Max(1, size * 0.08));
        }
        return Text(text, minPixels, brush);
    }

    // --------------------------------------------------------------- Мышь

    protected internal override void MouseDown(Point at, MouseButton button)
    {
        Focus();

        // Плашка закрывает середину доски, поэтому её убирает любой щелчок —
        // при этом сам щелчок работает как обычно и не пропадает.
        if (_bannerHeadline != null) DismissResultBanner();

        var square = SquareAt(at);
        if (square == Sq.None) return;

        if (Mode == BoardMode.Edit)
        {
            HandleEditMouseDown(square, at, button);
            return;
        }

        if (button == MouseButton.Right)
        {
            ClearSelection();
            return;
        }

        if (button != MouseButton.Left || !InteractionEnabled || _choosingPromotion) return;

        if (_selected != Sq.None && _targets.Contains(square))
        {
            TryMove(_selected, square);
            return;
        }

        var piece = _position[square];
        if (!piece.IsEmpty && piece.Color == _position.SideToMove && _position.HasMoveFrom(square))
        {
            _selected = square;
            _dragFrom = square;
            _dragPoint = at;
            _dragging = false;
            UpdateTargets(square);
        }
        else
        {
            ClearSelection();
        }
        InvalidateVisual();
    }

    protected internal override void MouseMove(Point at, MouseButton held)
    {
        var square = SquareAt(at);
        if (square != _hover)
        {
            _hover = square;
            InvalidateVisual();
        }

        if (Mode == BoardMode.Edit)
        {
            HandleEditMouseMove(at, held);
            return;
        }

        if (held == MouseButton.Left && _dragFrom != Sq.None && InteractionEnabled && !_choosingPromotion)
        {
            _dragPoint = at;
            _dragging = true;
            ShowHandCursor(true);
            InvalidateVisual();
        }
    }

    protected internal override void MouseUp(Point at, MouseButton button)
    {
        ShowHandCursor(false);

        if (Mode == BoardMode.Edit)
        {
            HandleEditMouseUp(at, button);
            return;
        }

        if (button != MouseButton.Left || _dragFrom == Sq.None || _choosingPromotion) return;

        if (_dragging)
        {
            var target = SquareAt(at);
            _dragging = false;
            if (target != Sq.None && target != _dragFrom && _targets.Contains(target))
            {
                TryMove(_dragFrom, target);
                return;
            }
            InvalidateVisual();
        }

        _dragFrom = Sq.None;
    }

    protected internal override void MouseLeave()
    {
        _hover = Sq.None;
        InvalidateVisual();
    }

    // ------------------------------------------------- Мышь в режиме редактора

    private void HandleEditMouseDown(int square, Point at, MouseButton button)
    {
        if (button == MouseButton.Right)
        {
            EditSquareClicked?.Invoke(this, new EditSquareEventArgs(square, MouseButton.Right));
            return;
        }

        if (button != MouseButton.Left) return;

        _dragFrom = square;
        _dragOrigin = at;
        _dragPoint = at;
        _dragging = false;
    }

    private void HandleEditMouseMove(Point at, MouseButton held)
    {
        if (held != MouseButton.Left || _dragFrom == Sq.None) return;
        if (_position[_dragFrom].IsEmpty) return;

        // Порог, чтобы дрожание мыши не превращало щелчок в перетаскивание.
        if (!_dragging &&
            Math.Abs(at.X - _dragOrigin.X) < DragThreshold &&
            Math.Abs(at.Y - _dragOrigin.Y) < DragThreshold)
            return;

        _dragPoint = at;
        _dragging = true;
        ShowHandCursor(true);
        InvalidateVisual();
    }

    private void HandleEditMouseUp(Point at, MouseButton button)
    {
        if (button != MouseButton.Left || _dragFrom == Sq.None) return;

        var from = _dragFrom;
        var dragged = _dragging;
        _dragFrom = Sq.None;
        _dragging = false;

        if (dragged)
        {
            var target = SquareAt(at);
            InvalidateVisual();
            if (target != from) EditPieceDragged?.Invoke(this, new EditDragEventArgs(from, target));
            return;
        }

        EditSquareClicked?.Invoke(this, new EditSquareEventArgs(from, MouseButton.Left));
    }

    private void UpdateTargets(int from)
    {
        _targets.Clear();
        foreach (var move in _position.LegalMoves)
        {
            if (move.From == from && !_targets.Contains(move.To)) _targets.Add(move.To);
        }
    }

    /// <summary>
    /// Делает ход. Перед превращением спрашивает фигуру и ждёт ответа: за это время позицию
    /// могут сменить (ход движка, навигация) — тогда ход молча отменяется.
    /// </summary>
    private async void TryMove(int from, int to)
    {
        var position = _position;
        var promotion = PieceType.None;

        if (position.IsPromotionMove(from, to))
        {
            PieceType? picked = PieceType.Queen;
            if (PromotionPicker is { } picker)
            {
                _choosingPromotion = true;
                try
                {
                    picked = await picker(position.SideToMove);
                }
                finally
                {
                    _choosingPromotion = false;
                }

                if (!ReferenceEquals(position, _position)) return;
            }

            if (picked is null)
            {
                ClearSelection();
                _dragFrom = Sq.None;
                return;
            }
            promotion = picked.Value;
        }

        ClearSelection();
        _dragFrom = Sq.None;
        if (position.TryFindMove(from, to, promotion, out var move))
            MoveMade?.Invoke(this, new MoveMadeEventArgs(move));
    }
}
