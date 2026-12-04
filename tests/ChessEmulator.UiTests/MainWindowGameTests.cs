using ChessEmulator.App;
using ChessEmulator.Chess;
using ChessEmulator.UI;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Xunit;
using static ChessEmulator.UiTests.MainWindowHarness;

namespace ChessEmulator.UiTests;

/// <summary>
/// Главное окно: работа с партией — горячие клавиши, кнопки под записью ходов, комментарий,
/// редактор позиции. Окно не показывается и движок не запущен.
/// </summary>
public class MainWindowGameTests
{
    private const string HintsOffText = "Подсказки движка выключены (H включает).";

    [Fact(DisplayName = "Главное окно: стрелки, Home и End листают партию")]
    public Task КлавишиЛистаютПартию() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var form = new MainWindow();
            var game = Play(form, "e2e4", "e7e5", "g1f3");
            var fenBox = Field<TextBox>(form, "_fenBox");

            Assert.True(Hit(form, Key.Left), "стрелка обработана окном");
            Assert.Equal("e5", game.Current.San);  // стрелка влево — на ход назад
            Assert.Equal(game.CurrentPosition.ToFen(), fenBox.Text);  // и окно показывает эту позицию

            Hit(form, Key.Home);
            Assert.True(game.Current.IsRoot, "Home — в начало партии");
            Assert.Equal(Position.StartFen, fenBox.Text);

            Hit(form, Key.Right);
            Assert.Equal("e4", game.Current.San);  // стрелка вправо — на ход вперёд

            Hit(form, Key.End);
            Assert.Equal("Nf3", game.Current.San);  // End — в конец партии

