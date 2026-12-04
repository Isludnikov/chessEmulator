using Avalonia.Controls;
using Avalonia.Input;
using ChessEmulator.App;
using ChessEmulator.Chess;
using ChessEmulator.UI;
using Xunit;
using static ChessEmulator.UiTests.MainWindowHarness;

namespace ChessEmulator.UiTests;

/// <summary>
/// Главное окно: всё, что идёт через диалоги и буфер обмена. За пользователя отвечает
/// подставной набор диалогов — настоящий буфер обмена системы тесты не трогают.
/// </summary>
public class MainWindowDialogTests
{
    /// <summary>Ответы пользователя, заданные заранее, и запись того, что окно показало.</summary>
    private sealed class FakeDialogs : IUserDialogs
    {
        public string? Clipboard;
        public bool ConfirmAnswer;
        public string? PromptAnswer;
        public int? ChoiceAnswer;
        public string? OpenPath;
        public string? SavePath;
        public readonly List<string> Messages = [];
        public readonly List<string> Questions = [];
        public IReadOnlyList<string> OfferedChoices = [];
        public string? SuggestedName;

        public Task ShowMessageAsync(string title, string text)
        {
            Messages.Add(text);
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(string title, string text)
        {
            Questions.Add(text);
            return Task.FromResult(ConfirmAnswer);
        }

        public Task<string?> PromptAsync(string title, string message, string initial) =>
            Task.FromResult(PromptAnswer);

        public Task<int?> ChooseAsync(string title, IReadOnlyList<string> items, string acceptText)
        {
            OfferedChoices = items;
            return Task.FromResult(ChoiceAnswer);
        }

        public Task<string?> PickOpenFileAsync(string title, IReadOnlyList<FileFilter> filters,
            string? startDirectory) => Task.FromResult(OpenPath);

        public Task<string?> PickSaveFileAsync(string title, IReadOnlyList<FileFilter> filters,
            string suggestedName, string? startDirectory)
        {
            SuggestedName = suggestedName;
            return Task.FromResult(SavePath);
        }

        public Task<string?> GetClipboardTextAsync() => Task.FromResult(Clipboard);

        public Task SetClipboardTextAsync(string text)
        {
            Clipboard = text;
            return Task.CompletedTask;
        }

        public Task<PieceType?> PickPromotionAsync(PieceColor color) =>
            Task.FromResult<PieceType?>(PieceType.Knight);

        public Task<bool> EditEngineSettingsAsync(AppSettings settings) => Task.FromResult(false);
    }

    /// <summary>Клавиша команд меню в этой ОС.</summary>
    private static readonly KeyModifiers Command =
        OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    private static string SearchStatus(MainWindow form) => Field<TextBlock>(form, "_searchStatus").Text ?? "";

    /// <summary>Временная папка с файлами партий; после теста удаляется.</summary>
    private static async Task WithFolder(Func<string, Task> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ChessEmulatorTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            await body(dir);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact(DisplayName = "Главное окно: FEN и PGN копируются в буфер обмена")]
    public Task Копирование() => Ui.Run(() => WithSettingsFileAsync(async () =>
    {
        var dialogs = new FakeDialogs();
        var form = new MainWindow(null, dialogs);
        var game = Play(form, "e2e4", "e7e5");

        Assert.True(Hit(form, Key.C, Command), "сочетание обработано окном");
        Assert.Equal(game.CurrentPosition.ToFen(), dialogs.Clipboard);
        Assert.Equal("FEN скопирован в буфер обмена.", SearchStatus(form));

        await CallAsync(form, "CopyPgnAsync");
        Assert.Contains("1. e4 e5", dialogs.Clipboard);
        Assert.Equal("PGN скопирован в буфер обмена.", SearchStatus(form));
    }));

