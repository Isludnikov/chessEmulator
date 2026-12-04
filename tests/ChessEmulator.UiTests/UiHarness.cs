using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using ChessEmulator.UI;

namespace ChessEmulator.UiTests;

/// <summary>Точка в целых пикселях: тесты считают геометрию так же, как контролы, — в целых.</summary>
internal readonly record struct Point(int X, int Y)
{
    public static implicit operator Avalonia.Point(Point p) => new(p.X, p.Y);
}

internal readonly record struct Size(int Width, int Height);

/// <summary>Прямоугольник в целых пикселях; правая и нижняя границы в него не входят.</summary>
internal readonly record struct Rectangle(int X, int Y, int Width, int Height)
{
    public static readonly Rectangle Empty = new(0, 0, 0, 0);

    public int Left => X;
    public int Top => Y;
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width == 0 && Height == 0;

    public static Rectangle FromLTRB(int left, int top, int right, int bottom) =>
        new(left, top, right - left, bottom - top);

    public static Rectangle Inflate(Rectangle r, int dx, int dy) =>
        new(r.X - dx, r.Y - dy, r.Width + 2 * dx, r.Height + 2 * dy);

    public bool Contains(Rectangle other) =>
        other.Left >= Left && other.Top >= Top && other.Right <= Right && other.Bottom <= Bottom;

    public bool Contains(Point p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;

    public static implicit operator Rect(Rectangle r) => new(r.X, r.Y, r.Width, r.Height);

    public bool IntersectsWith(Rectangle other) =>
        other.Left < Right && Left < other.Right && other.Top < Bottom && Top < other.Bottom;
}

/// <summary>Снимок контрола: точки в памяти, которые можно сравнивать.</summary>
internal sealed class Frame(int width, int height, uint[] pixels)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public Size Size => new(Width, Height);

    /// <summary>Точка как 0xAARRGGBB.</summary>
    public uint Argb(int x, int y) => pixels[y * Width + x];

    public Color GetPixel(int x, int y) => Color.FromUInt32(pixels[y * Width + x]);
}

internal static class ColorExtensions
{
    public static uint ToArgb(this Color color) => color.ToUInt32();

    /// <summary>Светлота цвета от 0 до 1.</summary>
    public static double GetBrightness(this Color color) =>
        (Math.Max(color.R, Math.Max(color.G, color.B)) + Math.Min(color.R, Math.Min(color.G, color.B))) / 510.0;
}

/// <summary>
/// Помощники для проверки контролов без окна на экране: синтетическая мышь, отрисовка
/// в картинку и подсчёт «чернил» — закрашенных пикселей.
/// </summary>
internal static class UiHarness
{
    // --------------------------------------------------------- Размещение

    /// <summary>
    /// Задаёт контролу размер и раскладывает его: контрол без окна иначе остаётся нулевым.
    /// </summary>
    public static T Sized<T>(T control, Size size) where T : Control
    {
        control.Width = size.Width;
        control.Height = size.Height;
        Layout(control);
        return control;
    }

    public static T Sized<T>(T control, int width, int height) where T : Control =>
        Sized(control, new Size(width, height));

    /// <summary>Раскладывает контрол заново по его размеру.</summary>
    public static void Layout(Control control)
    {
        if (control is Window || TopLevel.GetTopLevel(control) != null)
        {
            Dispatcher.UIThread.RunJobs();
            return;
        }

        var size = new Avalonia.Size(control.Width, control.Height);
        control.Measure(size);
        control.Arrange(new Rect(size));
    }

