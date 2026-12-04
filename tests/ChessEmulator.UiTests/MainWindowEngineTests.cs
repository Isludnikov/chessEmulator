using ChessEmulator.App;
using ChessEmulator.Chess;
using ChessEmulator.Engine;
using ChessEmulator.UI;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Xunit;
using static ChessEmulator.UiTests.MainWindowHarness;

namespace ChessEmulator.UiTests;

/// <summary>
/// Главное окно с живым движком: запуск, ход соперника, подсказка, разбор партии, зависание
/// и перезапуск. Движок — поддельный, из tests/FakeUciEngine: на любой go он отвечает e2e4.
/// Окно по-прежнему не показывается, поэтому движок поднимаем тем же методом, что и событие Opened.
/// </summary>
public class MainWindowEngineTests
{
    /// <summary>
    /// Поддельный движок кладётся в выходную папку теста ссылкой на проект FakeUciEngine.
    /// Путь можно переопределить переменной среды CHESS_TESTS_ENGINE.
    /// </summary>
    private static string FakeEnginePath =>
        Environment.GetEnvironmentVariable("CHESS_TESTS_ENGINE")
        ?? Path.Combine(AppContext.BaseDirectory, "FakeUciEngine" + EngineLocator.ExecutableSuffix);

    private const int EngineWhiteMode = 2;  // «Играю чёрными — движок белыми»
    private const int EngineBlackMode = 1;  // «Играю белыми — движок чёрными»

    /// <summary>
    /// Создаёт окно с настройками, в которых прописан поддельный движок. Постоянный анализ
    /// по умолчанию выключен: бесконечный поиск не кончается сам, и задачи окна нельзя было бы
    /// дождаться. Движок закрываем сами — окно делает это только при закрытии.
    /// </summary>
    private static Task WithFormAsync(Func<MainWindow, Task> body, Action<AppSettings>? configure = null) =>
        Ui.Run(() => WithSettingsFileAsync(async () =>
        {
            var settings = new AppSettings
            {
                EnginePath = FakeEnginePath,
                AutoAnalyze = false,
                EngineMoveTimeMs = 100,
                GameAnalysisMoveTimeMs = 100
            };
            configure?.Invoke(settings);
            settings.Save();

            var form = new MainWindow();
            try
            {
                await body(form);
            }
            finally
            {
                Engine(form).Dispose();
            }
        }));

    private static Task StartEngine(MainWindow form) => CallAsync(form, "AutoStartEngineAsync");

    private static UciEngine Engine(MainWindow form) => Field<UciEngine>(form, "_engine");

    private static string EngineStatus(MainWindow form) => Field<TextBlock>(form, "_engineStatus").Text!;

    private static string SearchStatus(MainWindow form) => Field<TextBlock>(form, "_searchStatus").Text ?? "";

    private static string OpponentStatus(MainWindow form) =>
        Field<TextBlock>(form, "_opponentStatus").Text ?? "";

    private static string Advice(MainWindow form) => Field<TextBlock>(form, "_adviceBox").Text ?? "";
    private static EngineLineRow Row(ListBox lines, int index) => (EngineLineRow)lines.Items[index]!;

    private static BoardControl Board(MainWindow form) => Field<BoardControl>(form, "_board");

    private static List<BoardArrow> Arrows(MainWindow form)
    {
        return [.. Board(form).Arrows];
    }

    /// <summary>Команды, ушедшие движку, в порядке отправки.</summary>
    private static List<string> Sent(MainWindow form) =>
        [.. Field<UciLog>(form, "_uciLog").Snapshot().Select(e => e.Text).Where(t => t.StartsWith("> "))];

    private static Task EngineMove(MainWindow form, bool applyToBoard) =>
        CallAsync(form, "PlayEngineMoveAsync", applyToBoard, false);

