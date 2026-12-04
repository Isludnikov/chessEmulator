using System.Reflection;
using Avalonia.Controls;
using Avalonia.Input;
using ChessEmulator.App;
using ChessEmulator.Chess;
using ChessEmulator.UI;

namespace ChessEmulator.UiTests;

/// <summary>
/// Доступ к внутренностям главного окна. Окно не показывается, поэтому движок не запускается;
/// закрытые поля и методы достаём рефлексией — снаружи у окна нет ничего, кроме конструктора.
/// </summary>
internal static class MainWindowHarness
{
    private const BindingFlags Private =
        BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>Выполняет действие, направив файл настроек во временную папку.</summary>
    public static void WithSettingsFile(Action body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ChessEmulatorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable(AppSettings.PathOverrideVariable, Path.Combine(dir, "settings.json"));
        try
        {
            body();
        }
        finally
        {
            Environment.SetEnvironmentVariable(AppSettings.PathOverrideVariable, null);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>То же для асинхронного теста: настройки остаются временными до конца ожиданий.</summary>
    public static async Task WithSettingsFileAsync(Func<Task> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ChessEmulatorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable(AppSettings.PathOverrideVariable, Path.Combine(dir, "settings.json"));
        try
        {
            await body();
        }
        finally
        {
            Environment.SetEnvironmentVariable(AppSettings.PathOverrideVariable, null);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    /// <summary>Вызывает закрытый асинхронный метод формы и возвращает его задачу.</summary>
    public static Task CallAsync(MainWindow form, string name, params object?[] args) => (Task)Call(form, name, args)!;

    private static FieldInfo FindField(string name) =>
        typeof(MainWindow).GetField(name, Private) ?? throw new MissingFieldException(nameof(MainWindow), name);

    public static T Field<T>(MainWindow form, string name) => (T)FindField(name).GetValue(form)!;

    public static void SetField(MainWindow form, string name, object? value) => FindField(name).SetValue(form, value);

    /// <summary>Вызывает закрытый метод формы; для статического метода форма не нужна.</summary>
    public static object? Call(MainWindow? form, string name, params object?[] args)
    {
        var method = typeof(MainWindow).GetMethod(name, Private)
                     ?? throw new MissingMethodException(nameof(MainWindow), name);
        return method.Invoke(form, args);
    }

    /// <summary>Нажатие клавиши так, как его видит окно. Возвращает true, если клавиша обработана.</summary>
    public static bool Hit(MainWindow form, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
        (bool)Call(form, "HandleKey", key, modifiers, false)!;

    public static Game GameOf(MainWindow form) => Field<Game>(form, "_game");

    /// <summary>Делает ходы за пользователя тем же путём, что и доска.</summary>
    public static Game Play(MainWindow form, params string[] uciMoves)
    {
        var game = GameOf(form);
        foreach (var uci in uciMoves)
        {
            var move = game.CurrentPosition.LegalMoves.First(m => m.ToUci() == uci);
            Call(form, "ApplyUserMove", move);
        }
        return game;
    }

    /// <summary>Нажимает кнопку формы с указанной надписью.</summary>
    public static void Press(MainWindow form, string text) => UiHarness.Press(UiHarness.ByText<Button>(form, text));

    /// <summary>Включает редактор позиции. Без движка переход завершается сразу, ждать нечего.</summary>
    public static void EnterEditor(MainWindow form)
    {
        var task = (Task)Call(form, "BeginPositionEditAsync")!;
        if (!task.IsCompleted) throw new InvalidOperationException("Вход в редактор не завершился сразу.");
        task.GetAwaiter().GetResult();
    }
}
