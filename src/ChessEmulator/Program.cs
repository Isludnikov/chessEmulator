using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using ChessEmulator.App;
using ChessEmulator.UI;

namespace ChessEmulator;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        try
        {
            BuildAvaloniaApp()
                .AfterSetup(_ => Dispatcher.UIThread.UnhandledException += OnUnhandledException)
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            // Окна уже нет — остаются файл и поток ошибок.
            Console.Error.WriteLine($"Программа завершилась с ошибкой: {ex.Message}");
            Console.Error.WriteLine($"Подробности: {WriteCrashLog(ex)}");
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<ChessApp>().UsePlatformDetect().WithInterFont();

    /// <summary>
    /// Ошибка в обработчике события интерфейса: записываем, показываем и работаем дальше —
    /// партия в окне цела, терять её из-за сбоя одной команды незачем.
    /// </summary>
    private static async void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        var path = WriteCrashLog(e.Exception);

        try
        {
            var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            if (owner is not { IsVisible: true }) return;
            await MessageDialog.ShowAsync(owner, "Chess Emulator",
                $"Непредвиденная ошибка: {e.Exception.Message}\n\nПодробности: {path}");
        }
        catch
        {
            // Сообщение показать не удалось — запись в файле уже есть.
        }
    }

    /// <summary>Пишет подробности сбоя в файл рядом с настройками. Возвращает путь к файлу.</summary>
    private static string WriteCrashLog(Exception ex)
    {
        var path = Path.Combine(Path.GetDirectoryName(AppSettings.SettingsPath) ?? string.Empty, "crash.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path,
                $"{DateTime.Now:u}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Записать журнал не удалось — сообщение об ошибке всё равно будет показано.
        }
        return path;
    }
}
