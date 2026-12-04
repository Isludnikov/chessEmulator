using ChessEmulator.App;
using ChessEmulator.Engine;
using ChessEmulator.UI;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Xunit;
using static ChessEmulator.UiTests.MainWindowHarness;

namespace ChessEmulator.UiTests;

/// <summary>Диалог настроек движка — без показа окна.</summary>
public class EngineSettingsWindowTests
{
    /// <summary>Поле ввода числа, стоящее следом за подписью.</summary>
    private static NumericUpDown Numeric(Control root, string label)
    {
        var all = UiHarness.All(root).ToList();
        var index = all.FindIndex(c => c is TextBlock block && block.Text == label);
        return index < 0 ? throw new InvalidOperationException($"Подпись «{label}» не найдена.") : all.Skip(index + 1).OfType<NumericUpDown>().First();
    }

    [Fact(DisplayName = "Настройки движка: значения вне диапазона поджимаются")]
    public Task ЗначенияПоджимаются() => Ui.Run(() =>
    {
        // Файл настроек правят руками, и значение вне диапазона не должно ронять диалог
        // и не должно выходить за пределы поля.
        var settings = new AppSettings
        {
            Threads = 9999,
            HashMb = 1,
            MultiPv = 42,
            AnalysisDepthLimit = -5,
            EngineMoveTimeMs = 0,
            GameAnalysisMoveTimeMs = 999999,
            SkillLevel = 99,
            EloRating = 10
        };

        var form = new EngineSettingsWindow(settings);

        var threads = Numeric(form, "Потоков (Threads):");
        Assert.InRange(threads.Value!.Value, threads.Minimum, threads.Maximum);  // потоки в пределах поля
        var multiPv = Numeric(form, "Линий анализа (MultiPV):");
        Assert.InRange(multiPv.Value!.Value, multiPv.Minimum, multiPv.Maximum);  // линии анализа в пределах поля
        var depth = Numeric(form, "Предел глубины (0 — нет):");
        Assert.InRange(depth.Value!.Value, depth.Minimum, depth.Maximum);  // предел глубины в пределах поля
        var elo = Numeric(form, "Рейтинг Эло (UCI_Elo):");
        Assert.InRange(elo.Value!.Value, elo.Minimum, elo.Maximum);  // рейтинг в пределах поля
    });

    [Fact(DisplayName = "Настройки движка: поле рейтинга следует за флажком")]
    public Task РейтингСледуетЗаФлажком() => Ui.Run(() =>
    {
        var settings = new AppSettings { LimitStrength = false };
        var form = new EngineSettingsWindow(settings);

        var limit = UiHarness.ByText<CheckBox>(form, "Ограничить силу движка рейтингом");
        var elo = Numeric(form, "Рейтинг Эло (UCI_Elo):");

        Assert.False(elo.IsEnabled, "без ограничения силы рейтинг не вводится");
        limit.IsChecked = true;
        Assert.True(elo.IsEnabled, "с ограничением силы рейтинг вводится");
        limit.IsChecked = false;
        Assert.False(elo.IsEnabled, "флажок сняли — поле снова заперто");
    });

    [Fact(DisplayName = "Настройки движка: поля силы помечены как относящиеся к «Своей»")]
    public Task ПоляСилыПодписаны() => Ui.Run(() =>
    {
        var form = new EngineSettingsWindow(new AppSettings());

        // Сами по себе Skill Level и рейтинг ничего не ослабляют: они работают только при
        // сложности «Своя», и без подписи это неочевидно.
        Assert.NotNull(UiHarness.ByText<TextBlock>(form,
            "Уровень игры и рейтинг действуют, когда выбрана сложность «Своя»."));

        // Подпись не должна встать между другой подписью и её полем: поиск идёт по порядку обхода.
        Assert.Equal(20m, Numeric(form, "Уровень игры (Skill Level):").Maximum);
        Assert.Equal(3200m, Numeric(form, "Рейтинг Эло (UCI_Elo):").Maximum);
        Assert.Equal(10m, Numeric(form, "Линий анализа (MultiPV):").Maximum);
    });

    [Fact(DisplayName = "Настройки движка: ОК сохраняет, Отмена не трогает")]
    public Task СохранениеИОтмена() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var settings = new AppSettings { MultiPv = 2, SkillLevel = 10, EnginePath = null };

            {
                var form = new EngineSettingsWindow(settings);
                Numeric(form, "Линий анализа (MultiPV):").Value = 5;
                Numeric(form, "Уровень игры (Skill Level):").Value = 7;
                UiHarness.Press(UiHarness.ByText<Button>(form, "ОК"));
            }

            Assert.Equal(5, settings.MultiPv);  // ОК переносит значения в настройки
            Assert.Equal(7, settings.SkillLevel);  // и уровень игры тоже
            Assert.True(File.Exists(AppSettings.SettingsPath), "ОК записывает файл настроек");

            {
                var form = new EngineSettingsWindow(settings);
                Numeric(form, "Линий анализа (MultiPV):").Value = 1;
                UiHarness.Press(UiHarness.ByText<Button>(form, "Отмена"));
            }

            Assert.Equal(5, settings.MultiPv);  // Отмена оставляет прежнее значение
        });
    });

    [Fact(DisplayName = "Настройки движка: автопоиск не затирает путь, введённый вручную")]
    public Task АвтопоискНеЗатираетПуть() => Ui.Run(() =>
    {
        // Подставной движок в каталоге из PATH: поиск наверняка что-то находит и на машине без
        // Stockfish — иначе кнопка показала бы модальное сообщение «движок не найден».
        var dir = Path.Combine(Path.GetTempPath(), "ChessEmulatorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "stockfish-test" + EngineLocator.ExecutableSuffix);
        File.WriteAllText(exe, string.Empty);
        // В Linux и macOS движком считается только исполняемый файл.
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var previousPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("PATH", $"{dir}{Path.PathSeparator}{previousPath}");
            const string own = @"C:\свой\движок.exe";

            var form = new EngineSettingsWindow(new AppSettings { EnginePath = own });
            var detect = UiHarness.ByText<Button>(form, "Найти автоматически");
            Assert.Equal(own, form.PathText);  // путь из настроек важнее найденного

            UiHarness.Press(detect);
            Assert.Equal(own, form.PathText);  // повторный поиск его не трогает
            Assert.Contains(exe, form.FoundEngines, StringComparer.OrdinalIgnoreCase);  // находки — в списке
            Assert.Contains(UiHarness.All(form).OfType<TextBlock>(),
                label => label.Text == $"Найдено вариантов движка: {form.FoundEngines.Count}.");

            // Пустое поле поиск заполняет первым найденным.
            form.PathText = string.Empty;
            UiHarness.Press(detect);
            Assert.Equal(form.FoundEngines[0], form.PathText);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", previousPath);
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    });
}
