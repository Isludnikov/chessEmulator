using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using ChessEmulator.App;
using ChessEmulator.Chess;
using ChessEmulator.Engine;
// У окна есть собственное свойство Position (место на экране), поэтому позицию на доске
// называем явно.
using ChessPosition = ChessEmulator.Chess.Position;

namespace ChessEmulator.UI;

/// <summary>Строка списка вариантов движка.</summary>
internal sealed record EngineLineRow(string Score, string Depth, string Line, EngineInfo Info, bool Best);

public sealed class MainWindow : Window
{
    // Значения совпадают с индексами _playModeBox (см. CurrentMode), поэтому Analysis нужен,
    // хотя по имени нигде не упоминается.
    private enum PlayMode
    {
        // ReSharper disable once UnusedMember.Local
        Analysis,
        EngineBlack,
        EngineWhite
    }

    private readonly AppSettings _settings;
    private readonly IUserDialogs _dialogs;
    private Game _game;
    private UciEngine _engine = new();

    private readonly BoardControl _board = new();
    private readonly EvalBar _evalBar = new();
    private readonly MoveListView _moveList = new();
    private readonly ListBox _linesView = new();
    private readonly SelectableTextBlock _adviceBox = new();
    private readonly TextBox _fenBox = new();
    private readonly TextBox _commentBox = new();
    private readonly ComboBox _playModeBox = new();
    private readonly ComboBox _difficultyBox = new();
    private readonly TextBlock _difficultyHint = new();
    private readonly Button _hintButton = new();
    private readonly Button _playBestButton = new();

    /// <summary>
    /// Разброс ходов соперника на слабых уровнях. Поле, а не Random.Shared: всё крутится
    /// в потоке интерфейса, зато при нужде датчик можно посеять.
    /// </summary>
    private readonly Random _random = new();

    private readonly TextBlock _engineStatus = StatusCell();
    private readonly TextBlock _searchStatus = StatusCell();
    private readonly TextBlock _opponentStatus = StatusCell();
    private readonly TextBlock _resultStatus = StatusCell();
    private readonly ProgressBar _progress = new();

    private MenuItem _analysisMenuItem = null!;
    private ToggleButton _analysisButton = null!;
    private MenuItem _engineHintsMenuItem = null!;
    private MenuItem _arrowMenuItem = null!;

    /// <summary>Чем объясняем пустую панель советов, когда подсказки выключены.</summary>
    private const string HintsOffText = "Подсказки движка выключены (H включает).";

    /// <summary>Клавиша команд меню: Cmd в macOS, Ctrl в остальных системах.</summary>
    private static readonly KeyModifiers CommandKey =
        OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    // Редактор позиции
    private readonly PositionEditorPanel _editorPanel = new();
    private const double EditorMinHeight = 480;
    private Grid _rightGrid = null!;
    private Control _enginePanel = null!;
    private Control _editorHost = null!;
    private Control _linesHeader = null!;
    private StackPanel _navPanel = null!;
    private StackPanel _toolBar = null!;
    private Button _editButton = null!;
    private MenuItem _fileMenu = null!;
    private MenuItem _engineMenu = null!;
    private bool _editing;
    private bool _confirmingEdit;
    private (GridLength Top, GridLength Bottom)? _savedRows;

    /// <summary>Узел, на котором плашку с результатом закрыли вручную: туда её не возвращаем.</summary>
    private MoveNode? _bannerDismissedFor;

    private readonly Dictionary<int, EngineInfo> _lines = new();
    private int _analysisGeneration;

    /// <summary>Номер поиска текущего анализа; строки info остальных поисков не показываем. 0 — никакого.</summary>
    private long _analysisSearchId;

    private bool _engineBusyWithMove;

    /// <summary>
    /// Номер хода движка. Флаг занятости сбрасывает только владелец текущего номера: иначе
    /// ход, прерванный перезапуском движка, погасил бы флаг уже следующего хода.
    /// </summary>
    private int _engineMoveSeq;

    /// <summary>Номер запуска движка: запоздавший запуск, который обогнал более новый, молча выходит.</summary>
    private int _engineStartGeneration;
    private CancellationTokenSource? _gameAnalysisCts;
    private bool _suppressCommentEvents;
    private readonly UciLog _uciLog = new();
    private UciLogWindow? _uciLogWindow;
    private bool _restartingEngine;
    private DateTime _lastEngineRestartUtc = DateTime.MinValue;

    /// <summary>
    /// Итог последнего действия движка («Разбор партии завершён.», «Движок не предложил ход.»).
    /// Сразу за таким сообщением возвращается постоянный анализ, и без этого поля он затирал бы
    /// его раньше, чем человек успеет прочесть. Живёт, пока позиция на доске не сменится.
    /// </summary>
    private string? _statusNotice;

    private string? _engineLimitFen;
    private string? _engineLimit;

    public MainWindow() : this(null, null)
    {
    }

    public MainWindow(string? pgnPath) : this(pgnPath, null)
    {
    }

    /// <summary>Тесты подставляют свои диалоги, чтобы отвечать за пользователя.</summary>
    internal MainWindow(string? pgnPath, IUserDialogs? dialogs)
    {
        _settings = AppSettings.Load();
        _dialogs = dialogs ?? new WindowDialogs(this);
        _game = new Game();

        Title = "Chess Emulator — анализ партий со Stockfish";
        MinWidth = 1100;
        MinHeight = 720;
        Width = 1500;
        Height = 950;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Look.Window;

        BuildUi();
        WireEvents();
        ApplyEngineHints();
        RefreshAll();

        // Файл партии читаем уже в открытом окне: выбор партии и сообщения об ошибках —
        // диалоги, а им нужен владелец на экране.
        Opened += async (_, _) =>
        {
            if (!string.IsNullOrEmpty(pgnPath) && await ReadPgnFileAsync(pgnPath) is { } startupGame)
            {
                _game = startupGame;
                _moveList.Game = _game;
                RefreshAll(startAnalysis: false);
            }
            await AutoStartEngineAsync();
        };
    }

    // ------------------------------------------------------------ Интерфейс

    private static TextBlock StatusCell() => new()
    {
        Foreground = Look.Text,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(8, 3)
    };

    private void BuildUi()
    {
        var menu = BuildMenu();
        var toolBar = BuildToolBar();
        var statusBar = BuildStatusBar();

        // ---- левая часть: шкала оценки + доска
        var boardHost = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("34,*"),
            Background = Look.Window,
            Margin = new Thickness(10)
        };
        _evalBar.Margin = new Thickness(0, 0, 6, 0);
        _board.Flipped = _settings.BoardFlipped;
        _board.ShowCoordinates = _settings.ShowCoordinates;
        _board.ShowLegalMoveHints = _settings.ShowLegalMoveHints;
        Grid.SetColumn(_board, 1);
        boardHost.Children.Add(_evalBar);
        boardHost.Children.Add(_board);

        // ---- правая часть: движок сверху, запись партии снизу
        _rightGrid = new Grid { RowDefinitions = new RowDefinitions("52*,6,48*") };
        _rightGrid.RowDefinitions[0].MinHeight = 240;
        _rightGrid.RowDefinitions[2].MinHeight = 160;

        // Панель редактора и панель движка занимают одно место и переключаются видимостью:
        // так не теряется состояние списка вариантов и не дёргается раскладка.
        _enginePanel = BuildEnginePanel();
        _editorHost = new ScrollViewer
        {
            Content = _editorPanel,
            Background = Look.Panel,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            IsVisible = false
        };
        var top = new Panel { Children = { _editorHost, _enginePanel } };

        var rightSplitter = new GridSplitter
        {
            ResizeDirection = GridResizeDirection.Rows,
            Background = Look.Splitter
        };
        Grid.SetRow(rightSplitter, 1);
        var gamePanel = BuildGamePanel();
        Grid.SetRow(gamePanel, 2);
        _rightGrid.Children.Add(top);
        _rightGrid.Children.Add(rightSplitter);
        _rightGrid.Children.Add(gamePanel);

        var split = new Grid { ColumnDefinitions = new ColumnDefinitions("760,6,*") };
        split.ColumnDefinitions[0].MinWidth = 420;
        split.ColumnDefinitions[2].MinWidth = 420;
        var splitter = new GridSplitter
        {
            ResizeDirection = GridResizeDirection.Columns,
            Background = Look.Splitter
        };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(_rightGrid, 2);
        split.Children.Add(boardHost);
        split.Children.Add(splitter);
        split.Children.Add(_rightGrid);

        // Доска квадратная, поэтому левой панели хватает ширины по её высоте —
        // остальное место отдаём анализу и записи партии.
        split.SizeChanged += (_, e) =>
        {
            var available = e.NewSize.Width - 6;
            if (available <= 0) return;
            var desired = e.NewSize.Height + 34;
            split.ColumnDefinitions[0].Width =
                new GridLength(Math.Clamp(desired, 420, Math.Max(420, available - 420)));
        };

        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(toolBar, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        Content = new DockPanel { Children = { menu, toolBar, statusBar, split } };
    }

    private Control BuildEnginePanel()
    {
        // Шапка в две строки: режим с кнопками и сложность. В одну строку они не влезают —
        // при минимальной ширине окна правой панели достаётся всего 420 точек.
        var panel = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,120"),
            Background = Look.Panel
        };

        _playModeBox.Width = 250;
        _playModeBox.ItemsSource = new[]
        {
            "Анализ (ходят оба)", "Играю белыми — движок чёрными", "Играю чёрными — движок белыми"
        };
        _playModeBox.SelectedIndex = 0;

        StyleEngineButton(_hintButton, "Подсказка", "Показать лучший ход, не делая его");
        _hintButton.Click += async (_, _) => await PlayEngineMoveAsync(applyToBoard: false);

        StyleEngineButton(_playBestButton, "Сыграть лучший", "Сделать ход, который советует движок");
        _playBestButton.Click += async (_, _) => await PlayEngineMoveAsync(applyToBoard: true);

        _difficultyBox.Name = "difficultyBox";
        _difficultyBox.Width = 170;
        _difficultyBox.ItemsSource = Difficulty.All.Select(p => p.Title).ToList();
        _difficultyBox.SelectedIndex = Difficulty.IndexOf(_settings.Difficulty);