    /// <summary>Ждёт условия, не останавливая очередь сообщений окна.</summary>
    private static async Task WaitFor(Func<bool> condition, string what, int timeoutMs = 15_000)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > until) Assert.Fail("Не дождались: " + what);
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>Сжимает сторожевые сроки движка, чтобы зависание обнаруживалось за доли секунды.</summary>
    private static void MakeImpatient(UciEngine engine)
    {
        engine.MoveTimeMargin = TimeSpan.FromMilliseconds(100);
        engine.StopTimeout = TimeSpan.FromMilliseconds(200);
        engine.SilenceTimeout = TimeSpan.FromMilliseconds(400);
    }

    [Fact(DisplayName = "Главное окно: движок из настроек запускается и готов к работе")]
    public Task ЗапускДвижка() => WithFormAsync(async form =>
    {
        Assert.False(Field<Button>(form, "_hintButton").IsEnabled, "без движка подсказку не спросить");

        await StartEngine(form);

        Assert.True(Engine(form).IsRunning, "движок запущен");
        Assert.Equal("Движок: FakeFish 1.2", EngineStatus(form));
        Assert.Equal("FakeFish 1.2 готов к работе.", Advice(form));
        Assert.True(Field<Button>(form, "_hintButton").IsEnabled, "кнопки движка открыты");
        Assert.True(Field<Button>(form, "_playBestButton").IsEnabled);

        // Движок получил постоянные параметры и начал новую партию.
        var sent = Sent(form);
        Assert.Contains("> setoption name MultiPV value 3", sent);
        Assert.Contains("> ucinewgame", sent);
        Assert.Equal(FakeEnginePath, AppSettings.Load().EnginePath);  // путь запомнен
    });

    [Fact(DisplayName = "Главное окно: файл движка не запустился — окно сообщает об ошибке")]
    public Task ОшибкаЗапуска() => WithFormAsync(async form =>
    {
        var missing = Path.Combine(Path.GetTempPath(), "нет-такого-движка-" + Guid.NewGuid().ToString("N") + ".exe");

        await CallAsync(form, "StartEngineAsync", missing);

        Assert.False(Engine(form).IsRunning);
        Assert.Equal("Движок: ошибка запуска", EngineStatus(form));
        Assert.StartsWith("Не удалось запустить движок:", Advice(form));
        Assert.False(Field<Button>(form, "_hintButton").IsEnabled);
    });

    [Fact(DisplayName = "Главное окно: постоянный анализ показывает варианты, пробел его останавливает")]
    public Task ПостоянныйАнализ() => WithFormAsync(async form =>
    {
        // Запуск не кончится, пока идёт бесконечный анализ, поэтому его не ждём.
        var start = StartEngine(form);
        var lines = Field<ListBox>(form, "_linesView");
        await WaitFor(() => lines.Items.Count == 2, "строки анализа в списке вариантов");

        Assert.Equal("1. e4 e5 2. Nf3", Row(lines, 0).Line);
        Assert.Equal("1. d4 d5", Row(lines, 1).Line);
        Assert.Contains("Лучший ход: e4.", Advice(form));
        Assert.Contains(Arrows(form), a => new Move(a.From, a.To).ToUci() == "e2e4");
        Assert.Contains("> go infinite", Sent(form));

        Assert.True(Hit(form, Key.Space), "пробел выключает анализ");
        await start;  // движок ответил на stop — поиск закончился

        Assert.Contains("> stop", Sent(form));
        Assert.False(Engine(form).IsSearching, "анализ остановлен");
        // Строку состояния чистит продолжение того же stop; оно может стоять в очереди за нами.
        await WaitFor(() => SearchStatus(form) == string.Empty, "строка состояния очищена");
    }, settings => settings.AutoAnalyze = true);

    [Fact(DisplayName = "Главное окно: подсказка показывает ход стрелкой, но не делает его")]
    public Task Подсказка() => WithFormAsync(async form =>
    {
        await StartEngine(form);

        await EngineMove(form, applyToBoard: false);

        Assert.StartsWith("Подсказка: e4 (оценка ", Advice(form));
        var arrow = Assert.Single(Arrows(form));
        Assert.Equal("e2e4", new Move(arrow.From, arrow.To).ToUci());
        Assert.True(GameOf(form).Current.IsRoot, "ход на доску не поставлен");

        // Движок свободен, доска снова отвечает.
        Assert.False(Field<bool>(form, "_engineBusyWithMove"));
        Assert.True(Board(form).InteractionEnabled);
        Assert.True(Field<Button>(form, "_hintButton").IsEnabled);
        Assert.Contains("> go movetime 100", Sent(form));
    });

    [Fact(DisplayName = "Главное окно: «сыграть лучший» ставит ход движка на доску")]
    public Task СыгратьЛучший() => WithFormAsync(async form =>
    {
        await StartEngine(form);

        await EngineMove(form, applyToBoard: true);

        var game = GameOf(form);
        Assert.Equal("e4", game.Current.San);
        Assert.Single(game.MainLine());
        Assert.Equal(game.CurrentPosition.ToFen(), Field<TextBox>(form, "_fenBox").Text);
        Assert.Equal(string.Empty, OpponentStatus(form));  // это не ход соперника
        Assert.True(Board(form).InteractionEnabled);
    });

    [Fact(DisplayName = "Главное окно: движок, играющий белыми, ходит сразу после запуска")]
    public Task ДвижокИграетБелыми() => WithFormAsync(async form =>
    {
        Field<ComboBox>(form, "_playModeBox").SelectedIndex = EngineWhiteMode;
        Assert.True(GameOf(form).Current.IsRoot, "без движка ходить некому");

        await StartEngine(form);

        var game = GameOf(form);
        Assert.Equal("e4", game.Current.San);
        Assert.Single(game.MainLine());  // ответил один раз и ждёт человека
        Assert.Equal("Соперник (Максимум): e4.", OpponentStatus(form));
        Assert.False(Field<bool>(form, "_engineBusyWithMove"));
        Assert.True(Board(form).InteractionEnabled, "ход за человеком");

        // На полной силе параметры движка между ходами не трогают.
        Assert.DoesNotContain(Sent(form), c => c.Contains("Skill Level value 0"));
    });

    [Fact(DisplayName = "Главное окно: слабый соперник ослабляется на один ход, затем сила возвращается")]
    public Task СлабыйСоперник() => WithFormAsync(async form =>
    {
        Field<ComboBox>(form, "_playModeBox").SelectedIndex = EngineWhiteMode;

        await StartEngine(form);

        var game = GameOf(form);
        Assert.Single(game.MainLine());
        Assert.StartsWith("Соперник (Новичок)", OpponentStatus(form));

        // Skill Level: полная сила при запуске, ослабление перед ходом, возврат после него.
        string[] expected =
        [
            "> setoption name Skill Level value 20",
            "> setoption name Skill Level value 0",
            "> setoption name Skill Level value 20"
        ];
        Assert.Equal(expected, Sent(form).Where(c => c.Contains("Skill Level")));

        // Поиск соперника ограничен глубиной уровня и временем: настройка (100 мс) строже уровня (150 мс).
        Assert.Contains("> go depth 4 movetime 100", Sent(form));
    }, settings => settings.Difficulty = DifficultyLevel.Beginner);

    [Fact(DisplayName = "Главное окно: невозможный ход движка на доску не попадает")]
    public Task НевозможныйХодДвижка() => WithFormAsync(async form =>
    {
        Field<ComboBox>(form, "_playModeBox").SelectedIndex = EngineBlackMode;
        await StartEngine(form);

        // Поддельный движок и за чёрных отвечает e2e4 — такого хода в позиции нет.
        var game = Play(form, "e2e4");
        Assert.True(Field<bool>(form, "_engineBusyWithMove"), "движок взялся отвечать");
        Assert.False(Board(form).InteractionEnabled, "пока он думает, доска закрыта");
        await WaitFor(() => !Field<bool>(form, "_engineBusyWithMove"), "движок освободился");

        Assert.Contains("> position startpos moves e2e4", Sent(form));  // движка спросили про эту позицию
        Assert.Equal("e4", game.Current.San);
        Assert.Single(game.MainLine());
        Assert.Equal(string.Empty, OpponentStatus(form));
        Assert.True(Board(form).InteractionEnabled, "партию можно продолжать руками");

        // Возврат к анализу сообщение не стирает; оно уходит вместе с позицией.
        Assert.Equal("Движок не предложил ход.", SearchStatus(form));
        Hit(form, Key.Left);
        Assert.Equal(string.Empty, SearchStatus(form));
    });

    [Fact(DisplayName = "Главное окно: новая партия сообщается движку")]
    public Task НоваяПартия() => WithFormAsync(async form =>
    {
        await StartEngine(form);
        var old = Play(form, "e2e4", "e7e5");

        await CallAsync(form, "NewGameAsync");

        var game = GameOf(form);
        Assert.NotSame(old, game);
        Assert.Empty(game.MainLine());
        Assert.Equal(Position.StartFen, Field<TextBox>(form, "_fenBox").Text);
        Assert.Equal(2, Sent(form).Count(c => c == "> ucinewgame"));  // при запуске и сейчас
    });

    [Fact(DisplayName = "Главное окно: разбор партии оценивает каждую позицию")]
    public Task РазборПартии() => WithFormAsync(async form =>
    {
        await StartEngine(form);
        var game = Play(form, "e2e4", "e7e5");

        await CallAsync(form, "AnalyzeWholeGameAsync");

        Assert.Equal("Разбор партии завершён.", SearchStatus(form));
        List<MoveNode> nodes = [game.Root, .. game.MainLine()];
        Assert.Equal(3, nodes.Count);
        Assert.All(nodes, node => Assert.True(node.EvalCp.HasValue || node.MateIn.HasValue, "позиция оценена"));

        // Движок всегда называет +0.31 за сторону на ходу; в записи оценка — с точки зрения белых.
        Assert.Equal(31, nodes[0].EvalCp);
        Assert.Equal(-31, nodes[1].EvalCp);
        Assert.Equal(31, nodes[2].EvalCp);

        // Позиции уходят движку по порядку, каждая — отдельным поиском с лимитом разбора.
        var sent = Sent(form);
        Assert.Contains("> position startpos moves e2e4 e7e5", sent);
        Assert.Equal(3, sent.Count(c => c == "> go movetime 100"));

        Assert.Null(Field<CancellationTokenSource?>(form, "_gameAnalysisCts"));
        Assert.True(Board(form).InteractionEnabled, "после разбора доска открыта");
        Assert.True(Field<Button>(form, "_hintButton").IsEnabled);
    });

    [Fact(DisplayName = "Главное окно: итог разбора виден и при вернувшемся постоянном анализе")]
    public Task ИтогРазбораПриАнализе() => WithFormAsync(async form =>
    {
        var start = StartEngine(form);  // не кончится, пока идёт бесконечный анализ
        var lines = Field<ListBox>(form, "_linesView");
        await WaitFor(() => lines.Items.Count == 2, "строки анализа до разбора");

        Play(form, "e2e4", "e7e5");
        Hit(form, Key.Home);  // в начальной позиции ход движка e2e4 законен — анализ покажет строки

        // После разбора анализ возвращается сам и пишет в ту же строку состояния.
        var analysis = CallAsync(form, "AnalyzeWholeGameAsync");
        await WaitFor(() => SearchStatus(form).Contains("глубина") && lines.Items.Count == 2,
            "строки вернувшегося анализа");

        Assert.StartsWith("Разбор партии завершён.  •  глубина ", SearchStatus(form));

        Hit(form, Key.Space);  // останавливаем анализ, чтобы дождаться задач окна
        await analysis;
        await start;
        Assert.StartsWith("Разбор партии завершён.", SearchStatus(form));

        // Сообщение относится к позиции, на которой получено: ушли с неё — его нет.
        Hit(form, Key.Right);
        Assert.DoesNotContain("Разбор партии", SearchStatus(form));
    }, settings => settings.AutoAnalyze = true);

    [Fact(DisplayName = "Главное окно: повторная команда разбора прерывает его")]
    public Task РазборПрерывается() => WithFormAsync(async form =>
    {
        await StartEngine(form);
        Play(form, "e2e4", "e7e5");

        var game = GameOf(form);
        var analysis = CallAsync(form, "AnalyzeWholeGameAsync");
        Assert.NotNull(Field<CancellationTokenSource?>(form, "_gameAnalysisCts"));
        Assert.False(Board(form).InteractionEnabled, "во время разбора доска закрыта");
        Assert.False(Field<Button>(form, "_hintButton").IsEnabled);

        // Ход человека во время разбора не принимается.
        Play(form, "g1f3");
        Assert.Equal(2, GameOf(form).MainLine().Count);

        await CallAsync(form, "AnalyzeWholeGameAsync");  // второй вызов — отмена
        await analysis;

        // Разбор оборван на первой же позиции: до последней он не дошёл, знаков не расставил.
        var last = game.MainLine()[^1];
        Assert.False(last.EvalCp.HasValue || last.MateIn.HasValue, "последняя позиция осталась без оценки");
        Assert.Equal(1, Sent(form).Count(c => c == "> go movetime 100"));
        Assert.Equal("Разбор партии прерван.", SearchStatus(form));
        Assert.Null(Field<CancellationTokenSource?>(form, "_gameAnalysisCts"));
        Assert.True(Board(form).InteractionEnabled);
    });

    [Fact(DisplayName = "Главное окно: зависший движок перезапускается, повторное зависание — уже нет")]
    public Task ЗависаниеДвижка() => WithFormAsync(async form =>
    {
        await StartEngine(form);
        var first = Engine(form);
        MakeImpatient(first);
        first.Send("test-mode wedge");  // после go движок молчит и не слышит stop

        var move = EngineMove(form, applyToBoard: false);
        await WaitFor(
            () => !ReferenceEquals(Engine(form), first) && EngineStatus(form) == "Движок: FakeFish 1.2"
                  && !Field<bool>(form, "_restartingEngine"),
            "перезапуск зависшего движка");
        await move;

        var second = Engine(form);
        Assert.True(first.IsWedged, "прежний движок объявлен зависшим");
        Assert.False(first.IsRunning, "и снят");
        Assert.True(second.IsRunning, "новый движок запущен");
        Assert.False(Field<bool>(form, "_engineBusyWithMove"), "флаг занятости отобран у пропавшего хода");
        Assert.True(Board(form).InteractionEnabled);
        Assert.True(Field<Button>(form, "_hintButton").IsEnabled);

        var log = Field<UciLog>(form, "_uciLog").Snapshot().Select(e => e.Text).ToList();
        Assert.Contains(log, t => t.StartsWith("* движок не отвечает:"));
        Assert.Equal(2, log.Count(t => t.StartsWith("* запуск движка:")));

        // Отчёт о зависании лежит рядом с настройками — то есть во временной папке теста.
        var report = Path.Combine(Path.GetDirectoryName(AppSettings.SettingsPath)!, "uci-hang.log");
        Assert.True(File.Exists(report), "отчёт о зависании сохранён");
        Assert.Contains("движок не отвечает", File.ReadAllText(report));

        // Второе зависание подряд: карусель перезапусков не нужна, окно просит вмешаться.
        MakeImpatient(second);
        second.Send("test-mode wedge");
        await EngineMove(form, applyToBoard: false);
        await WaitFor(() => Advice(form).StartsWith("Движок повторно перестал отвечать"), "сообщение о повторном отказе");

        Assert.Same(second, Engine(form));
        Assert.False(second.IsRunning, "повторно зависший движок не перезапущен");
        Assert.Equal("Движок: не отвечает", EngineStatus(form));
        Assert.StartsWith("Движок не отвечает:", SearchStatus(form));
        Assert.False(Field<Button>(form, "_hintButton").IsEnabled);
    });
}
