using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using ChessEmulator.Chess;
using ChessEmulator.Engine;

namespace ChessEmulator.UI;

/// <summary>
/// Запись партии: ходы основной линии и вариантов в виде кликабельного текста. Высота
/// контрола равна высоте записи — прокручивает его ScrollViewer владельца.
/// </summary>
public sealed class MoveListView : PointerControl
{
    private sealed class Token
    {
        public string Text = string.Empty;
        public MoveNode? Node;
        public int Depth;
        public TokenKind Kind;
        public Rect Bounds;
    }

    private enum TokenKind { MoveNumber, San, Bracket, Comment, Eval, Glyph }

    private readonly List<Token> _tokens = [];
    private Game? _game;
    private bool _layoutDirty = true;
    private double _layoutWidth = -1;
    private Token? _hot;

    internal static readonly Color BackColor = Color.FromRgb(32, 32, 34);
    private static readonly IBrush Background = new ImmutableSolidColorBrush(BackColor);
    private static readonly IBrush CurrentFill = new ImmutableSolidColorBrush(Color.FromRgb(70, 120, 200));
    private static readonly IBrush HotFill = new ImmutableSolidColorBrush(Color.FromRgb(58, 58, 62));
    private static readonly IBrush CurrentText = new ImmutableSolidColorBrush(Colors.White);
    private static readonly IBrush EmptyHint = new ImmutableSolidColorBrush(Color.FromRgb(120, 120, 125));
    private static readonly IBrush MainSan = new ImmutableSolidColorBrush(Colors.Gainsboro);
    private static readonly IBrush VariationSan = new ImmutableSolidColorBrush(Color.FromRgb(160, 170, 185));
    private static readonly IBrush NumberText = new ImmutableSolidColorBrush(Color.FromRgb(130, 130, 138));
    private static readonly IBrush CommentText = new ImmutableSolidColorBrush(Color.FromRgb(140, 180, 140));
    private static readonly IBrush EvalText = new ImmutableSolidColorBrush(Color.FromRgb(150, 150, 160));
    private static readonly IBrush GlyphText = new ImmutableSolidColorBrush(Color.FromRgb(220, 180, 90));
    private static readonly IBrush BracketText = new ImmutableSolidColorBrush(Color.FromRgb(120, 120, 128));

