using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ChessEmulator.Engine;

namespace ChessEmulator.UI;

/// <summary>
/// Окно «Журнал UCI…»: живой протокол общения с движком. Команды и ответы идут вперемешку
/// в том же порядке, в каком они были, — по нему сразу видно, если команда ушла во время поиска.
/// </summary>
public sealed class UciLogWindow : Window
{
    private readonly UciLog _log;
    private readonly TextBox _text = new();
    private readonly CheckBox _showInfo = new() { Content = "Показывать info" };
    private readonly CheckBox _autoScroll = new() { Content = "Прокручивать", IsChecked = true };
    private readonly DispatcherTimer _flushTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };

    /// <summary>Записи, пришедшие между тиками таймера. Пишет поток движка, читает поток интерфейса.</summary>
    private readonly List<UciLogEntry> _pending = [];

    private bool _closed;

    public UciLogWindow(UciLog log)
    {
        _log = log;

        Title = "Журнал UCI";
        Width = 900;
        Height = 520;
        MinWidth = 480;
        MinHeight = 240;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Panel;
        ShowInTaskbar = false;

        _text.AcceptsReturn = true;
        _text.IsReadOnly = true;
        _text.TextWrapping = TextWrapping.NoWrap;
        _text.BorderThickness = new Thickness(0);
        _text.Background = Look.Splitter;
        _text.Foreground = Look.Text;
        _text.FontFamily = Look.Mono;
        _text.FontSize = 12;

        // Строк анализа сотни в секунду — по умолчанию прячем, иначе журнал нечитаем.
        _showInfo.IsCheckedChanged += (_, _) => Reload();

        var bottom = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(6),
            Children =
            {
                _showInfo,
                _autoScroll,
                Look.Button("Очистить", () =>
                {
                    _log.Clear();
                    Reload();
                }),
                Look.Button("Копировать всё", CopyAll),
                Look.Button("Сохранить в файл…", SaveToFile)
            }
        };
        DockPanel.SetDock(bottom, Dock.Bottom);

        Content = new DockPanel { Children = { bottom, _text } };

        Reload();

        // Пишем пачками: построчное обновление поля при бесконечном анализе съедает поток UI.
        _flushTimer.Tick += (_, _) => Flush();
        _flushTimer.Start();
        _log.EntryAdded += OnEntryAdded;
    }

    /// <summary>Текст, который сейчас показан в окне.</summary>
    internal string LogText => _text.Text ?? string.Empty;

    /// <summary>Флажок «Показывать info».</summary>
    internal CheckBox ShowInfoBox => _showInfo;

    private bool ShowInfo => _showInfo.IsChecked == true;

    private void OnEntryAdded(object? sender, UciLogEntry entry)
    {
        // Вызывается из потока, который пишет в журнал. Флажок здесь читать нельзя — он
        // принадлежит потоку интерфейса; фильтр применит Flush.
        lock (_pending) _pending.Add(entry);
    }

    /// <summary>Переносит накопленные записи в окно.</summary>
    internal void Flush()
    {
        // Тик таймера мог быть поставлен в очередь перед закрытием окна.
        if (_closed) return;

        var showInfo = ShowInfo;
        var sb = new StringBuilder();
        lock (_pending)
        {
            foreach (var entry in _pending)
            {
                if (!showInfo && entry.IsInfo) continue;
                sb.AppendLine(entry.ToString());
            }
            _pending.Clear();
        }

        if (sb.Length == 0) return;

        _text.Text = LogText + sb;
        if (_autoScroll.IsChecked == true) _text.CaretIndex = LogText.Length;
    }

    private void Reload()
    {
        lock (_pending) _pending.Clear();

        var sb = new StringBuilder();
        foreach (var entry in _log.Snapshot())
        {
            if (!ShowInfo && entry.IsInfo) continue;
            sb.AppendLine(entry.ToString());
        }
        _text.Text = sb.ToString();
        _text.CaretIndex = LogText.Length;
    }

    private void CopyAll()
    {
        if (LogText.Length == 0) return;
        _ = ClipboardText.SetAsync(this, LogText);
    }

    private async void SaveToFile()
    {
        var path = await FilePickers.SaveAsync(this, "Сохранить журнал UCI",
            [new FileFilter("Текстовый файл", "*.log"), FileFilter.All],
            $"uci-{DateTime.Now:yyyyMMdd-HHmmss}.log", null);
        if (path == null) return;

        try
        {
            await File.WriteAllTextAsync(path, LogText, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            await MessageDialog.ShowAsync(this, "Журнал UCI", "Не удалось сохранить файл: " + ex.Message);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        Detach();
        base.OnClosed(e);
    }

    /// <summary>
    /// Отписывает окно от журнала. Иначе закрытое окно копило бы строки вечно и трогало
    /// поле текста, которого уже нет на экране.
    /// </summary>
    internal void Detach()
    {
        if (_closed) return;
        _closed = true;
        _log.EntryAdded -= OnEntryAdded;
        _flushTimer.Stop();
    }
}