        _difficultyHint.Foreground = Look.Dim;
        _difficultyHint.VerticalAlignment = VerticalAlignment.Center;
        _difficultyHint.Margin = new Thickness(8, 0, 0, 0);
        _difficultyHint.TextTrimming = TextTrimming.CharacterEllipsis;
        _difficultyHint.Text = CurrentDifficulty().Hint;

        var modeRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { HeaderLabel("Режим:"), _playModeBox, _hintButton, _playBestButton }
        };
        var difficultyRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 4, 0, 0),
            Children = { HeaderLabel("Сложность:"), _difficultyBox, _difficultyHint }
        };
        var header = new StackPanel { Margin = new Thickness(8, 8, 8, 6), Children = { modeRow, difficultyRow } };

        // Шапка списка — отдельная строка с теми же колонками, что и у строк вариантов.
        var linesHeader = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("80,70,*"),
            Margin = new Thickness(16, 0, 8, 2)
        };
        AddCell(linesHeader, 0, "Оценка", Look.Dim);
        AddCell(linesHeader, 1, "Глубина", Look.Dim);
        AddCell(linesHeader, 2, "Вариант", Look.Dim);
        _linesHeader = linesHeader;
        Grid.SetRow(linesHeader, 1);

        _linesView.Background = Look.Field;
        _linesView.BorderThickness = new Thickness(0);
        _linesView.Margin = new Thickness(8, 0);
        _linesView.ItemTemplate = new FuncDataTemplate<EngineLineRow>((row, _) =>
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("80,70,*") };
            if (row == null) return grid;
            var brush = row.Best ? Look.Good : Look.Text;
            AddCell(grid, 0, row.Score, brush);
            AddCell(grid, 1, row.Depth, brush);
            AddCell(grid, 2, row.Line, brush);
            return grid;
        });
        _linesView.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(PaddingProperty, new Thickness(8, 3)),
                new Setter(MinHeightProperty, 0.0)
            }
        });
        _linesView.DoubleTapped += OnEngineLineDoubleClick;
        Grid.SetRow(_linesView, 2);

        _adviceBox.Foreground = Look.Text;
        _adviceBox.FontSize = 13;
        _adviceBox.TextWrapping = TextWrapping.Wrap;
        _adviceBox.Text = "Движок не запущен.";
        var advice = new Border
        {
            Background = Look.Field,
            Margin = new Thickness(8, 6, 8, 8),
            Padding = new Thickness(8, 6),
            Child = new ScrollViewer
            {
                Content = _adviceBox,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            }
        };
        Grid.SetRow(advice, 3);

        panel.Children.Add(header);
        panel.Children.Add(linesHeader);
        panel.Children.Add(_linesView);
        panel.Children.Add(advice);
        return panel;
    }

    private static TextBlock HeaderLabel(string text) => new()
    {
        Text = text,
        Foreground = Look.Text,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 6, 0)
    };

    private static void AddCell(Grid grid, int column, string text, IBrush brush)
    {
        var cell = new TextBlock
        {
            Text = text,
            Foreground = brush,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(cell, column);
        grid.Children.Add(cell);
    }

    private static void StyleEngineButton(Button button, string text, string tooltip)
    {
        button.Content = text;
        button.Padding = new Thickness(10, 3);
        button.MinHeight = 26;
        button.Margin = new Thickness(8, 0, 0, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(button, tooltip);
    }

    private Control BuildGamePanel()
    {
        var panel = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto,60,Auto"),
            Background = Look.Panel
        };

        _moveList.Game = _game;
        var moves = new ScrollViewer
        {
            Content = _moveList,
            Background = Look.Brush(MoveListView.BackColor),
            Margin = new Thickness(8, 8, 8, 0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };

        var nav = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4, 8, 2) };
        _navPanel = nav;
        nav.Children.Add(Look.Button("|<", () => { _game.GoToStart(); RefreshAll(); }, "В начало (Home)"));
        nav.Children.Add(Look.Button("<", () => { _game.GoBack(); RefreshAll(); }, "Назад (←)"));
        nav.Children.Add(Look.Button(">", () => { _game.GoForward(); RefreshAll(); }, "Вперёд (→)"));
        nav.Children.Add(Look.Button(">|", () => { _game.GoToEnd(); RefreshAll(); }, "В конец (End)"));
        nav.Children.Add(Look.Button("Флип", ToggleFlip, "Перевернуть доску (F)"));
        nav.Children.Add(Look.Button("Удалить", DeleteCurrentMove, "Удалить ход и продолжение (Del)"));
        nav.Children.Add(Look.Button("Вариант→", () =>
        {
            _game.PromoteToMainLine();
            RefreshAll();
        }, "Сделать вариант основной линией"));
        Grid.SetRow(nav, 1);

        _commentBox.AcceptsReturn = true;
        _commentBox.TextWrapping = TextWrapping.Wrap;
        _commentBox.Margin = new Thickness(8, 2);
        _commentBox.PlaceholderText = "Комментарий к ходу";
        // Событие TextChanged приходит с задержкой, через очередь; нам нужна запись в ход
        // сразу — иначе текст успел бы уйти в соседний ход при быстром листании.
        _commentBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty) OnCommentChanged();
        };
        Grid.SetRow(_commentBox, 2);

        _fenBox.Margin = new Thickness(8, 2, 8, 8);
        _fenBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            // В режиме редактора FEN правит расстановку, а не начинает новую партию.
            if (_editing) _editorPanel.SetFen(_fenBox.Text);
            else Fire(() => LoadFenAsync(_fenBox.Text ?? string.Empty));
        };
        Grid.SetRow(_fenBox, 3);

        panel.Children.Add(moves);
        panel.Children.Add(nav);
        panel.Children.Add(_commentBox);
        panel.Children.Add(_fenBox);
        return panel;
    }

    /// <summary>
    /// Запускает асинхронное действие из обработчика события. Исключение из него уходит
    /// в диспетчер (см. Program), а не теряется в брошенной задаче.
    /// </summary>
    private static async void Fire(Func<Task> action) => await action();

    private static MenuItem Item(string header, Action onClick, KeyGesture? gesture = null)
    {
        var item = new MenuItem { Header = header, InputGesture = gesture };
        item.Click += (_, _) => onClick();
        return item;
    }

    private static KeyGesture Command(Key key) => new(key, CommandKey);

    /// <summary>
    /// Галочка пункта меню. Ставим её сами: состояние диктуют настройки, а не щелчок, —
    /// у «Анализа» и «Подсказок» есть ещё и горячие клавиши.
    /// </summary>
    private static void SetChecked(MenuItem item, bool on)
    {
        item.Tag = on;
        item.Icon = on ? new TextBlock { Text = "✓", HorizontalAlignment = HorizontalAlignment.Center } : null;
    }

    private static bool IsChecked(MenuItem item) => item.Tag is true;

    private Menu BuildMenu()
    {
        var file = new MenuItem { Header = "Партия" };
        file.Items.Add(Item("Новая партия", () => Fire(NewGameAsync), Command(Key.N)));
        file.Items.Add(Item("Новая партия из позиции (FEN)…", () => Fire(NewGameFromFenAsync)));
        file.Items.Add(Item("Редактор позиции…", () => Fire(BeginPositionEditAsync), Command(Key.E)));
        file.Items.Add(new Separator());
        file.Items.Add(Item("Открыть PGN…", () => Fire(OpenPgnAsync), Command(Key.O)));
        file.Items.Add(Item("Сохранить PGN…", () => Fire(SavePgnAsync), Command(Key.S)));
        file.Items.Add(new Separator());
        file.Items.Add(Item("Обрезать партию после текущего хода", () =>
        {
            if (_game.TruncateAfterCurrent()) RefreshAll();
        }));
        file.Items.Add(new Separator());
        file.Items.Add(Item("Вставить PGN из буфера", () => Fire(PastePgnAsync)));
        file.Items.Add(Item("Копировать PGN в буфер", () => Fire(CopyPgnAsync)));
        file.Items.Add(Item("Копировать FEN", () => Fire(CopyFenAsync), Command(Key.C)));
        file.Items.Add(Item("Вставить FEN из буфера", () => Fire(PasteFenAsync), Command(Key.V)));
        file.Items.Add(new Separator());
        file.Items.Add(Item("Выход", Close));

        var view = new MenuItem { Header = "Вид" };
        var flipItem = Item("Перевернуть доску", ToggleFlip, new KeyGesture(Key.F));

        MenuItem coordsItem = null!;
        coordsItem = Item("Показывать координаты", () =>
        {
            _settings.ShowCoordinates = !_settings.ShowCoordinates;
            SetChecked(coordsItem, _settings.ShowCoordinates);
            _board.ShowCoordinates = _settings.ShowCoordinates;
            _board.InvalidateVisual();
            _settings.Save();
        });
        SetChecked(coordsItem, _settings.ShowCoordinates);

        MenuItem hintsItem = null!;
        hintsItem = Item("Подсвечивать возможные ходы", () =>
        {
            _settings.ShowLegalMoveHints = !_settings.ShowLegalMoveHints;
            SetChecked(hintsItem, _settings.ShowLegalMoveHints);
            _board.ShowLegalMoveHints = _settings.ShowLegalMoveHints;
            _board.InvalidateVisual();
            _settings.Save();
        });
        SetChecked(hintsItem, _settings.ShowLegalMoveHints);

        _arrowMenuItem = Item("Показывать стрелки лучших ходов", () =>
        {
            _settings.ShowBestMoveArrow = !_settings.ShowBestMoveArrow;
            SetChecked(_arrowMenuItem, _settings.ShowBestMoveArrow);
            if (!_settings.ShowBestMoveArrow) _board.ClearArrows();
            else UpdateArrows();
            _settings.Save();
        });
        SetChecked(_arrowMenuItem, _settings.ShowBestMoveArrow);

        // Этот пункт стоит отдельно от прочих настроек вида: он гасит не только показ, но и сам
        // анализ, поэтому ведёт себя как «Анализ включён» — галочку выставляет ApplyEngineHints,
        // иначе горячая клавиша и меню разошлись бы в показаниях.
        _engineHintsMenuItem = Item("Подсказки движка", ToggleEngineHints, new KeyGesture(Key.H));
        SetChecked(_engineHintsMenuItem, _settings.ShowEngineHints);

        view.Items.Add(flipItem);
        view.Items.Add(coordsItem);
        view.Items.Add(hintsItem);
        view.Items.Add(_arrowMenuItem);
        view.Items.Add(new Separator());
        view.Items.Add(_engineHintsMenuItem);

        var engineMenu = new MenuItem { Header = "Движок" };
        _analysisMenuItem = Item("Анализ включён", ToggleAnalysis, new KeyGesture(Key.Space));
        SetChecked(_analysisMenuItem, _settings.AutoAnalyze);
        engineMenu.Items.Add(_analysisMenuItem);
        engineMenu.Items.Add(Item("Разобрать всю партию…", () => Fire(AnalyzeWholeGameAsync)));
        engineMenu.Items.Add(new Separator());
        engineMenu.Items.Add(Item("Настройки движка…", () => Fire(ShowEngineSettingsAsync)));
        engineMenu.Items.Add(Item("Перезапустить движок", () => Fire(RestartEngineAsync)));
        engineMenu.Items.Add(new Separator());
        engineMenu.Items.Add(Item("Журнал UCI…", ShowUciLog));

        var help = new MenuItem { Header = "Справка" };
        help.Items.Add(Item("Горячие клавиши и возможности", () => Fire(ShowHelpAsync)));
        help.Items.Add(Item("О программе", () => Fire(() => _dialogs.ShowMessageAsync("О программе",
            "Chess Emulator\nИнтерактивная доска для разбора партий с движком Stockfish.\n\n" +
            "Avalonia, .NET 11. Работает в Windows, Linux и macOS."))));

        _fileMenu = file;
        _engineMenu = engineMenu;

        var menu = new Menu { Background = Look.Bar };
        menu.Items.Add(file);
        menu.Items.Add(view);
        menu.Items.Add(engineMenu);
        menu.Items.Add(help);
        return menu;
    }

    private Control BuildToolBar()
    {
        _analysisButton = new ToggleButton
        {
            Content = "Анализ",
            IsChecked = _settings.AutoAnalyze,
            Padding = new Thickness(10, 3),
            MinHeight = 26,
            Margin = new Thickness(0, 2, 6, 2),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(_analysisButton, "Включить/выключить постоянный анализ (пробел)");
        _analysisButton.Click += (_, _) => ToggleAnalysis();

        _editButton = Look.Button("Редактор позиции", () => Fire(async () =>
        {
            if (_editing) await EndPositionEditAsync(apply: false, fen: null);
            else await BeginPositionEditAsync();
        }), $"Расставить фигуры мышью ({(OperatingSystem.IsMacOS() ? "Cmd" : "Ctrl")}+E)");

        _toolBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(8, 2),
            Children =
            {
                Look.Button("Новая", () => Fire(NewGameAsync)),
                Look.Button("Открыть PGN", () => Fire(OpenPgnAsync)),
                Look.Button("Сохранить PGN", () => Fire(SavePgnAsync)),
                _editButton,
                ToolBarGap(),
                _analysisButton,
                Look.Button("Разобрать партию", () => Fire(AnalyzeWholeGameAsync)),
                ToolBarGap(),
                Look.Button("Движок…", () => Fire(ShowEngineSettingsAsync))
            }
        };
        return new Border { Background = Look.Bar, Child = _toolBar };
    }

    private static Control ToolBarGap() => new Border
    {
        Width = 1,
        Background = Look.Dim,
        Margin = new Thickness(4, 6, 10, 6)
    };

    private Control BuildStatusBar()
    {
        _engineStatus.Text = "Движок: не запущен";
        _searchStatus.Text = string.Empty;
        // Отдельная ячейка: строку поиска анализ переписывает на каждой строчке info,
        // и сообщение о ходе соперника исчезало бы через долю секунды после появления.
        _opponentStatus.Text = string.Empty;
        _opponentStatus.Foreground = Look.Brush(Color.FromRgb(220, 200, 140));
        _resultStatus.Text = "Партия идёт";
        _progress.IsVisible = false;
        _progress.Width = 160;
        _progress.MinWidth = 160;
        _progress.VerticalAlignment = VerticalAlignment.Center;

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto") };
        Control[] cells = [_engineStatus, _searchStatus, _opponentStatus, _progress, _resultStatus];
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }
        return new Border { Background = Look.Bar, Child = grid };
    }

    private void WireEvents()
    {
        _board.MoveMade += (_, e) => ApplyUserMove(e.Move);
        _board.PromotionPicker = color => _dialogs.PickPromotionAsync(color);

        _board.ResultBannerDismissed += (_, _) => _bannerDismissedFor = _game.Current;

        _board.EditSquareClicked += (_, e) => _editorPanel.HandleSquareClick(e.Square, e.Button);
        _board.EditPieceDragged += (_, e) => _editorPanel.HandlePieceDrag(e.From, e.To);

        _editorPanel.PositionChanged += (_, _) => SyncEditorToBoard();
        _editorPanel.Applied += (_, e) => Fire(() => EndPositionEditAsync(apply: true, fen: e.Fen));
        _editorPanel.Cancelled += (_, _) => Fire(() => EndPositionEditAsync(apply: false, fen: null));

        _moveList.NodeSelected += (_, node) =>
        {
            _game.GoTo(node);
            RefreshAll();
        };

        _playModeBox.SelectionChanged += (_, _) => Fire(MaybeLetEngineMoveAsync);

        // Движку тут не уходит ничего: постоянные параметры всегда полной силы, ослабление
        // собирается заново перед каждым ходом соперника. Поэтому смена уровня не способна
        // ни прервать анализ, ни сломать ход, который сейчас считается.
        _difficultyBox.SelectionChanged += (_, _) =>
        {
            var index = Math.Clamp(_difficultyBox.SelectedIndex, 0, Difficulty.All.Count - 1);
            var level = Difficulty.All[index].Level;
            if (level == _settings.Difficulty) return;

            _settings.Difficulty = level;
            _settings.Save();

            var profile = CurrentDifficulty();
            _difficultyHint.Text = profile.Hint;
            _searchStatus.Text = $"Сложность соперника: {profile.Title} — {profile.Hint}.";
        };

        // На спуске, раньше самих контролов: иначе кнопка с фокусом съела бы пробел,
        // а список вариантов — стрелки.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);

        Closing += (_, _) =>
        {
            _gameAnalysisCts?.Cancel();
            _settings.BoardFlipped = _board.Flipped;
            _settings.Save();
            _engine.Dispose();
        };
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        // Раскрытое меню листают те же стрелки.
        if (e.Source is MenuItem) return;
        if (HandleKey(e.Key, e.KeyModifiers, typing: e.Source is TextBox)) e.Handled = true;
    }

    /// <summary>
    /// Горячие клавиши окна. Возвращает true, если клавиша обработана. Пока человек печатает
    /// в поле комментария или FEN, клавиши без Ctrl принадлежат полю.
    /// </summary>
    private bool HandleKey(Key key, KeyModifiers modifiers, bool typing)
    {
        if (_editing)
        {
            // В редакторе работают только выход по Esc и переворот доски.
            if (modifiers != KeyModifiers.None) return false;
            if (key == Key.Escape)
            {
                Fire(() => EndPositionEditAsync(apply: false, fen: null));
                return true;
            }
            if (key == Key.F && !typing)
            {
                ToggleFlip();
                return true;
            }
            return false;
        }

        if (modifiers == CommandKey)
        {
            switch (key)
            {
                case Key.N:
                    Fire(NewGameAsync);
                    return true;
                case Key.E:
                    Fire(BeginPositionEditAsync);
                    return true;
                case Key.O:
                    Fire(OpenPgnAsync);
                    return true;
                case Key.S:
                    Fire(SavePgnAsync);
                    return true;
                // В поле ввода Ctrl+C и Ctrl+V работают с его текстом, а не с позицией.
                case Key.C when !typing:
                    Fire(CopyFenAsync);
                    return true;
                case Key.V when !typing:
                    Fire(PasteFenAsync);
                    return true;
            }
            return false;
        }

        if (modifiers != KeyModifiers.None || typing) return false;

        switch (key)
        {
            case Key.Left:
                _game.GoBack();
                RefreshAll();
                return true;
            case Key.Right:
                _game.GoForward();
                RefreshAll();
                return true;
            case Key.Home:
                _game.GoToStart();
                RefreshAll();
                return true;
            case Key.End:
                _game.GoToEnd();
                RefreshAll();
                return true;
            case Key.Delete:
                DeleteCurrentMove();
                return true;
            case Key.F:
                ToggleFlip();
                return true;
            case Key.Space:
                ToggleAnalysis();
                return true;
            case Key.H:
                ToggleEngineHints();
                return true;
        }
        return false;
    }

    // ------------------------------------------------------- Работа с партией

    private void ApplyUserMove(Move move)
    {
        if (_editing) return;
        // Доска в это время заблокирована, но сюда ведёт и двойной щелчок по строке анализа:
        // ход человека встал бы в позицию, для которой движок уже ищет свой.
        if (_engineBusyWithMove || _gameAnalysisCts != null) return;
        _game.AddMove(move);

        // Если движок сейчас ответит, бесконечный анализ запускать незачем: его пришлось бы
        // тут же гасить ради поиска хода — лишний круг stop/go на каждом ходу.
        var engineAnswers = EngineShouldMove();
        RefreshAll(startAnalysis: !engineAnswers);
        if (engineAnswers) Fire(MaybeLetEngineMoveAsync);
    }

    /// <summary>
    /// Единственный путь смены партии. Движок переводится в новую партию командой ucinewgame,
    /// а её нельзя посылать во время поиска: настоящий Stockfish на этом зависает навсегда.
    /// Поэтому идём через NewGameAsync, который сначала гасит анализ и дожидается bestmove.
    /// </summary>
    private async Task StartNewGameAsync(Game game)
    {
        _game = game;
        _moveList.Game = _game;
        _bannerDismissedFor = null;
        RefreshAll(startAnalysis: false);
        await ResetEngineForNewGameAsync();
        if (!EngineShouldMove()) await RefreshAnalysisAsync();
        await MaybeLetEngineMoveAsync();
    }

    private async Task ResetEngineForNewGameAsync()
    {
        var engine = _engine;
        if (!engine.IsRunning) return;
        _analysisGeneration++;
        try
        {
            await engine.NewGameAsync();
        }
        catch (EngineUnresponsiveException ex)
        {
            await HandleEngineWedgedAsync(engine, ex.Message);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or OperationCanceledException)
        {
            _searchStatus.Text = "Движок недоступен: " + ex.Message;
        }
    }

    private Task NewGameAsync() => StartNewGameAsync(new Game());

    private async Task NewGameFromFenAsync()
    {
        var fen = await _dialogs.PromptAsync("Новая партия из позиции", "Введите позицию в формате FEN:",
            ChessPosition.StartFen);
        if (string.IsNullOrWhiteSpace(fen)) return;
        await LoadFenAsync(fen);
    }

    private async Task LoadFenAsync(string fen)
    {
        if (string.IsNullOrWhiteSpace(fen)) return;
        Game game;
        try
        {
            var position = ChessPosition.FromFen(fen.Trim());
            game = new Game(position.ToFen());
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync("Ошибка", "Не удалось разобрать FEN: " + ex.Message);
            return;
        }

        await StartNewGameAsync(game);
    }

    private void DeleteCurrentMove()
    {
        if (_game.Current.IsRoot) return;
        _game.DeleteCurrent();
        RefreshAll();
    }

    private void ToggleFlip()
    {
        _board.Flipped = !_board.Flipped;
        _settings.BoardFlipped = _board.Flipped;
        _settings.Save();
    }

    private static readonly FileFilter PgnFiles = new("Партии PGN", "*.pgn");

    private async Task OpenPgnAsync()
    {
        var path = await _dialogs.PickOpenFileAsync("Открыть партию", [PgnFiles, FileFilter.All],
            _settings.LastPgnDirectory);
        if (path == null) return;
        if (await ReadPgnFileAsync(path) is { } game) await StartNewGameAsync(game);
    }

    /// <summary>Читает партию из файла. Возвращает null, если пользователь отказался или файл не подошёл.</summary>
    private async Task<Game?> ReadPgnFileAsync(string path)
    {
        try
        {
            var text = await File.ReadAllTextAsync(path, Encoding.UTF8);
            var games = Pgn.ReadAll(text, 200);
            if (games.Count == 0)
            {
                await _dialogs.ShowMessageAsync("Открытие PGN", "В файле не найдено партий.");
                return null;
            }

            var game = games.Count == 1 ? games[0] : await ChooseGameAsync(games);
            if (game == null) return null;
            // Открытую партию показываем на последнем ходе, а не в начальной расстановке.
            game.GoToEnd();

            _settings.LastPgnDirectory = Path.GetDirectoryName(path);
            _settings.Save();
            return game;
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync("Ошибка", "Не удалось прочитать файл: " + ex.Message);
            return null;
        }
    }

    private async Task<Game?> ChooseGameAsync(List<Game> games)
    {
        var titles = games
            .Select(g => $"{Header(g, "White")} — {Header(g, "Black")}  " +
                         $"({Header(g, "Result")}, {Header(g, "Date")}, {Header(g, "Event")})")
            .ToList();
        var index = await _dialogs.ChooseAsync("Выберите партию", titles, "Открыть");
        return index is { } i && i >= 0 && i < games.Count ? games[i] : null;

        static string Header(Game g, string key) => g.Headers.GetValueOrDefault(key, "?");
    }

    private async Task SavePgnAsync()
    {
        var path = await _dialogs.PickSaveFileAsync("Сохранить партию", [PgnFiles], BuildFileName(),
            _settings.LastPgnDirectory);
        if (path == null) return;

        try
        {
            await File.WriteAllTextAsync(path, Pgn.Write(_game), new UTF8Encoding(false));
            _settings.LastPgnDirectory = Path.GetDirectoryName(path);
            _settings.Save();
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync("Ошибка", "Не удалось сохранить файл: " + ex.Message);
        }
    }

    private string BuildFileName()
    {
        var white = PlayerName("White");
        var black = PlayerName("Black");
        var name = white == null && black == null
            ? $"Партия-{DateTime.Now:yyyyMMdd-HHmm}.pgn"
            : $"{white ?? "Белые"}-{black ?? "Чёрные"}-{DateTime.Now:yyyyMMdd}.pgn";
        // Набор запретных знаков у каждой ОС свой; имя должно годиться для любой — файл
        // партии переносят между машинами.
        foreach (var c in Path.GetInvalidFileNameChars().Concat("\\/:*?\"<>|")) name = name.Replace(c, '_');
        return name;

        // «?» в PGN означает «имя неизвестно» — в имя файла его не пускаем.
        string? PlayerName(string key) =>
            _game.Headers.GetValueOrDefault(key)?.Trim() is { Length: > 0 } value && value != "?" ? value : null;
    }

    private async Task CopyPgnAsync()
    {
        await _dialogs.SetClipboardTextAsync(Pgn.Write(_game));
        _searchStatus.Text = "PGN скопирован в буфер обмена.";
    }

    private async Task PastePgnAsync()
    {
        var text = await _dialogs.GetClipboardTextAsync();
        if (string.IsNullOrWhiteSpace(text)) return;
        Game game;
        try
        {
            game = Pgn.Read(text);
            game.GoToEnd();
        }
        catch (Exception ex)
        {
            await _dialogs.ShowMessageAsync("Ошибка", "Не удалось разобрать PGN: " + ex.Message);
            return;
        }

        await StartNewGameAsync(game);
    }

    private async Task CopyFenAsync()
    {
        await _dialogs.SetClipboardTextAsync(_game.CurrentPosition.ToFen());
        _searchStatus.Text = "FEN скопирован в буфер обмена.";
    }

    private async Task PasteFenAsync() => await LoadFenAsync(await _dialogs.GetClipboardTextAsync() ?? string.Empty);

    private void OnCommentChanged()
    {
        if (_suppressCommentEvents || _editing || _game.Current.IsRoot) return;
        var text = _commentBox.Text;
        _game.Current.Comment = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        _moveList.Reload();
    }

    // ----------------------------------------------------- Редактор позиции

    /// <summary>Включает свободную расстановку фигур на главной доске.</summary>
    private async Task BeginPositionEditAsync()
    {
        if (_editing) return;

        if (_gameAnalysisCts != null)
        {
            await _dialogs.ShowMessageAsync("Редактор позиции",
                "Идёт разбор партии. Дождитесь его окончания или прервите разбор.");
            return;
        }
        if (_engineBusyWithMove)
        {
            await _dialogs.ShowMessageAsync("Редактор позиции", "Движок сейчас обдумывает ход.");
            return;
        }

        // Флаг ставим до ожидания: запоздавшие ответы движка не должны трогать доску.
        _editing = true;
        _analysisGeneration++;
        if (_engine.IsRunning) await _engine.StopSearchAsync();

        _editorPanel.LoadFrom(_game.CurrentPosition);

        _board.Mode = BoardMode.Edit;
        _board.LastMove = Move.None;
        _lines.Clear();
        _linesView.Items.Clear();
        _board.ClearArrows();
        _opponentStatus.Text = string.Empty;
        _adviceBox.Text = "Редактор позиции: анализ приостановлен.";
        _evalBar.Clear();
        UpdateEngineControlsEnabled();

        // Редактору нужно больше высоты, чем панели движка: раздвигаем верхнюю часть,
        // а при выходе возвращаем как было.
        var rows = _rightGrid.RowDefinitions;
        _savedRows = (rows[0].Height, rows[2].Height);
        var total = _rightGrid.Bounds.Height;
        if (total > 0 && rows[0].ActualHeight < EditorMinHeight)
        {
            var height = Math.Min(EditorMinHeight, Math.Max(rows[0].MinHeight, total - 6 - rows[2].MinHeight));
            rows[0].Height = new GridLength(height, GridUnitType.Pixel);
            rows[2].Height = new GridLength(1, GridUnitType.Star);
        }

        _enginePanel.IsVisible = false;
        _editorHost.IsVisible = true;
        _editButton.Content = "Выйти из редактора";
        SetPlayControlsEnabled(false);

        _resultStatus.Text = "Редактор позиции";
        _resultStatus.Foreground = Look.Text;
        _searchStatus.Text = "Выберите фигуру в палитре и щёлкайте по доске. Правая кнопка мыши убирает фигуру.";
        SyncEditorToBoard();
    }

    /// <summary>Выходит из редактора: либо начинает партию с расставленной позиции, либо отменяет правки.</summary>
    private async Task EndPositionEditAsync(bool apply, string? fen)
    {
        if (!_editing || _confirmingEdit) return;

        if (apply && fen != null && _game.MainLine().Count > 0)
        {
            // Пока вопрос на экране, второй выход из редактора (Esc, кнопка) не начинаем.
            _confirmingEdit = true;
            bool confirmed;
            try
            {
                confirmed = await _dialogs.ConfirmAsync("Редактор позиции",
                    "Будет создана новая партия с этой позиции, а ходы текущей партии потеряются.\n\nПродолжить?");
            }
            finally
            {
                _confirmingEdit = false;
            }
            if (!confirmed || !_editing) return;
        }

        _editing = false;
        _board.Mode = BoardMode.Play;
        _editorHost.IsVisible = false;
        _enginePanel.IsVisible = true;
        _editButton.Content = "Редактор позиции";
        SetPlayControlsEnabled(true);

        // SetPlayControlsEnabled включает панель инструментов целиком, в том числе кнопку
        // «Анализ», — возвращаем ей состояние, которое диктуют подсказки.
        ApplyEngineHints();

        if (_savedRows is { } saved)
        {
            _rightGrid.RowDefinitions[0].Height = saved.Top;
            _rightGrid.RowDefinitions[2].Height = saved.Bottom;
            _savedRows = null;
        }

        if (apply && fen != null) await LoadFenAsync(fen);
        else RefreshAll();
    }

    /// <summary>Показывает редактируемую расстановку на доске и в поле FEN.</summary>
    private void SyncEditorToBoard()
    {
        if (!_editing) return;
        _board.EditBrush = _editorPanel.Brush;
        _board.Position = _editorPanel.Builder.ToPosition();
        _fenBox.Text = _editorPanel.Builder.ToFen();
    }

    /// <summary>Отключает всё, что относится к игре и движку, пока идёт расстановка.</summary>
    private void SetPlayControlsEnabled(bool enabled)
    {
        _moveList.IsEnabled = enabled;
        _navPanel.IsEnabled = enabled;
        _commentBox.IsEnabled = enabled && !_game.Current.IsRoot;
        _playModeBox.IsEnabled = enabled;
        _difficultyBox.IsEnabled = enabled;

        // Пункты меню отключаем целиком: их горячие клавиши иначе сработают прямо из-под
        // редактора и подменят партию.
        _fileMenu.IsEnabled = enabled;
        _engineMenu.IsEnabled = enabled;

        foreach (var item in _toolBar.Children)
        {
            if (!ReferenceEquals(item, _editButton)) item.IsEnabled = enabled;
        }
    }

    // -------------------------------------------------------- Обновление UI

    private void RefreshAll(bool startAnalysis = true)
    {
        // В режиме редактора доской управляет панель расстановки, а не текущая партия.
        if (_editing) return;

        var node = _game.Current;
        var position = node.Position;

        _board.Position = position;
        _board.LastMove = node.IsRoot ? Move.None : node.Move;
        _board.InteractionEnabled = !_engineBusyWithMove && position.LegalMoves.Count > 0;

        _fenBox.Text = position.ToFen();

        _suppressCommentEvents = true;
        _commentBox.Text = node.Comment ?? string.Empty;
        _commentBox.IsEnabled = !node.IsRoot;
        _suppressCommentEvents = false;

        _moveList.Reload();
        _moveList.ScrollToCurrent();

        UpdateResultStatus();
        UpdateStaticEvaluation();

        ResetEngineOutput();
        UpdateEngineControlsEnabled();

        if (startAnalysis) Fire(RefreshAnalysisAsync);
    }

    /// <summary>
    /// Сбрасывает всё, что показывает движок. Без этого на экране оставался текст разбора
    /// предыдущей позиции — он выглядит как ответ на текущую и сбивает с толку.
    /// </summary>
    private void ResetEngineOutput()
    {
        // Всё, что ещё придёт от прежнего поиска, относится к прежней позиции.
        _analysisSearchId = 0;
        _lines.Clear();
        _linesView.Items.Clear();
        _board.ClearArrows();

        // Сообщение о ходе соперника относится к предыдущей позиции: при переходе на другой
        // ход оно перестаёт быть правдой. Ход соперника выставит его заново уже после RefreshAll.
        _opponentStatus.Text = string.Empty;
        _statusNotice = null;

        // Проверяем раньше запущенности движка: панель пуста по воле пользователя, а состояние
        // движка и так видно в строке внизу.
        if (!_settings.ShowEngineHints)
        {
            _adviceBox.Text = HintsOffText;
            return;
        }

        if (!_engine.IsRunning)
        {
            _adviceBox.Text = "Движок не запущен.";
            return;
        }

        if (EngineLimit != null)
        {
            _adviceBox.Text = EngineLimitText;
            return;
        }

        _adviceBox.Text = _settings.AutoAnalyze
            ? "Анализ…"
            : "Анализ выключен (пробел включает).";
    }

    /// <summary>Кнопки движка доступны, только когда он свободен.</summary>
    private void UpdateEngineControlsEnabled()
    {
        var free = _engine.IsRunning && !_engineBusyWithMove && _gameAnalysisCts == null && !_editing
                   && EngineLimit == null;
        _hintButton.IsEnabled = free;
        _playBestButton.IsEnabled = free;
    }

    private void UpdateResultStatus()
    {
        var node = _game.Current;
        var (state, reason) = _game.EvaluateState(node);

        _resultStatus.Text = GameResultText.StatusLine(state, reason, node.Position);
        _resultStatus.Foreground = Look.Brush(GameResultStyle.StatusColor(state));

        UpdateResultBanner(node, state, reason);
    }

    /// <summary>
    /// Показывает или снимает плашку с результатом. Закрытую вручную плашку не возвращаем,
    /// пока не уйдём с этого хода.
    /// </summary>
    private void UpdateResultBanner(MoveNode node, GameResultState state, GameEndReason reason)
    {
        // Уходя с хода, забываем о закрытии: вернулись в конец партии — плашка снова на месте.
        if (!ReferenceEquals(node, _bannerDismissedFor)) _bannerDismissedFor = null;

        if (!GameResultText.ShouldShowBanner(state, node) || _bannerDismissedFor != null)
        {
            _board.ClearResultBanner();
            return;
        }

        _board.ShowResultBanner(
            GameResultText.Headline(state, reason),
            GameResultText.Score(state),
            GameResultStyle.BannerStyle(state));
    }

    /// <summary>Пока движок не дал оценку, показываем материальный баланс.</summary>
    private void UpdateStaticEvaluation()
    {
        var node = _game.Current;
        if (node.EvalCp.HasValue || node.MateIn.HasValue)
        {
            _evalBar.SetEvaluation(node.EvalCp, node.MateIn);
            return;
        }
        // Пока движок не оценил новую позицию, показываем материал: иначе на шкале осталась бы
        // оценка предыдущей позиции.
        _evalBar.SetEvaluation(_game.CurrentPosition.MaterialBalance() * 100, null);
    }

    // ------------------------------------------------------------- Движок

    private async Task AutoStartEngineAsync()
    {
        var path = _settings.EnginePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) path = EngineLocator.FindFirst();

        if (string.IsNullOrWhiteSpace(path))
        {
            _engineStatus.Text = "Движок: не найден";
            _adviceBox.Text =
                "Stockfish не найден.\n\n" +
                "Скачайте движок с stockfishchess.org/download (в Linux и macOS его можно поставить " +
                "пакетным менеджером) и укажите путь: меню «Движок» → «Настройки движка…».\n" +
                "Можно также положить исполняемый файл Stockfish в папку engine рядом с программой — " +
                "он подхватится сам.";
            return;
        }

        await StartEngineAsync(path);
    }

    private async Task StartEngineAsync(string path)
    {
        // Запусков может быть несколько внахлёст (кнопка, настройки, авто-перезапуск):
        // выигрывает последний, остальные молча выходят после ближайшего await.
        var startGeneration = ++_engineStartGeneration;
        var engine = new UciEngine();
        bool Superseded() => startGeneration != _engineStartGeneration;

        try
        {
            _engineStatus.Text = "Движок: запуск…";
            _uciLog.Add("* запуск движка: " + path);
            _engine.Dispose();
            _engine = engine;
            engine.LogReceived += _uciLog.Append;
            engine.InfoReceived += OnEngineInfo;
            // События прежнего движка, вставшие в очередь до его закрытия, к текущему не относятся.
            engine.Exited += (sender, _) =>
            {
                if (!ReferenceEquals(sender, _engine)) return;
                _engineStatus.Text = "Движок: завершился";
                UpdateEngineControlsEnabled();
            };
            engine.Unresponsive += (sender, reason) =>
            {
                if (sender is UciEngine source) Fire(() => HandleEngineWedgedAsync(source, reason));
            };

            await engine.StartAsync(path);
            if (Superseded()) return;
            await ApplyEngineOptionsAsync(engine);
            if (Superseded()) return;
            await engine.NewGameAsync();
            if (Superseded()) return;

            _settings.EnginePath = path;
            _settings.Save();

            _engineStatus.Text = $"Движок: {engine.Name}";
            // Имя движка уже видно в строке состояния, поэтому при выключенных подсказках
            // панель объясняет, почему она пуста, а не повторяет его.
            _adviceBox.Text = _settings.ShowEngineHints ? $"{engine.Name} готов к работе." : HintsOffText;
            UpdateEngineControlsEnabled();

            // Движок могли поднять как раз в его очередь ходить — например, перезапуском после
            // зависания посреди хода соперника. Без этого партия так и стояла бы.
            if (EngineShouldMove()) await MaybeLetEngineMoveAsync();
            else await RefreshAnalysisAsync();
        }
        catch (Exception ex)
        {
            if (Superseded()) return;
            _engineStatus.Text = "Движок: ошибка запуска";
            _adviceBox.Text = "Не удалось запустить движок: " + ex.Message;
            UpdateEngineControlsEnabled();
        }
    }

    /// <summary>
    /// Передаёт движку постоянные настройки. Неподдерживаемые параметры обёртка пропускает сама.
    /// Сила тут всегда полная: ослабление живёт ровно один ход соперника, чтобы шкала оценки,
    /// стрелки, подсказки и разбор партии не врали вслед за выбранным уровнем.
    /// </summary>
    private async Task ApplyEngineOptionsAsync(UciEngine engine)
    {
        List<KeyValuePair<string, string>> options =
        [
            new("Threads", _settings.Threads.ToString()),
            new("Hash", _settings.HashMb.ToString()),
            .. Difficulty.FullStrengthOptions(_settings.MultiPv)
        ];

        await engine.ApplyOptionsAsync(options);
    }

    /// <summary>Сложность соперника с подставленными ручными настройками диалога.</summary>
    private DifficultyProfile CurrentDifficulty() => Difficulty.Resolve(
        _settings.Difficulty,
        new DifficultyDefaults(_settings.SkillLevel, _settings.LimitStrength,
            _settings.EloRating, _settings.EngineMoveTimeMs));

    /// <summary>
    /// Возврат к полной силе после хода соперника. Threads и Hash сюда не входят: у обоих
    /// в Stockfish есть обработчик изменения — хеш пересоздаёт и чистит таблицу перестановок,
    /// потоки пересоздают пул. Дважды на каждый ход это заметная просадка.
    /// </summary>
    private async Task RestoreFullStrengthAsync(UciEngine engine)
    {
        try
        {
            await engine.ApplyOptionsAsync(Difficulty.FullStrengthOptions(_settings.MultiPv));
        }
        catch (Exception ex) when (ex is EngineUnresponsiveException or InvalidOperationException
                                       or TimeoutException or OperationCanceledException)
        {
            // Движок уже снят или закрыт: полную силу вернёт перезапуск, он выставляет
            // параметры заново. Бросать отсюда нельзя — мы внутри finally и затёрли бы
            // настоящую причину сбоя.
        }
    }

    /// <summary>
    /// Ход соперника ищется ослабленным движком, но ослабление живёт ровно один поиск:
    /// полная сила возвращается до того, как ход попадёт на доску и запустится анализ.
    /// </summary>
    private async Task<SearchResult> SearchOpponentMoveAsync(UciEngine engine, DifficultyProfile profile,
        string fen, IReadOnlyList<string> moves)
    {
        // Движок и позиция приходят параметрами: за время ожиданий поле _engine могут подменить
        // перезапуском, а партию — навигацией. Силу возвращаем тому движку, который ослабили.
        var weakened = false;
        try
        {
            if (!profile.IsFullStrength)
            {
                // ApplyOptionsAsync сам гасит текущий поиск и дожидается bestmove:
                // setoption во время поиска настоящий Stockfish не переживает.
                await engine.ApplyOptionsAsync(
                    Difficulty.OpponentOptions(profile, engine.FindOption("UCI_Elo")));
                weakened = true;
            }

            var limits = new SearchLimits
            {
                // Время ставим всегда, даже когда ограничение задаёт глубина: без него
                // у поиска не будет жёсткого срока и его сторожит только молчание движка.
                MoveTimeMs = profile.MoveTimeMs,
                Depth = profile.DepthLimit > 0 ? profile.DepthLimit : null
            };
            return await engine.GoAsync(fen, moves, limits);
        }
        finally
        {
            if (weakened) await RestoreFullStrengthAsync(engine);
        }
    }

    /// <summary>
    /// Движок перестал отвечать: процесс уже снят обёрткой, поднимаем его заново.
    /// Повторный отказ в течение полуминуты не перезапускаем — иначе получится карусель.
    /// </summary>
    private async Task HandleEngineWedgedAsync(UciEngine engine, string reason)
    {
        // О зависании узнают двое: событие Unresponsive и операция, которая упала. Перезапуск
        // нужен один — второй, пришедший после подмены движка, счёл бы отказ повторным.
        if (_restartingEngine || !ReferenceEquals(engine, _engine)) return;

        _uciLog.Add("* движок не отвечает: " + reason);
        SaveHangReport(reason);

        _engineStatus.Text = "Движок: не отвечает";
        // Ход, который ждал этот движок, уже не придёт: отбираем у него флаг занятости.
        _engineMoveSeq++;
        _engineBusyWithMove = false;
        UpdateEngineControlsEnabled();
        _board.InteractionEnabled = !_editing && _game.CurrentPosition.LegalMoves.Count > 0;

        var path = _settings.EnginePath;
        if (string.IsNullOrWhiteSpace(path))
        {
            _searchStatus.Text = "Движок не отвечает: " + reason;
            return;
        }

        if (DateTime.UtcNow - _lastEngineRestartUtc < TimeSpan.FromSeconds(30))
        {
            _searchStatus.Text = "Движок не отвечает: " + reason;
            _adviceBox.Text =
                "Движок повторно перестал отвечать (" + reason + ").\n\n" +
                "Проверьте путь и настройки: меню «Движок» → «Настройки движка…», " +
                "затем «Перезапустить движок».";
            return;
        }

        _restartingEngine = true;
        _lastEngineRestartUtc = DateTime.UtcNow;
        _searchStatus.Text = "Движок не отвечает — перезапуск…";
        try
        {
            await StartEngineAsync(path);
        }
        catch (Exception ex)
        {
            _searchStatus.Text = "Не удалось перезапустить движок: " + ex.Message;
        }
        finally
        {
            _restartingEngine = false;
        }
    }

    private void ShowUciLog()
    {
        if (_uciLogWindow != null)
        {
            _uciLogWindow.Activate();
            return;
        }

        _uciLogWindow = new UciLogWindow(_uciLog);
        _uciLogWindow.Closed += (_, _) => _uciLogWindow = null;
        _uciLogWindow.Show(this);
    }

    /// <summary>Сохраняет хвост журнала рядом с настройками — чтобы сбой можно было разобрать потом.</summary>
    private void SaveHangReport(string reason)
    {
        try
        {
            // Именно рядом с файлом настроек, а не по жёсткому пути: тесты уводят настройки
            // во временную папку, и отчёт должен уйти туда же, а не в настоящий профиль.
            var dir = Path.GetDirectoryName(AppSettings.SettingsPath) ?? string.Empty;
            var path = Path.Combine(dir, "uci-hang.log");
            if (dir.Length > 0) Directory.CreateDirectory(dir);

            var report = new StringBuilder();
            report.AppendLine($"{DateTime.Now:u}  движок не отвечает: {reason}");
            foreach (var entry in _uciLog.Tail(200)) report.AppendLine("    " + entry);
            report.AppendLine();
            File.AppendAllText(path, report.ToString(), Encoding.UTF8);
        }
        catch
        {
            // Журнал не критичен: не смогли записать — работаем дальше.
        }
    }

    private async Task RestartEngineAsync()
    {
        if (string.IsNullOrWhiteSpace(_settings.EnginePath))
        {
            await ShowEngineSettingsAsync();
            return;
        }
        await StartEngineAsync(_settings.EnginePath!);
    }

    private async Task ShowEngineSettingsAsync()
    {
        // Новые параметры ушли бы движку между ослаблением и ходом соперника (и он сыграл бы
        // в полную силу) или оборвали бы разбор партии на полуслове.
        if (_engineBusyWithMove || _gameAnalysisCts != null)
        {
            await _dialogs.ShowMessageAsync("Настройки движка", _engineBusyWithMove
                ? "Движок сейчас обдумывает ход. Откройте настройки, когда он походит."
                : "Идёт разбор партии. Дождитесь его окончания или прервите разбор.");
            return;
        }

        var previousPath = _settings.EnginePath;
        if (!await _dialogs.EditEngineSettingsAsync(_settings)) return;

        if (!EngineLocator.PathComparer.Equals(previousPath, _settings.EnginePath) || !_engine.IsRunning)
        {
            if (!string.IsNullOrWhiteSpace(_settings.EnginePath)) await StartEngineAsync(_settings.EnginePath!);
        }
        else
        {
            // ApplyOptionsAsync сам дождётся окончания поиска: setoption во время поиска
            // настоящий Stockfish не переживает.
            var engine = _engine;
            try
            {
                await ApplyEngineOptionsAsync(engine);
            }
            catch (EngineUnresponsiveException ex)
            {
                await HandleEngineWedgedAsync(engine, ex.Message);
                return;
            }
            await RefreshAnalysisAsync();
        }
    }

    /// <summary>
    /// Главный выключатель подсказок: убирает всё, что называет лучший ход, и заодно
    /// останавливает постоянный анализ — прятать результат, продолжая его считать, значит
    /// греть процессор впустую.
    /// </summary>
    private void ToggleEngineHints()
    {
        _settings.ShowEngineHints = !_settings.ShowEngineHints;
        _settings.Save();
        ApplyEngineHints();
        Fire(RefreshAnalysisAsync);
    }

    /// <summary>Приводит интерфейс в соответствие с настройкой подсказок.</summary>
    private void ApplyEngineHints()
    {
        var on = _settings.ShowEngineHints;
        SetChecked(_engineHintsMenuItem, on);

        // Подчинённые переключатели гасим, а не переписываем: их галочки показывают запомненное
        // состояние, к которому вернёмся, когда подсказки включат обратно.
        _arrowMenuItem.IsEnabled = on;
        _analysisMenuItem.IsEnabled = on;
        _analysisButton.IsEnabled = on;
        _analysisButton.IsChecked = _settings.AutoAnalyze;

        // Пустая таблица с шапкой «Оценка · Глубина · Вариант» выглядит как поломка, поэтому
        // без подсказок убираем и шапку.
        _linesHeader.IsVisible = on;

        if (_editing) return;

        // Анализ встал — шкала возвращается к материалу или к сохранённой оценке разбора.
        if (!on) UpdateStaticEvaluation();
        ResetEngineOutput();
    }

    private void ToggleAnalysis()
    {
        // Пункт меню и кнопка сейчас серые, так что сюда попадают только пробелом. Промолчать
        // нельзя: клавиша выглядела бы сломанной.
        if (!_settings.ShowEngineHints)
        {
            _searchStatus.Text = HintsOffText;
            return;
        }

        _settings.AutoAnalyze = !_settings.AutoAnalyze;
        _settings.Save();
        SetChecked(_analysisMenuItem, _settings.AutoAnalyze);
        // Кнопка-переключатель при щелчке меняет своё состояние сама; выставляем явно, чтобы
        // оно совпадало с настройкой и при переключении пробелом или из меню.
        _analysisButton.IsChecked = _settings.AutoAnalyze;
        Fire(RefreshAnalysisAsync);
    }

    /// <summary>Показывает итог действия движка так, чтобы возврат к анализу его не стёр.</summary>
    private void ShowNotice(string text)
    {
        _statusNotice = text;
        _searchStatus.Text = text;
    }

    /// <summary>Строка состояния простаивающего анализа; итог последнего действия важнее неё.</summary>
    private void SetIdleStatus(string text) => _searchStatus.Text = _statusNotice ?? text;

    private async Task RefreshAnalysisAsync()
    {
        var generation = ++_analysisGeneration;
        _analysisSearchId = 0;

        var engine = _engine;
        if (!engine.IsRunning) return;

        // Ход соперника, подсказка и разбор партии — чужие поиски: stop оборвал бы их на полуслове,
        // и соперник ответил бы мгновенным слабым ходом, а разбор записал бы заниженные оценки.
        // Анализ вернётся сам, когда они закончатся.
        if (_engineBusyWithMove || _gameAnalysisCts != null) return;

        await engine.StopSearchAsync();
        if (generation != _analysisGeneration || !ReferenceEquals(engine, _engine)) return;

        if (_editing)
        {
            _searchStatus.Text = "Редактор позиции — анализ приостановлен.";
            return;
        }

        // Пока ждали stop, мог начаться ход движка или разбор: их строку состояния не трогаем.
        if (_engineBusyWithMove || _gameAnalysisCts != null) return;

        if (!_settings.AnalysisRuns)
        {
            SetIdleStatus(string.Empty);
            return;
        }

        if (EngineLimit != null)
        {
            SetIdleStatus("Анализ недоступен: движок не принимает эту позицию.");
            return;
        }

        var position = _game.CurrentPosition;
        if (position.LegalMoves.Count == 0)
        {
            SetIdleStatus("Позиция окончена — анализ не требуется.");
            return;
        }

        var limits = _settings.AnalysisDepthLimit > 0
            ? SearchLimits.ByDepth(_settings.AnalysisDepthLimit)
            : SearchLimits.AsInfinite();

        if (generation != _analysisGeneration) return;

        try
        {
            await engine.GoAsync(_game.StartFen, _game.UciMovesToCurrent(), limits,
                onStarted: id =>
                {
                    // Номер приходит через очередь: к этому времени анализ мог уже смениться.
                    if (generation == _analysisGeneration) _analysisSearchId = id;
                });
        }
        catch (EngineUnresponsiveException)
        {
            // Движок снят обёрткой; перезапуском займётся обработчик Unresponsive.
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or TimeoutException)
        {
            // Поиск прерван сменой позиции или остановкой движка.
        }
    }

    private void OnEngineInfo(object? sender, EngineInfo info)
    {
        if (!ReferenceEquals(sender, _engine)) return;
        // Только строки текущего анализа: запоздавшие строки прошлой позиции часто проходят
        // проверку легальности (та же сторона на ходу) и показали бы чужую оценку.
        if (_analysisSearchId == 0 || info.SearchId != _analysisSearchId) return;
        if (!_settings.ShowEngineHints || _gameAnalysisCts != null || _engineBusyWithMove || _editing) return;
        if (info.Pv.Length == 0) return;

        var position = _game.CurrentPosition;
        var firstMove = Move.FromUci(info.Pv[0]);
        if (!position.TryFindMove(firstMove.From, firstMove.To, firstMove.Promotion, out _)) return;

        _lines[info.MultiPv] = info;
        UpdateLinesView();
        UpdateArrows();

        var whiteToMove = position.SideToMove == PieceColor.White;
        if (_lines.TryGetValue(1, out var best))
        {
            _evalBar.SetEvaluation(best.WhiteCp(whiteToMove), best.WhiteMate(whiteToMove));
            _searchStatus.Text = (_statusNotice is { } notice ? notice + "  •  " : string.Empty) +
                $"глубина {best.Depth}/{best.SelDepth}  •  {FormatNumber(best.Nodes)} узлов  •  " +
                $"{FormatNumber(best.Nps)} узлов/с  •  {best.TimeMs / 1000.0:0.0} с";
            UpdateAdvice(best);
        }
    }

    private static string FormatNumber(long value) => value switch
    {
        >= 1_000_000_000 => $"{value / 1_000_000_000.0:0.0} млрд",
        >= 1_000_000 => $"{value / 1_000_000.0:0.0} млн",
        >= 1_000 => $"{value / 1_000.0:0.0} тыс.",
        _ => value.ToString()
    };

    private void UpdateLinesView()
    {
        var position = _game.CurrentPosition;
        var whiteToMove = position.SideToMove == PieceColor.White;

        // Строки приходят десятками в секунду: выбранную сохраняем, иначе двойной щелчок
        // по варианту попадал бы в уже пересобранный список без выбора.
        var selected = _linesView.SelectedIndex;
        _linesView.Items.Clear();
        foreach (var (key, info) in _lines.OrderBy(p => p.Key))
        {
            _linesView.Items.Add(new EngineLineRow(info.ScoreText(whiteToMove), info.Depth.ToString(),
                PvToSan(position, info.Pv, 14), info, key == 1));
        }
        if (selected >= 0 && selected < _linesView.Items.Count) _linesView.SelectedIndex = selected;
    }

    private void UpdateArrows()
    {
        if (!_settings.ShowBestMoveArrow || _lines.Count == 0)
        {
            _board.ClearArrows();
            return;
        }

        var arrows = (from pair in _lines.OrderByDescending(p => p.Key)
            where pair.Value.Pv.Length != 0
            let move = Move.FromUci(pair.Value.Pv[0])
            where !move.IsNone
            let color = pair.Key == 1
                ? Color.FromArgb(200, 90, 180, 90)
                : Color.FromArgb(110, 90, 140, 200)
            select new BoardArrow(move.From, move.To, color, pair.Key == 1 ? 1 : 0.7)).ToList();
        _board.SetArrows(arrows);
    }

    private void UpdateAdvice(EngineInfo best)
    {
        var position = _game.CurrentPosition;
        var whiteToMove = position.SideToMove == PieceColor.White;
        var sb = new StringBuilder();

        var side = whiteToMove ? "белых" : "чёрных";
        sb.Append($"Ход {side}. Оценка: {best.ScoreText(whiteToMove)} (плюс — перевес белых).").Append('\n');

        if (best.Pv.Length > 0)
        {
            var move = Move.FromUci(best.Pv[0]);
            if (position.TryFindMove(move.From, move.To, move.Promotion, out var legal))
                sb.Append($"Лучший ход: {position.ToSan(legal)}.").Append('\n');
            sb.Append($"Главный вариант: {PvToSan(position, best.Pv, 10)}").Append('\n');
        }

        var node = _game.Current;
        if (node is { IsRoot: false, Parent: { EvalCp: not null } parent, EvalCp: not null })
        {
            var loss = node.IsWhiteMove
                ? parent.EvalCp.Value - node.EvalCp.Value
                : node.EvalCp.Value - parent.EvalCp.Value;
            if (loss > 30)
                sb.Append($"Сделанный ход {node.San} уступает лучшему примерно {Centipawns(loss)}.").Append('\n');
        }

        _adviceBox.Text = sb.ToString();
    }

    private static string PvToSan(ChessPosition start, IReadOnlyList<string> pv, int maxMoves)
    {
        var sb = new StringBuilder();
        var position = start;
        var count = 0;

        foreach (var uci in pv)
        {
            if (count >= maxMoves) break;
            var raw = Move.FromUci(uci);
            if (!position.TryFindMove(raw.From, raw.To, raw.Promotion, out var move)) break;

            if (position.SideToMove == PieceColor.White) sb.Append(position.FullmoveNumber).Append(". ");
            else if (count == 0) sb.Append(position.FullmoveNumber).Append("... ");

            sb.Append(position.ToSan(move)).Append(' ');
            position = position.MakeMove(move);
            count++;
        }

        return sb.ToString().Trim();
    }

    private void OnEngineLineDoubleClick(object? sender, EventArgs e)
    {
        if (_linesView.SelectedItem is not EngineLineRow { Info: var info } || info.Pv.Length == 0) return;

        var raw = Move.FromUci(info.Pv[0]);
        if (_game.CurrentPosition.TryFindMove(raw.From, raw.To, raw.Promotion, out var move)) ApplyUserMove(move);
    }

    // ---------------------------------------------------- Ходы движка и разбор

    private PlayMode CurrentMode => (PlayMode)Math.Max(0, _playModeBox.SelectedIndex);

    /// <summary>
    /// Почему движок не примет партию, или null. Движку уходит начальная позиция партии плюс
    /// ходы, так что отказ от начальной позиции распространяется на всю партию.
    /// </summary>
    private string? EngineLimit
    {
        get
        {
            var fen = _game.StartFen;
            if (fen != _engineLimitFen)
            {
                _engineLimitFen = fen;
                _engineLimit = _game.Root.Position.EngineLimitViolation();
            }
            return _engineLimit;
        }
    }

    private string EngineLimitText => $"Движок не работает с этой позицией: {EngineLimit}. Ходите за обе стороны.";

    private bool IsEngineTurn()
    {
        var side = _game.CurrentPosition.SideToMove;
        return CurrentMode switch
        {
            PlayMode.EngineBlack => side == PieceColor.Black,
            PlayMode.EngineWhite => side == PieceColor.White,
            _ => false
        };
    }

    /// <summary>Сейчас очередь движка ходить, и он может это сделать.</summary>
    private bool EngineShouldMove() =>
        !_editing && IsEngineTurn() && _engine.IsRunning && _gameAnalysisCts == null && EngineLimit == null
        && _game.CurrentPosition.LegalMoves.Count > 0;

    private async Task MaybeLetEngineMoveAsync()
    {
        if (!EngineShouldMove()) return;
        await PlayEngineMoveAsync(applyToBoard: true, asOpponent: true);
    }

    /// <summary>
    /// Ищет ход движком. Сложность применяется только когда движок играет за соперника:
    /// «Подсказка» и «Сыграть лучший» отвечают на вопрос «а как надо?» и обязаны советовать
    /// сильнейший ход, иначе человек сходил бы по совету и получил разнос от шкалы оценки.
    /// </summary>
    private async Task PlayEngineMoveAsync(bool applyToBoard, bool asOpponent = false)
    {
        if (_editing) return;
        if (!_engine.IsRunning)
        {
            await _dialogs.ShowMessageAsync("Движок",
                "Движок не запущен. Укажите путь к Stockfish в настройках движка.");
            return;
        }
        if (_engineBusyWithMove || _gameAnalysisCts != null) return;
        if (_game.CurrentPosition.LegalMoves.Count == 0) return;
        if (EngineLimit != null)
        {
            _searchStatus.Text = "Ход движка недоступен: движок не принимает эту позицию.";
            return;
        }

        // Всё, о чём спрашиваем движок, фиксируем до первого await: пока он думает, партию могут
        // пролистать или заменить, а сам движок — перезапустить.
        var engine = _engine;
        var game = _game;
        var node = game.Current;
        var fen = game.StartFen;
        var moves = game.UciMovesToCurrent();
        var moveSeq = ++_engineMoveSeq;

        _engineBusyWithMove = true;
        UpdateEngineControlsEnabled();
        _board.InteractionEnabled = false;
        _statusNotice = null;
        _searchStatus.Text = "Движок думает…";

        // Ход поставлен на доску: анализ новой позиции тогда уже запустил RefreshAll.
        var applied = false;

        // Ответ относится к позиции, которая всё ещё на доске, а ход — всё ещё наш.
        bool StillCurrent() =>
            moveSeq == _engineMoveSeq && !_editing
            && ReferenceEquals(_game, game) && ReferenceEquals(game.Current, node);

        try
        {
            _analysisGeneration++;
            _analysisSearchId = 0;
            await engine.StopSearchAsync();

            var profile = asOpponent ? CurrentDifficulty() : Difficulty.For(DifficultyLevel.Maximum);
            var started = Environment.TickCount64;

            var result = asOpponent
                ? await SearchOpponentMoveAsync(engine, profile, fen, moves)
                : await engine.GoAsync(fen, moves, SearchLimits.ByTime(_settings.EngineMoveTimeMs));
            // Дальше движок снова на полной силе: возврат сделан внутри SearchOpponentMoveAsync,
            // до того как ход попадёт на доску и RefreshAll запустит бесконечный анализ.

            if (!StillCurrent())
            {
                if (moveSeq == _engineMoveSeq) ShowNotice("Позиция изменилась — ход движка отменён.");
                return;
            }

            var position = node.Position;
            var choice = OpponentMovePicker.Pick(result, position, profile, _random);
            if (!choice.Found)
            {
                ShowNotice("Движок не предложил ход.");
                return;
            }

            var move = choice.Move;

            // На слабом уровне ход находится за единицы миллисекунд, а мгновенный ответ
            // выглядит поломкой программы, а не игрой соперника.
            if (asOpponent && profile.MinThinkMs > 0)
            {
                var left = profile.MinThinkMs - (int)(Environment.TickCount64 - started);
                if (left > 0) await Task.Delay(left);
                if (!StillCurrent())
                {
                    if (moveSeq == _engineMoveSeq) ShowNotice("Позиция изменилась — ход движка отменён.");
                    return;
                }
            }

            if (applyToBoard)
            {
                var san = position.ToSan(move);
                _engineBusyWithMove = false;
                game.AddMove(move);
                applied = true;
                RefreshAll();
                // После RefreshAll: он сбрасывает ячейку вместе с остальным выводом движка.
                if (asOpponent) _opponentStatus.Text = OpponentMoveText(profile, choice, san);
                await MaybeLetEngineMoveAsync();
            }
            else
            {
                var color = Color.FromArgb(210, 230, 160, 70);
                _board.SetArrows([new BoardArrow(move.From, move.To, color)]);
                _adviceBox.Text = $"Подсказка: {position.ToSan(move)}" +
                                  (result.Best != null
                                      ? $" (оценка {result.Best.ScoreText(position.SideToMove == PieceColor.White)})"
                                      : string.Empty);
            }
        }
        catch (EngineUnresponsiveException ex)
        {
            if (moveSeq == _engineMoveSeq)
            {
                _searchStatus.Text = "Движок не отвечает — перезапуск…";
                _engineBusyWithMove = false;
                UpdateEngineControlsEnabled();
            }
            await HandleEngineWedgedAsync(engine, ex.Message);
        }
        catch (Exception ex)
        {
            if (moveSeq == _engineMoveSeq) ShowNotice("Ошибка движка: " + ex.Message);
        }
        finally
        {
            // Если за это время начался другой ход (например, после перезапуска движка),
            // флаг и доска принадлежат ему.
            if (moveSeq == _engineMoveSeq)
            {
                _engineBusyWithMove = false;
                UpdateEngineControlsEnabled();
                _board.InteractionEnabled = !_editing && _game.CurrentPosition.LegalMoves.Count > 0;
                if (!applied) await RefreshAnalysisAsync();
            }
        }
    }

    /// <summary>
    /// Что показать в строке состояния после хода соперника. Уступку меньше 10 сантипешек
    /// не называем: это шум округления, а не поддавки.
    /// </summary>
    private const int OpponentLossNoticeCp = 10;

    private static string OpponentMoveText(DifficultyProfile profile, OpponentChoice choice, string san) =>
        choice.Kind switch
        {
            OpponentPickKind.Random => $"Соперник ({profile.Title}) сыграл наугад: {san}.",
            _ when choice.LossCp >= OpponentLossNoticeCp =>
                $"Соперник ({profile.Title}): {san} — уступка {Centipawns(choice.LossCp)}.",
            _ => $"Соперник ({profile.Title}): {san}."
        };

    /// <summary>«1 сантипешка», «2 сантипешки», «5 сантипешек».</summary>
    private static string Centipawns(int cp)
    {
        var n = Math.Abs(cp) % 100;
        var word = n is >= 11 and <= 14 ? "сантипешек"
            : (n % 10) switch { 1 => "сантипешка", 2 or 3 or 4 => "сантипешки", _ => "сантипешек" };
        return $"{cp} {word}";
    }

    private async Task AnalyzeWholeGameAsync()
    {
        if (_editing) return;

        // Разбор вклинился бы между ослаблением и возвратом силы — и вся партия была бы
        // разобрана движком соперника, а не полным.
        if (_engineBusyWithMove)
        {
            await _dialogs.ShowMessageAsync("Разбор партии", "Движок сейчас обдумывает ход.");
            return;
        }
        if (!_engine.IsRunning)
        {
            await _dialogs.ShowMessageAsync("Движок не запущен",
                "Сначала укажите путь к Stockfish в настройках движка.");
            return;
        }

        if (_gameAnalysisCts != null)
        {
            await _gameAnalysisCts.CancelAsync();
            return;
        }

        if (EngineLimit != null)
        {
            await _dialogs.ShowMessageAsync("Разбор партии", EngineLimitText);
            return;
        }

        var line = _game.MainLine();
        if (line.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Разбор партии", "В партии нет ходов.");
            return;
        }

        // Разбор объявляем занятым до первого await: иначе за время остановки анализа успели бы
        // стартовать второй разбор (повторный клик) или ход соперника ослабленным движком.
        var cts = new CancellationTokenSource();
        _statusNotice = null;
        _gameAnalysisCts = cts;
        var token = cts.Token;
        var engine = _engine;
        var startFen = _game.StartFen;

        List<MoveNode> nodes = [_game.Root, .. line];

        _progress.IsVisible = true;
        _progress.Minimum = 0;
        _progress.Maximum = nodes.Count;
        _progress.Value = 0;
        _board.InteractionEnabled = false;
        UpdateEngineControlsEnabled();

        try
        {
            _analysisGeneration++;
            _analysisSearchId = 0;
            await engine.StopSearchAsync();

            var movesSoFar = new List<string>();
            for (var i = 0; i < nodes.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var node = nodes[i];
                if (i > 0) movesSoFar.Add(node.Move.ToUci());

                if (node.Position.LegalMoves.Count == 0)
                {
                    var mate = node.Position.IsInCheck();
                    node.MateIn = mate
                        ? node.Position.SideToMove == PieceColor.White ? -1 : 1
                        : null;
                    if (!mate) node.EvalCp = 0;
                }
                else
                {
                    var result = await engine.GoAsync(startFen, [.. movesSoFar],
                        SearchLimits.ByTime(_settings.GameAnalysisMoveTimeMs), token);

                    var info = result.Best;
                    if (info != null)
                    {
                        var whiteToMove = node.Position.SideToMove == PieceColor.White;
                        node.EvalCp = info.WhiteCp(whiteToMove);
                        node.MateIn = info.WhiteMate(whiteToMove);
                    }
                    node.BestReply = result.BestMove;
                }

                _progress.Value = Math.Min(_progress.Maximum, i + 1);
                _searchStatus.Text = $"Разбор партии: позиция {i + 1} из {nodes.Count}";
                _moveList.Reload();
            }

            AnnotateBlunders(nodes);
            ShowNotice("Разбор партии завершён.");
        }
        catch (OperationCanceledException)
        {
            ShowNotice("Разбор партии прерван.");
        }
        catch (Exception ex)
        {
            ShowNotice("Ошибка разбора: " + ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_gameAnalysisCts, cts)) _gameAnalysisCts = null;
            cts.Dispose();
            _progress.IsVisible = false;
            UpdateEngineControlsEnabled();
            _board.InteractionEnabled = !_editing && _game.CurrentPosition.LegalMoves.Count > 0;
            _moveList.Reload();
            await RefreshAnalysisAsync();
        }
    }

    /// <summary>Расставляет знаки ?!, ? и ?? по потере оценки относительно предыдущей позиции.</summary>
    private static void AnnotateBlunders(List<MoveNode> nodes)
    {
        const int mateScore = 10000;

        for (var i = 1; i < nodes.Count; i++)
        {
            var previous = nodes[i - 1];
            var node = nodes[i];

            var before = ToScore(previous, mateScore);
            var after = ToScore(node, mateScore);
            if (before is null || after is null) continue;

            var loss = node.IsWhiteMove ? before.Value - after.Value : after.Value - before.Value;

            // Ход совпал с рекомендацией движка — не наказываем за округление.
            if (!string.IsNullOrEmpty(previous.BestReply) && previous.BestReply == node.Move.ToUci())
            {
                node.Glyph = null;
                continue;
            }

            node.Glyph = loss switch
            {
                >= 300 => "??",
                >= 150 => "?",
                >= 80 => "?!",
                _ => null
            };
        }

        static int? ToScore(MoveNode node, int mateScore)
        {
            if (node.MateIn.HasValue)
                return node.MateIn.Value > 0 ? mateScore - node.MateIn.Value : -mateScore - node.MateIn.Value;
            return node.EvalCp;
        }
    }

    // ------------------------------------------------------------ Мелочи

    private Task ShowHelpAsync()
    {
        var command = OperatingSystem.IsMacOS() ? "Cmd" : "Ctrl";
        return _dialogs.ShowMessageAsync("Возможности программы",
            "Ходы: перетащите фигуру мышью или щёлкните по ней и по целевой клетке.\n" +
            "Стрелки ← → — назад/вперёд по партии, Home/End — в начало/конец, Del — удалить ход с продолжением.\n" +
            "F — перевернуть доску, Пробел — включить/выключить анализ, " +
            "H — показать/скрыть подсказки движка.\n" +
            "Без подсказок движок молчит: нет ни советов, ни стрелок, ни списка вариантов, " +
            "и постоянный анализ не идёт. Кнопки «Подсказка», «Сыграть лучший» и " +
            "«Разобрать партию» по-прежнему работают по запросу.\n\n" +
            $"{command}+E — редактор позиции: выберите фигуру в палитре и щёлкайте по доске, " +
            "правая кнопка убирает фигуру, фигуры можно перетаскивать. Esc — выйти без изменений.\n\n" +
            "Ход, сделанный не в конце партии, создаёт вариант — кнопка «Вариант→» делает его основной линией.\n" +
            "Двойной щелчок по строке анализа делает первый ход этого варианта на доске.\n" +
            "«Разобрать партию» прогоняет движок по всем позициям и расставляет знаки ?!, ? и ??.\n\n" +
            "«Сложность» задаёт силу соперника и действует только на его ход: подсказки, шкала " +
            "оценки, стрелки и разбор партии всегда считаются движком на полной силе.\n" +
            "Поля «Уровень игры» и «Рейтинг Эло» в настройках движка работают при сложности «Своя».");
    }
}
