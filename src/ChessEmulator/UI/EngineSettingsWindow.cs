using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ChessEmulator.App;
using ChessEmulator.Engine;

namespace ChessEmulator.UI;

/// <summary>Диалог настроек движка: путь к Stockfish и параметры поиска. Результат — нажали ли «ОК».</summary>
public sealed class EngineSettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly AutoCompleteBox _pathBox = new();
    private readonly NumericUpDown _threads = new();
    private readonly NumericUpDown _hash = new();
    private readonly NumericUpDown _multiPv = new();
    private readonly NumericUpDown _depthLimit = new();
    private readonly NumericUpDown _moveTime = new();
    private readonly NumericUpDown _analysisTime = new();
    private readonly CheckBox _limitStrength = new() { Content = "Ограничить силу движка рейтингом" };
    private readonly NumericUpDown _elo = new();
    private readonly NumericUpDown _skill = new();

    private readonly TextBlock _status = new()
    {
        Foreground = Look.Dim,
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = 360
    };

    private readonly Grid _grid = new();
    private List<string> _found = [];

    public EngineSettingsWindow(AppSettings settings)
    {
        _settings = settings;

        Title = "Настройки движка";
        Width = 620;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Panel;

        BuildLayout();
        LoadValues();
    }

    /// <summary>true — нажали «ОК», false — «Отмена», null — диалог ещё открыт.</summary>
    internal bool? Accepted { get; private set; }

    /// <summary>Путь к движку в поле ввода.</summary>
    internal string PathText
    {
        get => _pathBox.Text ?? string.Empty;
        set => _pathBox.Text = value;
    }

    /// <summary>Движки, найденные автопоиском: их предлагает список под полем пути.</summary>
    internal IReadOnlyList<string> FoundEngines => _found;

    private void BuildLayout()
    {
        _grid.Margin = new Thickness(14);
        _grid.ColumnDefinitions = new ColumnDefinitions("240,*,Auto");

        // Список найденных движков раскрывается под полем, как только в него начинают вводить.
        _pathBox.MinimumPrefixLength = 0;
        _pathBox.FilterMode = AutoCompleteFilterMode.ContainsOrdinal;
        _pathBox.HorizontalAlignment = HorizontalAlignment.Stretch;

        var browse = new Button { Content = "Обзор…", Margin = new Thickness(6, 0, 0, 0) };
        browse.Click += OnBrowse;
        AddRow(Look.Label("Путь к движку:"), _pathBox, browse);

        var detect = new Button { Content = "Найти автоматически", HorizontalAlignment = HorizontalAlignment.Left };
        detect.Click += (_, _) => DetectEngines(showMessage: true);
        AddRow(null, detect);

        AddNumeric("Потоков (Threads):", _threads, 1, Math.Max(1, Environment.ProcessorCount), 1);
        AddNumeric("Хеш, МБ (Hash):", _hash, 16, 8192, 16);
        AddNumeric("Линий анализа (MultiPV):", _multiPv, 1, 10, 1);
        AddNumeric("Предел глубины (0 — нет):", _depthLimit, 0, 60, 1);
        AddNumeric("Время на ход движка, мс:", _moveTime, 50, 60000, 100);
        AddNumeric("Время на позицию при разборе, мс:", _analysisTime, 50, 10000, 100);
        AddNumeric("Уровень игры (Skill Level):", _skill, 0, 20, 1);

        _limitStrength.IsCheckedChanged += (_, _) => _elo.IsEnabled = _limitStrength.IsChecked == true;
        AddRow(null, _limitStrength);

        AddNumeric("Рейтинг Эло (UCI_Elo):", _elo, 500, 3200, 50);

        // Подпись идёт после поля рейтинга и никогда между подписью и её полем: тесты ищут
        // поле числа, следующее за подписью в порядке обхода.
        AddRow(null, Look.Label("Уровень игры и рейтинг действуют, когда выбрана сложность «Своя».",
            Look.Dim, maxWidth: 360));
        AddRow(null, _status);

        var ok = new Button
        {
            Content = "ОК",
            MinWidth = 90,
            IsDefault = true,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        var cancel = new Button
        {
            Content = "Отмена",
            MinWidth = 90,
            IsCancel = true,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        ok.Click += (_, _) =>
        {
            SaveValues();
            Finish(true);
        };
        cancel.Click += (_, _) => Finish(false);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(10, 0, 14, 12),
            Children = { ok, cancel }
        };
        DockPanel.SetDock(buttons, Dock.Bottom);

        Content = new DockPanel { Children = { buttons, _grid } };
    }

    private void Finish(bool accepted)
    {
        Accepted = accepted;
        Close(accepted);
    }

    private void AddRow(Control? label, Control field, Control? extra = null)
    {
        var row = _grid.RowDefinitions.Count;
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        if (label != null) Place(label, 0);
        Place(field, 1);
        if (extra != null) Place(extra, 2);
        return;

        void Place(Control control, int column)
        {
            control.Margin = new Thickness(control.Margin.Left, 4, control.Margin.Right, 4);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            _grid.Children.Add(control);
        }
    }

    private void AddNumeric(string label, NumericUpDown control, int min, int max, int step)
    {
        control.Minimum = min;
        control.Maximum = max;
        control.Increment = step;
        control.FormatString = "0";
        control.Width = 150;
        control.HorizontalAlignment = HorizontalAlignment.Left;
        AddRow(Look.Label(label), control);
    }

    private void LoadValues()
    {
        DetectEngines(showMessage: false);
        if (!string.IsNullOrWhiteSpace(_settings.EnginePath)) _pathBox.Text = _settings.EnginePath;

        _threads.Value = Clamp(_threads, _settings.Threads);
        _hash.Value = Clamp(_hash, _settings.HashMb);
        _multiPv.Value = Clamp(_multiPv, _settings.MultiPv);
        _depthLimit.Value = Clamp(_depthLimit, _settings.AnalysisDepthLimit);
        _moveTime.Value = Clamp(_moveTime, _settings.EngineMoveTimeMs);
        _analysisTime.Value = Clamp(_analysisTime, _settings.GameAnalysisMoveTimeMs);
        _skill.Value = Clamp(_skill, _settings.SkillLevel);
        _limitStrength.IsChecked = _settings.LimitStrength;
        _elo.Value = Clamp(_elo, _settings.EloRating);
        _elo.IsEnabled = _limitStrength.IsChecked == true;
    }

    private static decimal Clamp(NumericUpDown control, int value) =>
        Math.Clamp(value, (int)control.Minimum, (int)control.Maximum);

    /// <summary>Поле числа можно очистить руками: пустое значение оставляет прежнюю настройку.</summary>
    private static int Read(NumericUpDown control, int fallback) =>
        control.Value is { } value ? (int)Math.Clamp(value, control.Minimum, control.Maximum) : fallback;

    private void SaveValues()
    {
        _settings.EnginePath = string.IsNullOrWhiteSpace(_pathBox.Text) ? null : _pathBox.Text.Trim();
        _settings.Threads = Read(_threads, _settings.Threads);
        _settings.HashMb = Read(_hash, _settings.HashMb);
        _settings.MultiPv = Read(_multiPv, _settings.MultiPv);
        _settings.AnalysisDepthLimit = Read(_depthLimit, _settings.AnalysisDepthLimit);
        _settings.EngineMoveTimeMs = Read(_moveTime, _settings.EngineMoveTimeMs);
        _settings.GameAnalysisMoveTimeMs = Read(_analysisTime, _settings.GameAnalysisMoveTimeMs);
        _settings.SkillLevel = Read(_skill, _settings.SkillLevel);
        _settings.LimitStrength = _limitStrength.IsChecked == true;
        _settings.EloRating = Read(_elo, _settings.EloRating);
        _settings.Save();
    }

    private async void DetectEngines(bool showMessage)
    {
        _found = EngineLocator.FindAll();
        var current = _pathBox.Text;
        _pathBox.ItemsSource = _found;
        _pathBox.Text = _found.Count > 0 && string.IsNullOrWhiteSpace(current) ? _found[0] : current;

        _status.Text = _found.Count > 0
            ? $"Найдено вариантов движка: {_found.Count}."
            : "Stockfish не найден. Скачайте stockfishchess.org/download и укажите путь вручную.";

        if (showMessage && _found.Count == 0)
        {
            await MessageDialog.ShowAsync(this, "Движок не найден",
                "Stockfish не найден в стандартных папках.\n\n" +
                "Скачайте движок с stockfishchess.org/download (в Linux и macOS его можно поставить " +
                "пакетным менеджером) и укажите путь к исполняемому файлу кнопкой «Обзор…».\n" +
                "Также подойдёт папка engine рядом с программой.");
        }
    }

    private async void OnBrowse(object? sender, EventArgs e)
    {
        string? directory = null;
        if (!string.IsNullOrWhiteSpace(_pathBox.Text))
        {
            try
            {
                directory = Path.GetDirectoryName(_pathBox.Text);
            }
            catch
            {
                // некорректный путь — открываем диалог по умолчанию
            }
        }

        // Расширение «.exe» есть только в Windows: в Linux и macOS движок — файл без расширения.
        IReadOnlyList<FileFilter> filters = OperatingSystem.IsWindows()
            ? [new FileFilter("Исполняемые файлы", "*.exe"), FileFilter.All]
            : [FileFilter.All];

        var path = await FilePickers.OpenAsync(this, "Выберите исполняемый файл движка UCI", filters, directory);
        if (path != null) _pathBox.Text = path;
    }
}
