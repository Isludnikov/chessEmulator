using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using ChessEmulator.Chess;

namespace ChessEmulator.UI;

/// <summary>Палитра фигур для редактора: 12 фигур и ластик. Пустая фигура означает ластик.</summary>
internal sealed class PiecePalette : PointerControl
{
    private static readonly PieceType[] Order =
    [
        PieceType.King, PieceType.Queen, PieceType.Rook,
        PieceType.Bishop, PieceType.Knight, PieceType.Pawn
    ];

    private static readonly IBrush CellBack = new ImmutableSolidColorBrush(Color.FromRgb(240, 217, 181));
    private static readonly IBrush CellHover = new ImmutableSolidColorBrush(Color.FromRgb(225, 200, 165));

    private static readonly IPen SelectedFrame =
        new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(70, 130, 220)), 3);

    private static readonly IPen EraserPen =
        new ImmutablePen(new ImmutableSolidColorBrush(Color.FromRgb(190, 60, 55)), 3);

    private Piece _selected = new(PieceColor.White, PieceType.Pawn);
    private int _hovered = -1;

    public PiecePalette()
    {
        Height = 112;
        ClipToBounds = true;
    }

    public event EventHandler? SelectionChanged;

    public Piece Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            InvalidateVisual();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static int Columns => Order.Length + 1;   // 6 фигур + ластик в нижнем ряду

    private Rect CellRect(int index)
    {
        var cell = Math.Max(24, Math.Min((int)Bounds.Width / Columns, (int)Bounds.Height / 2));
        var col = index % Columns;
        var row = index / Columns;
        return new Rect(col * cell, row * cell, cell, cell);
    }

    /// <summary>Индекс ячейки: 0–5 — белые, 7–12 — чёрные, 6 и 13 — ластик.</summary>
    private static Piece PieceAt(int index)
    {
        var col = index % Columns;
        var row = index / Columns;
        return col >= Order.Length ? Piece.Empty : // ластик
            new Piece(row == 0 ? PieceColor.White : PieceColor.Black, Order[col]);
    }

    public override void Render(DrawingContext g)
    {
        g.FillRectangle(Look.Panel, new Rect(Bounds.Size));

        for (var index = 0; index < Columns * 2; index++)
        {
            var rect = CellRect(index);
            if (rect.Width < 8) continue;

            var piece = PieceAt(index);
            var isEraser = piece.IsEmpty;
            if (isEraser && index != Order.Length) continue;   // ластик нужен только один

            var selected = isEraser ? _selected.IsEmpty : piece == _selected;
            var cell = rect.Deflate(2);

            // Фон клетки светлый, как на доске: иначе чёрные фигуры сливаются с панелью.
            g.FillRectangle(index == _hovered ? CellHover : CellBack, cell);

            if (isEraser) DrawEraser(g, rect);
            else PieceRenderer.Draw(g, piece, rect.Deflate(4));

            if (selected) g.DrawRectangle(null, SelectedFrame, cell.Deflate(1.5));
        }
    }

    private static void DrawEraser(DrawingContext g, Rect rect)
    {
        var inset = (int)rect.Width / 4;
        g.DrawLine(EraserPen,
            new Point(rect.Left + inset, rect.Top + inset), new Point(rect.Right - inset, rect.Bottom - inset));
        g.DrawLine(EraserPen,
            new Point(rect.Right - inset, rect.Top + inset), new Point(rect.Left + inset, rect.Bottom - inset));
    }

    /// <summary>Отрисованные ячейки: все фигуры и единственный ластик.</summary>
    private static bool IsDrawn(int index) => !PieceAt(index).IsEmpty || index == Order.Length;

    private int IndexAt(Point point)
    {
        for (var index = 0; index < Columns * 2; index++)
        {
            var rect = CellRect(index);
            if (IsDrawn(index) && rect.Contains(point) && point.X < rect.Right && point.Y < rect.Bottom)
                return index;
        }
        return -1;
    }

    protected internal override void MouseDown(Point at, MouseButton button)
    {
        var index = IndexAt(at);
        if (index >= 0) Selected = PieceAt(index);
    }

    protected internal override void MouseMove(Point at, MouseButton held)
    {
        var index = IndexAt(at);
        if (index == _hovered) return;
        _hovered = index;
        ShowHandCursor(index >= 0);
        InvalidateVisual();
    }

    protected internal override void MouseLeave()
    {
        _hovered = -1;
        ShowHandCursor(false);
        InvalidateVisual();
    }
}

public sealed class PositionAppliedEventArgs(string fen) : EventArgs
{
    public string Fen { get; } = fen;
}

/// <summary>
/// Панель редактора позиции: палитра фигур и признаки позиции (очередь хода, рокировки,
/// взятие на проходе), проверка корректности и кнопки применения.
/// </summary>
public sealed class PositionEditorPanel : UserControl
{
    private const string NoEnPassant = "нет";