            // На краях партии клавиши остаются на месте.
            Hit(form, Key.Right);
            Assert.Equal("Nf3", game.Current.San);
            Hit(form, Key.Home);
            Hit(form, Key.Left);
            Assert.True(game.Current.IsRoot, "левее начала идти некуда");
        });
    });

    [Fact(DisplayName = "Главное окно: Delete удаляет ход вместе с продолжением")]
    public Task DeleteУдаляетХод() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var form = new MainWindow();
            var game = Play(form, "e2e4", "e7e5", "g1f3");

            Hit(form, Key.Left);  // стоим на e5
            Assert.True(Hit(form, Key.Delete), "Delete обработан окном");
            Assert.Equal("e4", game.Current.San);  // текущим стал предыдущий ход
            Assert.Single(game.MainLine());  // e5 ушёл вместе с Nf3

            Hit(form, Key.Home);
            Hit(form, Key.Delete);
            Assert.Single(game.MainLine());  // в начале партии удалять нечего
        });
    });

    [Fact(DisplayName = "Главное окно: F переворачивает доску и запоминает это")]
    public Task FПереворачиваетДоску() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var form = new MainWindow();
            var board = Field<BoardControl>(form, "_board");
            Assert.False(board.Flipped, "сначала доска стоит белыми вниз");

            Assert.True(Hit(form, Key.F), "F обработана окном");
            Assert.True(board.Flipped, "доска перевёрнута");
            Assert.True(AppSettings.Load().BoardFlipped, "и это записано в настройки");

            Hit(form, Key.F);
            Assert.False(board.Flipped, "вторая F возвращает доску");
            Assert.False(AppSettings.Load().BoardFlipped, "настройка вернулась следом");
        });
    });

    [Fact(DisplayName = "Главное окно: пробел переключает анализ, H — подсказки движка")]
    public Task ПереключателиАнализаИПодсказок() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var form = new MainWindow();
            var advice = Field<TextBlock>(form, "_adviceBox");
            var status = Field<TextBlock>(form, "_searchStatus");

            Assert.True(Hit(form, Key.Space), "пробел обработан окном");
            Assert.False(AppSettings.Load().AutoAnalyze, "пробел выключил постоянный анализ");
            Hit(form, Key.Space);
            Assert.True(AppSettings.Load().AutoAnalyze, "и включил обратно");

            Assert.True(Hit(form, Key.H), "H обработана окном");
            Assert.False(AppSettings.Load().ShowEngineHints, "H выключила подсказки");
            Assert.Equal(HintsOffText, advice.Text);  // панель советов объясняет, почему она пуста

            // Без подсказок анализ стоит: пробел не молчит, а объясняет почему.
            Hit(form, Key.Space);
            Assert.True(AppSettings.Load().AutoAnalyze, "настройка анализа не тронута");
            Assert.Equal(HintsOffText, status.Text);

            Hit(form, Key.H);
            Assert.True(AppSettings.Load().ShowEngineHints, "вторая H вернула подсказки");
            Assert.NotEqual(HintsOffText, advice.Text);
        });
    });

    [Fact(DisplayName = "Главное окно: в редакторе позиции действуют только Esc и F")]
    public Task КлавишиВРедакторе() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var form = new MainWindow();
            var game = Play(form, "e2e4", "e7e5");
            var board = Field<BoardControl>(form, "_board");

            EnterEditor(form);
            Assert.Equal(BoardMode.Edit, board.Mode);

            // Партию из-под редактора не листают и не правят.
            Hit(form, Key.Left);
            Assert.Equal("e5", game.Current.San);
            Hit(form, Key.Delete);
            Assert.Equal(2, game.MainLine().Count);

            Assert.True(Hit(form, Key.F), "F работает и в редакторе");
            Assert.True(board.Flipped, "доска перевёрнута");

            Assert.True(Hit(form, Key.Escape), "Esc обработан окном");
            Assert.Equal(BoardMode.Play, board.Mode);  // Esc выходит из редактора
            Assert.Equal("e5", game.Current.San);  // партия осталась прежней
            Assert.Equal(game.CurrentPosition.ToFen(), board.Position.ToFen());  // и снова видна на доске

            Hit(form, Key.Left);
            Assert.Equal("e4", game.Current.San);  // после выхода клавиши снова листают партию
        });
    });

    [Fact(DisplayName = "Главное окно: позиция из редактора начинает новую партию")]
    public Task ПозицияИзРедактора() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            const string fen = "4k3/8/8/8/8/8/8/4K2R w K - 0 1";

            var form = new MainWindow();
            var board = Field<BoardControl>(form, "_board");
            var editor = Field<PositionEditorPanel>(form, "_editorPanel");
            EnterEditor(form);

            Assert.Null(editor.SetFen(fen));
            Assert.Equal(fen, board.Position.ToFen());  // расстановка из редактора видна на доске
            Assert.Equal(fen, Field<TextBox>(form, "_fenBox").Text);  // и в поле FEN

            UiHarness.Press(UiHarness.FindButton(editor, "Применить"));

            Assert.Equal(BoardMode.Play, board.Mode);  // редактор закрыт
            var game = GameOf(form);
            Assert.Equal(fen, game.StartFen);  // партия начата с расставленной позиции
            Assert.True(game.Current.IsRoot, "ходов в новой партии ещё нет");
            Assert.Equal(fen, board.Position.ToFen());
        });
    });

    [Fact(DisplayName = "Главное окно: партию, которую не примет движок, играют вручную")]
    public Task ПозицияБезДвижка() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            const string fen = "rnbqkbnr/pppppppp/PPPPPPPP/PPPPPPPP/PPPPPPPP/PPPPPPPP/3PPP2/4K3 w kq - 0 1";

            var form = new MainWindow();
            Assert.Null(Call(form, "get_EngineLimit"));  // обычную партию движок принимает

            var editor = Field<PositionEditorPanel>(form, "_editorPanel");
            EnterEditor(form);
            Assert.Null(editor.SetFen(fen));
            UiHarness.Press(UiHarness.FindButton(editor, "Применить"));

            Assert.Equal(fen, GameOf(form).StartFen);  // партия начата с этой позиции
            Assert.Contains("52 фигур", (string?)Call(form, "get_EngineLimit"));  // и движку она не по силам
            Assert.False(Field<Button>(form, "_hintButton").IsEnabled, "подсказка недоступна");
            Assert.False(Field<Button>(form, "_playBestButton").IsEnabled, "лучший ход недоступен");

            var game = Play(form, "e1d1", "b8a6");
            Assert.Equal("Nxa6", game.Current.San);  // за обе стороны ходят вручную
        });
    });

    [Fact(DisplayName = "Главное окно: кнопки под записью партии")]
    public Task КнопкиНавигации() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var form = new MainWindow();
            var game = Play(form, "e2e4", "e7e5");

            Press(form, "|<");
            Assert.True(game.Current.IsRoot, "«|<» — в начало");
            Press(form, ">");
            Assert.Equal("e4", game.Current.San);  // «>» — ход вперёд
            Press(form, ">|");
            Assert.Equal("e5", game.Current.San);  // «>|» — в конец
            Press(form, "<");
            Assert.Equal("e4", game.Current.San);  // «<» — ход назад

            // Ход не в конце партии создаёт вариант, кнопка делает его основной линией.
            Play(form, "c7c5");
            Assert.Equal("e5", game.MainLine()[1].San);
            Press(form, "Вариант→");
            Assert.Equal("c5", game.MainLine()[1].San);

            Press(form, "Удалить");
            Assert.Equal("e4", game.Current.San);  // удалён ход, на котором стояли
            Assert.Equal("e5", game.MainLine()[1].San);  // основной линией снова стал прежний ответ

            Press(form, "Флип");
            Assert.True(Field<BoardControl>(form, "_board").Flipped, "«Флип» переворачивает доску");
        });
    });

    [Fact(DisplayName = "Главное окно: комментарий записывается в текущий ход")]
    public Task Комментарий() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var form = new MainWindow();
            var game = GameOf(form);
            var comment = Field<TextBox>(form, "_commentBox");

            comment.Text = "до первого хода";
            Assert.Null(game.Root.Comment);  // у начальной позиции комментария нет

            Play(form, "e2e4");
            comment.Text = "  сильный ход  ";
            Assert.Equal("сильный ход", game.Current.Comment);  // пробелы по краям срезаны

            comment.Text = "   ";
            Assert.Null(game.Current.Comment);  // одни пробелы — комментария нет

            // Переход по партии подставляет в поле комментарий другого хода; записаться
            // в чужой ход он при этом не должен.
            comment.Text = "первый";
            Play(form, "e7e5");
            Assert.Equal(string.Empty, comment.Text);
            Assert.Null(game.Current.Comment);

            Hit(form, Key.Left);
            Assert.Equal("первый", comment.Text);
            Assert.Equal("первый", game.Current.Comment);
        });
    });

    [Fact(DisplayName = "Главное окно: имя файла партии собирается из имён игроков")]
    public Task ИмяФайла() => Ui.Run(() =>
    {
        WithSettingsFile(() =>
        {
            var form = new MainWindow();
            var game = GameOf(form);

            game.Headers["White"] = "Иванов";
            game.Headers["Black"] = "Петров";
            Assert.Matches(@"^Иванов-Петров-\d{8}\.pgn$", (string)Call(form, "BuildFileName")!);

            // Имена по умолчанию («?») в имя файла не попадают.
            game.Headers["White"] = "?";
            game.Headers["Black"] = "?";
            Assert.Matches(@"^Партия-\d{8}-\d{4}\.pgn$", (string)Call(form, "BuildFileName")!);

            // Неизвестный игрок заменяется цветом, запретные знаки — подчёркиванием.
            game.Headers["Black"] = "A/B:C";
            var name = (string)Call(form, "BuildFileName")!;
            Assert.StartsWith("Белые-A_B_C-", name);
            Assert.Equal(-1, name.IndexOfAny(Path.GetInvalidFileNameChars()));
        });
    });
}