    private static readonly (Typeface Face, double Size) MainFont =
        (new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold), 14);
    private static readonly (Typeface Face, double Size) NumberFont = (new Typeface(FontFamily.Default), 14);
    private static readonly (Typeface Face, double Size) VarFont =
        (new Typeface(FontFamily.Default, FontStyle.Italic), 12);
    private static readonly (Typeface Face, double Size) CommentFont = (new Typeface(FontFamily.Default), 12);

    private static readonly Thickness Pad = new(8, 6, 8, 6);

    public MoveListView()
    {
        ClipToBounds = true;
    }

    public event EventHandler<MoveNode>? NodeSelected;

    public Game? Game
    {
        get => _game;
        set
        {
            _game = value;
            Reload();
        }
    }

    /// <summary>Показывать оценки движка рядом с ходами (после анализа партии).</summary>
    public bool ShowEvaluations { get; set; } = true;

    /// <summary>Высота записи целиком; 0 — показывать нечего.</summary>
    internal double ContentHeight { get; private set; }

    public void Reload()
    {
        _layoutDirty = true;
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>
    /// Пересчитывает раскладку, не дожидаясь отрисовки. Иначе сразу после Reload() список
    /// хранит прежние ходы: только что добавленного хода в нём ещё нет, и прокрутка к нему
    /// молча не срабатывает.
    /// </summary>
    private void EnsureLayout()
    {
        var width = Bounds.Width > 0 ? Bounds.Width : _layoutWidth;
        if (!_layoutDirty && Math.Abs(width - _layoutWidth) < 0.5) return;
        BuildLayout(width);
    }

    /// <summary>Прокручивает запись так, чтобы текущий ход был виден.</summary>
    public void ScrollToCurrent()
    {
        if (_game == null) return;
        EnsureLayout();
        if (FindCurrent() == null) return;

        // Владелец узнаёт новую высоту записи только после раскладки, поэтому прокрутку
        // откладываем: сейчас ход ещё может лежать за пределами прокручиваемой области.
        Dispatcher.UIThread.Post(() =>
        {
            EnsureLayout();
            if (FindCurrent() is { } token) this.BringIntoView(Inflate(token.Bounds).Inflate(new Thickness(0, 20)));
        }, DispatcherPriority.Background);
    }

    private Token? FindCurrent() =>
        _game == null ? null : _tokens.FirstOrDefault(t => t.Kind == TokenKind.San && t.Node == _game.Current);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 320 : availableSize.Width;
        if (_layoutDirty || Math.Abs(width - _layoutWidth) >= 0.5) BuildLayout(width);
        return new Size(width, ContentHeight);
    }

    public override void Render(DrawingContext g)
    {
        g.FillRectangle(Background, new Rect(Bounds.Size));

        EnsureLayout();

        var current = _game?.Current;

        foreach (var token in _tokens)
        {
            var brush = BrushFor(token);

            if (token is { Kind: TokenKind.San, Node: not null })
            {
                if (token.Node == current)
                {
                    g.FillRectangle(CurrentFill, Round(Inflate(token.Bounds)));
                    brush = CurrentText;
                }
                else if (token == _hot)
                {
                    g.FillRectangle(HotFill, Round(Inflate(token.Bounds)));
                }
            }

            g.DrawText(Format(token.Text, FontFor(token), brush), token.Bounds.TopLeft);
        }

        if (_tokens.Count == 0)
        {
            g.DrawText(Format("Ходов пока нет. Сделайте ход на доске или откройте PGN.", CommentFont, EmptyHint),
                new Point(Pad.Left, Pad.Top));
        }
    }

    private static FormattedText Format(string text, (Typeface Face, double Size) font, IBrush brush) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, font.Face, font.Size, brush);

    private static Rect Inflate(Rect r) => new(r.X - 3, r.Y - 1, r.Width + 6, r.Height + 2);

    private static Rect Round(Rect r) =>
        new(Math.Round(r.X), Math.Round(r.Y), Math.Round(r.Width), Math.Round(r.Height));

    private static (Typeface Face, double Size) FontFor(Token token) => token.Kind switch
    {
        TokenKind.San => token.Depth == 0 ? MainFont : VarFont,
        TokenKind.MoveNumber => token.Depth == 0 ? NumberFont : VarFont,
        TokenKind.Comment => CommentFont,
        TokenKind.Eval => CommentFont,
        TokenKind.Glyph => token.Depth == 0 ? MainFont : VarFont,
        _ => VarFont
    };

    private static IBrush BrushFor(Token token) => token.Kind switch
    {
        TokenKind.San => token.Depth == 0 ? MainSan : VariationSan,
        TokenKind.MoveNumber => NumberText,
        TokenKind.Comment => CommentText,
        TokenKind.Eval => EvalText,
        TokenKind.Glyph => GlyphText,
        _ => BracketText
    };

    // ------------------------------------------------------------- Раскладка

    private void BuildLayout(double width)
    {
        _tokens.Clear();
        _hot = null;
        _layoutDirty = false;
        _layoutWidth = width;

        if (_game == null)
        {
            ContentHeight = 0;
            return;
        }

        EmitLine(_game.Root, 0, true);

        var x = Pad.Left;
        var y = Pad.Top;
        var maxWidth = Math.Max(120, width - Pad.Left - Pad.Right);
        double lineHeight = 0;
        var previousDepth = 0;

        foreach (var token in _tokens)
        {
            var text = Format(token.Text, FontFor(token), MainSan);
            var size = new Size(text.WidthIncludingTrailingWhitespace + 6, text.Height);

            var startsVariation = token is { Kind: TokenKind.Bracket, Text: "(" };
            var backToMain = token.Depth == 0 && previousDepth > 0;

            if ((x + size.Width > maxWidth && x > Pad.Left) || (startsVariation && x > Pad.Left) || backToMain)
            {
                x = Pad.Left + token.Depth * 16;
                y += lineHeight > 0 ? lineHeight + 3 : 20;
                lineHeight = 0;
            }

            token.Bounds = new Rect(x, y, size.Width, size.Height);
            x += size.Width;
            lineHeight = Math.Max(lineHeight, size.Height);
            previousDepth = token.Depth;
        }

        ContentHeight = _tokens.Count == 0 ? 0 : Math.Ceiling(y + lineHeight + Pad.Bottom + 4);
    }

    private void EmitLine(MoveNode parent, int depth, bool forceNumber)
    {
        var node = parent.MainChild;
        while (node != null)
        {
            EmitMove(node, depth, forceNumber);
            forceNumber = false;

            var owner = node.Parent!;
            if (owner.Children.Count > 1)
            {
                for (var i = 1; i < owner.Children.Count; i++)
                {
                    var variation = owner.Children[i];
                    Add("(", null, depth + 1, TokenKind.Bracket);
                    EmitMove(variation, depth + 1, true);
                    EmitLine(variation, depth + 1, false);
                    Add(")", null, depth + 1, TokenKind.Bracket);
                }
                forceNumber = true;
            }

            node = node.MainChild;
        }
    }

    private void EmitMove(MoveNode node, int depth, bool forceNumber)
    {
        if (node.IsWhiteMove) Add($"{node.MoveNumber}.", node, depth, TokenKind.MoveNumber);
        else if (forceNumber) Add($"{node.MoveNumber}...", node, depth, TokenKind.MoveNumber);

        Add(node.San, node, depth, TokenKind.San);

        if (!string.IsNullOrEmpty(node.Glyph)) Add(node.Glyph!, node, depth, TokenKind.Glyph);

        if (ShowEvaluations && (node.EvalCp.HasValue || node.MateIn.HasValue))
            Add(FormatEval(node), node, depth, TokenKind.Eval);

        if (!string.IsNullOrWhiteSpace(node.Comment))
            Add(node.Comment!.Trim(), node, depth, TokenKind.Comment);
    }

    private static string FormatEval(MoveNode node)
    {
        if (node.MateIn.HasValue) return node.MateIn.Value > 0 ? $"(#{node.MateIn})" : $"(#-{Math.Abs(node.MateIn.Value)})";
        return $"({EngineInfo.FormatPawns(node.EvalCp ?? 0)})";
    }

    private void Add(string text, MoveNode? node, int depth, TokenKind kind) =>
        _tokens.Add(new Token { Text = text, Node = node, Depth = depth, Kind = kind });

    // ------------------------------------------------------------------ Мышь

    protected internal override void MouseMove(Point at, MouseButton held)
    {
        var token = HitTest(at);
        if (token == _hot) return;
        _hot = token;
        ShowHandCursor(token != null);
        InvalidateVisual();
    }

    protected internal override void MouseLeave()
    {
        _hot = null;
        ShowHandCursor(false);
        InvalidateVisual();
    }

    protected internal override void MouseDown(Point at, MouseButton button)
    {
        // По записи ходят левой кнопкой: правая в списках привычно означает меню, а не переход.
        if (button != MouseButton.Left) return;
        var token = HitTest(at);
        if (token?.Node == null) return;
        NodeSelected?.Invoke(this, token.Node);
    }

    private Token? HitTest(Point point)
    {
        EnsureLayout();
        foreach (var token in _tokens)
        {
            if (token is { Kind: TokenKind.San, Node: not null } && Inflate(token.Bounds).Contains(point))
                return token;
        }
        return null;
    }
}