    /// <summary>
    /// Помещает контрол в окно без экрана. Нужен составным контролам: их вложенные кнопки
    /// и списки получают шаблоны только внутри окна.
    /// </summary>
    public static Window Host(Control control, int width, int height)
    {
        var window = new Window
        {
            Width = width,
            Height = height,
            SizeToContent = SizeToContent.Manual,
            Content = control
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    /// <summary>Даёт диспетчеру выполнить накопившуюся работу: раскладку, отложенные вызовы.</summary>
    public static void Pump() => Dispatcher.UIThread.RunJobs();

    // -------------------------------------------------------------- Мышь

    public static void MouseDown(PointerControl control, Point at, MouseButton button = MouseButton.Left) =>
        control.MouseDown(at, button);

    public static void MouseMove(PointerControl control, Point at, MouseButton button = MouseButton.Left) =>
        control.MouseMove(at, button);

    public static void MouseUp(PointerControl control, Point at, MouseButton button = MouseButton.Left) =>
        control.MouseUp(at, button);

    /// <summary>Курсор ушёл с контрола: подсветка под ним должна погаснуть.</summary>
    public static void MouseLeave(PointerControl control) => control.MouseLeave();

    /// <summary>Нажатие клавиши.</summary>
    public static void KeyDown(Control control, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        control.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            KeyModifiers = modifiers,
            Source = control
        });

    /// <summary>Нажатие кнопки.</summary>
    public static void Press(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>Выбор пункта списка.</summary>
    public static void Select(SelectingItemsControl box, int index) => box.SelectedIndex = index;

    /// <summary>Щелчок без перетаскивания: нажали и отпустили в одной точке.</summary>
    public static void Click(PointerControl control, Point at, MouseButton button = MouseButton.Left)
    {
        MouseDown(control, at, button);
        MouseUp(control, at, button);
    }

    /// <summary>Перетаскивание с промежуточным движением — иначе контрол считает это щелчком.</summary>
    public static void Drag(PointerControl control, Point from, Point to)
    {
        MouseDown(control, from);
        var step = BoardControl.DragThreshold + 4;
        MouseMove(control, new Point(from.X + step, from.Y + step));
        MouseMove(control, to);
        MouseUp(control, to);
    }

    // --------------------------------------------------------- Отрисовка

    /// <summary>Рисует контрол в картинку настоящим Skia, без окна на экране.</summary>
    public static Frame Render(Control control)
    {
        Dispatcher.UIThread.RunJobs();

        if (control is Window window)
        {
            using var captured = window.CaptureRenderedFrame()
                                 ?? throw new InvalidOperationException("Окно не отдало кадр.");
            return ToFrame(captured);
        }

        var size = new PixelSize(
            Math.Max(1, (int)Math.Ceiling(control.Bounds.Width)),
            Math.Max(1, (int)Math.Ceiling(control.Bounds.Height)));
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(control);
        return ToFrame(bitmap);
    }

    /// <summary>Рисует произвольную картинку на залитом фоне — для проверки отрисовки вне контролов.</summary>
    public static Frame Paint(int width, int height, Color background, Action<DrawingContext> draw)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        using (var g = bitmap.CreateDrawingContext())
        {
            g.FillRectangle(new SolidColorBrush(background), new Rect(0, 0, width, height));
            draw(g);
        }
        return ToFrame(bitmap);
    }

    private static Frame ToFrame(Bitmap bitmap)
    {
        int width = bitmap.PixelSize.Width, height = bitmap.PixelSize.Height;
        var bytes = new byte[width * height * 4];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), bytes.Length, width * 4);
        }
        finally
        {
            handle.Free();
        }

        var rgba = bitmap.Format == PixelFormat.Rgba8888;
        var pixels = new uint[width * height];
        for (var i = 0; i < pixels.Length; i++)
        {
            byte c0 = bytes[i * 4], c1 = bytes[i * 4 + 1], c2 = bytes[i * 4 + 2], a = bytes[i * 4 + 3];
            var (r, g, b) = rgba ? (c0, c1, c2) : (c2, c1, c0);
            pixels[i] = (uint)(a << 24 | r << 16 | g << 8 | b);
        }
        return new Frame(width, height, pixels);
    }

    /// <summary>Доля пикселей, отличающихся от фона — так видно, что нарисовано хоть что-то.</summary>
    public static double InkFraction(Frame bitmap, Color background) =>
        InkFraction(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height), background);

    /// <summary>Доля закрашенных пикселей внутри прямоугольника.</summary>
    public static double InkFraction(Frame bitmap, Rectangle area, Color background)
    {
        int ink = 0, total = 0;
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                if (x < 0 || y < 0 || x >= bitmap.Width || y >= bitmap.Height) continue;
                total++;
                if (!Similar(bitmap.GetPixel(x, y), background)) ink++;
            }
        }
        return total == 0 ? 0 : (double)ink / total;
    }

    /// <summary>Сколько пикселей различаются на двух картинках одного размера.</summary>
    public static int Difference(Frame a, Frame b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return int.MaxValue;
        return Difference(a, b, new Rectangle(0, 0, a.Width, a.Height));
    }

    /// <summary>Сколько пикселей различаются внутри прямоугольника.</summary>
    public static int Difference(Frame a, Frame b, Rectangle area)
    {
        var diff = 0;
        for (var y = area.Top; y < area.Bottom; y++)
        {
            for (var x = area.Left; x < area.Right; x++)
            {
                if (x < 0 || y < 0 || x >= a.Width || y >= a.Height) continue;
                if (a.Argb(x, y) != b.Argb(x, y)) diff++;
            }
        }
        return diff;
    }

    private static bool Similar(Color a, Color b, int tolerance = 12) =>
        Math.Abs(a.R - b.R) <= tolerance && Math.Abs(a.G - b.G) <= tolerance && Math.Abs(a.B - b.B) <= tolerance;

    /// <summary>Прямоугольник, в который укладывается всё нарисованное поверх фона.</summary>
    public static Rectangle InkBounds(Frame bitmap, Color background)
    {
        int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (Similar(bitmap.GetPixel(x, y), background)) continue;
                if (x < left) left = x;
                if (x > right) right = x;
                if (y < top) top = y;
                if (y > bottom) bottom = y;
            }
        }
        return right < 0 ? Rectangle.Empty : Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
    }

    /// <summary>
    /// Насколько пятно цвета <paramref name="match"/> отличается от своего зеркального отражения,
    /// в долях площади. Тень фигуры сдвинута вбок и в этот цвет не попадает, поэтому
    /// проверяется именно симметрия самой фигуры.
    /// </summary>
    public static double MirrorDifference(Frame bitmap, Color match)
    {
        int diff = 0, total = bitmap.Width * bitmap.Height;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                var here = Similar(bitmap.GetPixel(x, y), match, 30);
                var mirrored = Similar(bitmap.GetPixel(bitmap.Width - 1 - x, y), match, 30);
                if (here != mirrored) diff++;
            }
        }
        return total == 0 ? 0 : (double)diff / total;
    }

    // ------------------------------------------------------ Поиск в дереве

    /// <summary>Все контролы дерева, включая вложенные.</summary>
    public static IEnumerable<Control> All(Control root) => root.GetLogicalDescendants().OfType<Control>();

    /// <summary>Надпись контрола: текст поля или подпись кнопки, флажка, пункта меню.</summary>
    public static string? TextOf(Control control) => control switch
    {
        TextBlock block => block.Text,
        TextBox box => box.Text,
        HeaderedSelectingItemsControl { Header: string header } => header,
        HeaderedContentControl { Header: string header } => header,
        ContentControl { Content: string content } => content,
        _ => null
    };

    /// <summary>Ищет кнопку с указанной надписью в дереве контролов.</summary>
    public static Button FindButton(Control root, string text) => ByText<Button>(root, text);

    /// <summary>Ищет контрол нужного типа с указанной надписью.</summary>
    public static T ByText<T>(Control root, string text) where T : Control =>
        All(root).OfType<T>().FirstOrDefault(c => TextOf(c) == text)
        ?? throw new InvalidOperationException($"{typeof(T).Name} «{text}» не найден.");

    /// <summary>Ищет контрол нужного типа в дереве.</summary>
    public static T Find<T>(Control root) where T : Control =>
        All(root).OfType<T>().FirstOrDefault()
        ?? throw new InvalidOperationException($"Контрол {typeof(T).Name} не найден.");
}