    [Fact(DisplayName = "Главное окно: партия и позиция вставляются из буфера обмена")]
    public Task Вставка() => Ui.Run(() => WithSettingsFileAsync(async () =>
    {
        var dialogs = new FakeDialogs { Clipboard = "1. e4 e5 2. Nf3 Nc6 *" };
        var form = new MainWindow(null, dialogs);

        await CallAsync(form, "PastePgnAsync");
        var game = GameOf(form);
        Assert.Equal(4, game.MainLine().Count);
        Assert.Equal("Nc6", game.Current.San);  // вставленная партия открыта на последнем ходе

        const string fen = "4k3/8/8/8/8/8/8/4K2R w K - 0 1";
        dialogs.Clipboard = fen;
        Assert.True(Hit(form, Key.V, Command), "сочетание обработано окном");
        Assert.Equal(fen, GameOf(form).StartFen);
        Assert.Empty(dialogs.Messages);

        // Мусор в буфере партию не портит: окно объясняет, что не так.
        dialogs.Clipboard = "не-фен";
        Hit(form, Key.V, Command);
        Assert.Equal(fen, GameOf(form).StartFen);
        Assert.StartsWith("Не удалось разобрать FEN:", Assert.Single(dialogs.Messages));

        // Пустой буфер — не ошибка, а просто нечего вставлять.
        dialogs.Clipboard = null;
        Hit(form, Key.V, Command);
        await CallAsync(form, "PastePgnAsync");
        Assert.Single(dialogs.Messages);

        // Позиция, введённая в диалоге «Новая партия из позиции», идёт тем же путём.
        const string typed = "4k3/8/8/8/8/8/8/R3K3 w Q - 0 1";
        dialogs.PromptAnswer = typed;
        await CallAsync(form, "NewGameFromFenAsync");
        Assert.Equal(typed, GameOf(form).StartFen);
    }));

    [Fact(DisplayName = "Главное окно: редактор спрашивает, прежде чем заменить партию с ходами")]
    public Task РедакторСпрашивает() => Ui.Run(() => WithSettingsFileAsync(async () =>
    {
        const string fen = "4k3/8/8/8/8/8/8/4K2R w K - 0 1";
        var dialogs = new FakeDialogs { ConfirmAnswer = false };
        var form = new MainWindow(null, dialogs);
        var board = Field<BoardControl>(form, "_board");
        var editor = Field<PositionEditorPanel>(form, "_editorPanel");
        var game = Play(form, "e2e4", "e7e5");

        EnterEditor(form);
        Assert.Null(editor.SetFen(fen));
        UiHarness.Press(UiHarness.FindButton(editor, "Применить"));
        Assert.Contains("ходы текущей партии потеряются", Assert.Single(dialogs.Questions));
        Assert.Equal(BoardMode.Edit, board.Mode);  // отказ оставляет в редакторе
        Assert.Same(game, GameOf(form));  // и партию не трогает

        dialogs.ConfirmAnswer = true;
        UiHarness.Press(UiHarness.FindButton(editor, "Применить"));
        Assert.Equal(BoardMode.Play, board.Mode);
        Assert.Equal(fen, GameOf(form).StartFen);  // согласие начинает партию с новой позиции

        // Отмена редактора ни о чём не спрашивает.
        Play(form, "e1e2");
        EnterEditor(form);
        Assert.True(Hit(form, Key.Escape), "Esc обработан окном");
        Assert.Equal(2, dialogs.Questions.Count);
        Assert.Equal("Ke2", GameOf(form).Current.San);
    }));

    [Fact(DisplayName = "Главное окно: партия сохраняется в файл и открывается из него")]
    public Task СохранениеИОткрытие() => Ui.Run(() => WithSettingsFileAsync(() => WithFolder(async dir =>
    {
        var path = Path.Combine(dir, "партия.pgn");
        var dialogs = new FakeDialogs { SavePath = path, OpenPath = path };
        var form = new MainWindow(null, dialogs);
        Play(form, "e2e4", "e7e5", "g1f3");

        await CallAsync(form, "SavePgnAsync");
        Assert.Matches(@"^Партия-\d{8}-\d{4}\.pgn$", dialogs.SuggestedName);  // имя предложено окном
        Assert.Contains("1. e4 e5 2. Nf3", File.ReadAllText(path));
        Assert.Equal(dir, AppSettings.Load().LastPgnDirectory);  // папка запомнена для следующего раза

        await CallAsync(form, "NewGameAsync");
        Assert.Empty(GameOf(form).MainLine());

        await CallAsync(form, "OpenPgnAsync");
        var game = GameOf(form);
        Assert.Equal(3, game.MainLine().Count);
        Assert.Equal("Nf3", game.Current.San);  // открытая партия показана на последнем ходе
        Assert.Empty(dialogs.Messages);

        // Отказ в диалоге выбора файла ничего не меняет.
        dialogs.OpenPath = null;
        await CallAsync(form, "OpenPgnAsync");
        Assert.Same(game, GameOf(form));
    })));

