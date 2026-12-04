using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using ChessEmulator.UI;

namespace ChessEmulator;

/// <summary>
/// Приложение Avalonia. Называется не App: это имя занято пространством имён с настройками.
/// </summary>
public sealed class ChessApp : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Первый аргумент — путь к PGN-файлу (чтобы открывать партии двойным щелчком).
            var pgnPath = (desktop.Args ?? []).FirstOrDefault(a =>
                a.EndsWith(".pgn", StringComparison.OrdinalIgnoreCase) && File.Exists(a));
            desktop.MainWindow = new MainWindow(pgnPath);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