    private readonly PiecePalette _palette = new();
    private readonly RadioButton _whiteToMove = new() { Content = "Ход белых", IsChecked = true };
    private readonly RadioButton _blackToMove = new() { Content = "Ход чёрных" };
    private readonly CheckBox _whiteShort = new() { Content = "0-0 белые" };
    private readonly CheckBox _whiteLong = new() { Content = "0-0-0 белые" };
    private readonly CheckBox _blackShort = new() { Content = "0-0 чёрные" };
    private readonly CheckBox _blackLong = new() { Content = "0-0-0 чёрные" };
    private readonly ComboBox _enPassant = new() { Width = 100 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 340 };
    private readonly Button _apply = new() { Content = "Применить" };
    private readonly Button _cancel = new() { Content = "Отмена" };

    private bool _suppressSync;

    public PositionEditorPanel()
    {
        Background = Look.Panel;
        Padding = new Thickness(8);
        BuildLayout();
        WireEvents();
    }

    public PositionBuilder Builder { get; private set; } = new();

    /// <summary>Фигура, выбранная в палитре. Пустая — режим стирания.</summary>
    public Piece Brush => _palette.Selected;

    /// <summary>Расстановка изменилась — доску и поле FEN нужно перерисовать.</summary>
    public event EventHandler? PositionChanged;

    public event EventHandler<PositionAppliedEventArgs>? Applied;
    public event EventHandler? Cancelled;

    // ------------------------------------------------------------- Вёрстка

    private void BuildLayout()
    {
        var layout = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };

        layout.Children.Add(Look.Label(
            "Выберите фигуру и щёлкайте по доске. Правая кнопка мыши убирает фигуру.", maxWidth: 340));

        _palette.Width = 330;
        _palette.HorizontalAlignment = HorizontalAlignment.Left;
        _palette.Margin = new Thickness(0, 4, 0, 8);
        layout.Children.Add(_palette);