    [Fact(DisplayName = "Главное окно: из файла с несколькими партиями открывается выбранная")]
    public Task ВыборПартииИзФайла() => Ui.Run(() => WithSettingsFileAsync(() => WithFolder(async dir =>
    {
        var path = Path.Combine(dir, "турнир.pgn");
        File.WriteAllText(path,
            "[White \"Иванов\"]\n[Black \"Петров\"]\n[Result \"*\"]\n\n1. e4 e5 *\n\n" +
            "[White \"Сидоров\"]\n[Black \"Кузнецов\"]\n[Result \"*\"]\n\n1. d4 d5 2. c4 *\n");
        var dialogs = new FakeDialogs { OpenPath = path, ChoiceAnswer = 1 };
        var form = new MainWindow(null, dialogs);

        await CallAsync(form, "OpenPgnAsync");
        Assert.Equal(2, dialogs.OfferedChoices.Count);
        Assert.StartsWith("Иванов — Петров", dialogs.OfferedChoices[0]);
        Assert.Equal("c4", GameOf(form).Current.San);  // открыта вторая партия

        // Отказ от выбора оставляет прежнюю партию; пустой и битый файл — сообщение.
        var game = GameOf(form);
        dialogs.ChoiceAnswer = null;
        await CallAsync(form, "OpenPgnAsync");
        Assert.Same(game, GameOf(form));

        File.WriteAllText(path, string.Empty);
        await CallAsync(form, "OpenPgnAsync");
        Assert.Equal("В файле не найдено партий.", Assert.Single(dialogs.Messages));
        Assert.Same(game, GameOf(form));

        dialogs.OpenPath = Path.Combine(dir, "нет-такого.pgn");
        await CallAsync(form, "OpenPgnAsync");
        Assert.StartsWith("Не удалось прочитать файл:", dialogs.Messages[^1]);
    })));

    [Fact(DisplayName = "Главное окно: без движка подсказка объясняет, что делать")]
    public Task ПодсказкаБезДвижка() => Ui.Run(() => WithSettingsFileAsync(async () =>
    {
        var dialogs = new FakeDialogs();
        var form = new MainWindow(null, dialogs);

        await CallAsync(form, "PlayEngineMoveAsync", false, false);
        Assert.Contains("Движок не запущен", Assert.Single(dialogs.Messages));

        await CallAsync(form, "AnalyzeWholeGameAsync");
        Assert.Equal(2, dialogs.Messages.Count);
        Assert.True(GameOf(form).Current.IsRoot, "партия не тронута");
    }));

    [Fact(DisplayName = "Главное окно: в редакторе сочетания клавиш партию не подменяют")]
    public Task СочетанияВРедакторе() => Ui.Run(() => WithSettingsFileAsync(async () =>
    {
        var dialogs = new FakeDialogs { Clipboard = "4k3/8/8/8/8/8/8/4K2R w K - 0 1" };
        var form = new MainWindow(null, dialogs);
        var game = Play(form, "e2e4");

        EnterEditor(form);
        Assert.False(Hit(form, Key.V, Command), "вставка из-под редактора не работает");
        Assert.False(Hit(form, Key.N, Command), "новая партия — тоже");
        Assert.Same(game, GameOf(form));
        Assert.Single(game.MainLine());
    }));
}
