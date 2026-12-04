using ChessEmulator.App;
using ChessEmulator.Engine;
using ChessEmulator.UI;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Xunit;
using static ChessEmulator.UiTests.MainWindowHarness;

namespace ChessEmulator.UiTests;

/// <summary>
/// Главное окно — без показа. Окно не открывается, поэтому обработчик Opened не срабатывает
/// и движок не запускается: проверяем только то, что собирается в конструкторе.
/// </summary>
public class MainWindowTests
{
    private static ComboBox DifficultyBox(Control root) =>
        UiHarness.All(root).OfType<ComboBox>().Single(c => c.Name == "difficultyBox");

    [Fact(DisplayName = "Главное окно: список сложности повторяет таблицу уровней")]
    public Task СписокСложностиПовторяетТаблицу() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            new AppSettings { Difficulty = DifficultyLevel.Club }.Save();

            var form = new MainWindow();
            var box = DifficultyBox(form);

            Assert.Equal(Difficulty.All.Count, box.Items.Count);
            Assert.Equal(Difficulty.All.Select(p => p.Title), box.Items.Cast<object>().Select(i => (string)i));
            Assert.Equal(Difficulty.IndexOf(DifficultyLevel.Club), box.SelectedIndex);
        });
    });

    [Fact(DisplayName = "Главное окно: выбор сложности сохраняется")]
    public Task ВыборСложностиСохраняется() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var form = new MainWindow();
            var box = DifficultyBox(form);

            UiHarness.Select(box, Difficulty.IndexOf(DifficultyLevel.Beginner));

            Assert.Equal(DifficultyLevel.Beginner, AppSettings.Load().Difficulty);

            // Повторный выбор того же уровня обработчик пропускает, файл не портится.
            UiHarness.Select(box, Difficulty.IndexOf(DifficultyLevel.Beginner));
            Assert.Equal(DifficultyLevel.Beginner, AppSettings.Load().Difficulty);
        });
    });

    [Fact(DisplayName = "Главное окно: список сложности гаснет в редакторе позиции")]
    public Task СписокГаснетВРедакторе() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var form = new MainWindow();
            var box = DifficultyBox(form);
            Assert.True(box.IsEnabled, "вне редактора уровень меняется");

            // Пока фигуры расставляют, соперника нет — менять его силу не по чему.
            typeof(MainWindow)
                .GetMethod("SetPlayControlsEnabled",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(form, [false]);

            Assert.False(box.IsEnabled, "в редакторе уровень заперт");
        });
    });

    [Fact(DisplayName = "Главное окно: ход человека не встаёт, пока движок ищет свой")]
    public Task ХодЧеловекаПокаДвижокДумает() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var form = new MainWindow();
            const System.Reflection.BindingFlags flags =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var game = (Chess.Game)typeof(MainWindow).GetField("_game", flags)!.GetValue(form)!;
            var applyUserMove = typeof(MainWindow).GetMethod("ApplyUserMove", flags)!;

            var e4 = game.CurrentPosition.LegalMoves.First(m => m.ToUci() == "e2e4");
            var d4 = game.CurrentPosition.LegalMoves.First(m => m.ToUci() == "d2d4");

            // Двойной щелчок по строке анализа ведёт сюда в обход запертой доски: ход встал бы
            // в позицию, для которой движок уже ищет свой.
            typeof(MainWindow).GetField("_engineBusyWithMove", flags)!.SetValue(form, true);
            applyUserMove.Invoke(form, [e4]);
            Assert.True(game.Current.IsRoot, "пока движок думает, ход не принят");

            typeof(MainWindow).GetField("_engineBusyWithMove", flags)!.SetValue(form, false);
            applyUserMove.Invoke(form, [d4]);
            Assert.Equal("d2d4", game.Current.Move.ToUci());  // свободный движок ход пропускает
        });
    });
}