        var buttons = new WrapPanel
        {
            Width = 340,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 6)
        };
        buttons.Children.Add(Look.Button("Очистить доску", () =>
        {
            Builder.Clear();
            SyncFromBuilder();
            RaiseChanged();
        }));
        buttons.Children.Add(Look.Button("Начальная позиция", () =>
        {
            Builder.SetStartPosition();
            SyncFromBuilder();
            RaiseChanged();
        }));
        buttons.Children.Add(Look.Button("Копировать FEN", () => _ = ClipboardText.SetAsync(this, Builder.ToFen())));
        buttons.Children.Add(Look.Button("Вставить FEN", PasteFen));
        layout.Children.Add(buttons);

        layout.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(0, 0, 0, 4),
            Children = { _whiteToMove, _blackToMove }
        });

        layout.Children.Add(Look.Label("Рокировки:"));
        var castling = new WrapPanel { Width = 340, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var box in new[] { _whiteShort, _whiteLong, _blackShort, _blackLong })
        {
            box.Margin = new Thickness(0, 0, 12, 0);
            castling.Children.Add(box);
        }
        layout.Children.Add(castling);

        layout.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 4, 0, 4),
            Children = { Look.Label("Взятие на проходе:"), _enPassant }
        });

        _status.Margin = new Thickness(0, 6, 0, 6);
        _status.HorizontalAlignment = HorizontalAlignment.Left;
        layout.Children.Add(_status);

        layout.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { _apply, _cancel }
        });

        Content = new ScrollViewer
        {
            Content = layout,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    private async void PasteFen()
    {
        if (await ClipboardText.GetAsync(this) is { } text) SetFen(text);
    }

    private void WireEvents()
    {
        // Переключатели сообщают и о снятии отметки: слушаем только тот, который отметили,
        // иначе очередь хода определил бы тот, что ещё не успел сняться.
        _whiteToMove.IsCheckedChanged += (_, _) =>
        {
            if (_whiteToMove.IsChecked == true) OnFlagChanged(PieceColor.White);
        };
        _blackToMove.IsCheckedChanged += (_, _) =>
        {
            if (_blackToMove.IsChecked == true) OnFlagChanged(PieceColor.Black);
        };
        foreach (var box in new[] { _whiteShort, _whiteLong, _blackShort, _blackLong })
            box.IsCheckedChanged += (_, _) => OnFlagChanged(Builder.SideToMove);
        _enPassant.SelectionChanged += (_, _) => OnFlagChanged(Builder.SideToMove);

        _apply.Click += (_, _) =>
        {
            Builder.Normalize();
            if (Builder.Validate().Count > 0)
            {
                SyncFromBuilder();
                return;
            }
            Applied?.Invoke(this, new PositionAppliedEventArgs(Builder.ToFen()));
        };
        _cancel.Click += (_, _) => Cancelled?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------ Поведение

    /// <summary>Начинает редактирование с указанной позиции.</summary>
    public void LoadFrom(Position position)
    {
        Builder = PositionBuilder.FromPosition(position);
        SyncFromBuilder();
    }

    /// <summary>Применяет FEN, введённый пользователем. Возвращает текст ошибки или null.</summary>
    public string? SetFen(string? fen)
    {
        if (string.IsNullOrWhiteSpace(fen)) return "Пустая строка FEN.";
        try
        {
            Builder = PositionBuilder.FromFen(fen.Trim());
            SyncFromBuilder();
            RaiseChanged();
            return null;
        }
        catch (FormatException ex)
        {
            _status.Foreground = Look.Error;
            _status.Text = "Не удалось разобрать FEN: " + ex.Message;
            return ex.Message;
        }
    }

    /// <summary>Щелчок по клетке доски: ставим выбранную фигуру или стираем.</summary>
    public void HandleSquareClick(int square, MouseButton button)
    {
        if (!Sq.IsValid(square)) return;
        Builder[square] = button == MouseButton.Right || Brush.IsEmpty ? Piece.Empty : Brush;
        SyncFromBuilder();
        RaiseChanged();
    }

    /// <summary>Перетаскивание фигуры по доске; сброс мимо доски удаляет фигуру.</summary>
    public void HandlePieceDrag(int from, int to)
    {
        if (!Sq.IsValid(from)) return;
        if (!Sq.IsValid(to)) Builder[from] = Piece.Empty;
        else Builder.MovePiece(from, to);
        SyncFromBuilder();
        RaiseChanged();
    }

    /// <summary>Приводит позицию в порядок, проверяет её и обновляет контролы панели.</summary>
    public void SyncFromBuilder()
    {
        Builder.Normalize();

        _suppressSync = true;
        try
        {
            _whiteToMove.IsChecked = Builder.SideToMove == PieceColor.White;
            _blackToMove.IsChecked = Builder.SideToMove == PieceColor.Black;

            _whiteShort.IsChecked = Builder.Castling.HasFlag(CastlingRights.WhiteKing);
            _whiteLong.IsChecked = Builder.Castling.HasFlag(CastlingRights.WhiteQueen);
            _blackShort.IsChecked = Builder.Castling.HasFlag(CastlingRights.BlackKing);
            _blackLong.IsChecked = Builder.Castling.HasFlag(CastlingRights.BlackQueen);

            FillEnPassant();
        }
        finally
        {
            _suppressSync = false;
        }

        var errors = Builder.Validate();
        _apply.IsEnabled = errors.Count == 0;
        var engineWarning = errors.Count == 0 ? Builder.EngineWarning() : null;
        if (engineWarning != null)
        {
            _status.Foreground = Look.Warning;
            _status.Text = "Позицию можно применить, но движок её не примет: " + engineWarning +
                           ". Анализ и игра против движка будут недоступны — ходите за обе стороны.";
        }
        else if (errors.Count == 0)
        {
            _status.Foreground = Look.Good;
            _status.Text = "Позиция корректна — можно применить.";
        }
        else
        {
            _status.Foreground = Look.Error;
            _status.Text = string.Join(Environment.NewLine, errors);
        }
    }

    private void FillEnPassant()
    {
        var available = Builder.AvailableEnPassantSquares();
        List<string> items = [NoEnPassant, .. available.Select(Sq.Name)];
        _enPassant.ItemsSource = items;

        var index = Builder.EnPassant == Sq.None ? 0 : items.IndexOf(Sq.Name(Builder.EnPassant));
        _enPassant.SelectedIndex = index < 0 ? 0 : index;
        _enPassant.IsEnabled = available.Count > 0;
    }

    private void OnFlagChanged(PieceColor sideToMove)
    {
        if (_suppressSync) return;

        Builder.SideToMove = sideToMove;

        var rights = CastlingRights.None;
        if (_whiteShort.IsChecked == true) rights |= CastlingRights.WhiteKing;
        if (_whiteLong.IsChecked == true) rights |= CastlingRights.WhiteQueen;
        if (_blackShort.IsChecked == true) rights |= CastlingRights.BlackKing;
        if (_blackLong.IsChecked == true) rights |= CastlingRights.BlackQueen;
        Builder.Castling = rights;

        var selected = _enPassant.SelectedItem as string ?? NoEnPassant;
        Builder.EnPassant = selected == NoEnPassant ? Sq.None : Sq.Parse(selected);

        SyncFromBuilder();
        RaiseChanged();
    }

    private void RaiseChanged() => PositionChanged?.Invoke(this, EventArgs.Empty);
}
