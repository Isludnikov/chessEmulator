using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace ChessEmulator.UI;

/// <summary>
/// Основа контролов с собственной отрисовкой. Сводит события указателя Avalonia к четырём
/// простым вызовам с координатами внутри контрола: так поведение мыши проверяется тестами
/// без окна и без настоящего устройства ввода.
/// </summary>
public abstract class PointerControl : Control
{
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);

    /// <summary>Нажата кнопка мыши.</summary>
    protected internal virtual void MouseDown(Point at, MouseButton button) { }

    /// <summary>Мышь сдвинулась; <paramref name="held"/> — удерживаемая кнопка или None.</summary>
    protected internal virtual void MouseMove(Point at, MouseButton held) { }

    /// <summary>Кнопка мыши отпущена.</summary>
    protected internal virtual void MouseUp(Point at, MouseButton button) { }

    /// <summary>Курсор ушёл с контрола.</summary>
    protected internal virtual void MouseLeave() { }

    /// <summary>Показан ли сейчас курсор-«рука».</summary>
    internal bool HandCursorShown { get; private set; }

    /// <summary>Курсор-«рука»: над тем, что можно выбрать, и на время перетаскивания.</summary>
    protected void ShowHandCursor(bool hand)
    {
        if (HandCursorShown == hand) return;
        HandCursorShown = hand;
        Cursor = hand ? HandCursor : Cursor.Default;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        var button = ButtonOf(point.Properties.PointerUpdateKind);
        if (button == MouseButton.None) return;
        MouseDown(point.Position, button);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetCurrentPoint(this);
        var held = point.Properties.IsLeftButtonPressed ? MouseButton.Left
            : point.Properties.IsRightButtonPressed ? MouseButton.Right
            : MouseButton.None;
        MouseMove(point.Position, held);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        MouseUp(e.GetPosition(this), e.InitialPressMouseButton);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        MouseLeave();
    }

    private static MouseButton ButtonOf(PointerUpdateKind kind) => kind switch
    {
        PointerUpdateKind.LeftButtonPressed => MouseButton.Left,
        PointerUpdateKind.RightButtonPressed => MouseButton.Right,
        PointerUpdateKind.MiddleButtonPressed => MouseButton.Middle,
        _ => MouseButton.None
    };
}
