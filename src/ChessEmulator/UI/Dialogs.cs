using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using ChessEmulator.App;
using ChessEmulator.Chess;

namespace ChessEmulator.UI;

/// <summary>Тип файлов в диалоге выбора: название и маски вида «*.pgn».</summary>
internal sealed record FileFilter(string Name, params string[] Patterns)
{
    public static readonly FileFilter All = new("Все файлы", "*");
}

/// <summary>
/// Всё, чем окно спрашивает человека и трогает систему: сообщения, вопросы, выбор файлов,
/// буфер обмена. Вынесено за интерфейс, чтобы тесты отвечали за пользователя сами
/// и не трогали настоящий буфер обмена.
/// </summary>
internal interface IUserDialogs
{
    Task ShowMessageAsync(string title, string text);
    Task<bool> ConfirmAsync(string title, string text);
    Task<string?> PromptAsync(string title, string message, string initial);

    /// <summary>Выбор одной строки из списка; null — отказ.</summary>
    Task<int?> ChooseAsync(string title, IReadOnlyList<string> items, string acceptText);

    Task<string?> PickOpenFileAsync(string title, IReadOnlyList<FileFilter> filters, string? startDirectory);

    Task<string?> PickSaveFileAsync(string title, IReadOnlyList<FileFilter> filters, string suggestedName,
        string? startDirectory);

    Task<string?> GetClipboardTextAsync();
    Task SetClipboardTextAsync(string text);

    Task<PieceType?> PickPromotionAsync(PieceColor color);

    /// <summary>Диалог настроек движка; true — нажали «ОК», настройки сохранены.</summary>
    Task<bool> EditEngineSettingsAsync(AppSettings settings);
}

/// <summary>Настоящие диалоги поверх окна-владельца.</summary>
internal sealed class WindowDialogs(Window owner) : IUserDialogs
{
    public Task ShowMessageAsync(string title, string text) => MessageDialog.ShowAsync(owner, title, text);

    public Task<bool> ConfirmAsync(string title, string text) => MessageDialog.ConfirmAsync(owner, title, text);

    public Task<string?> PromptAsync(string title, string message, string initial) =>
        new PromptDialog(title, message, initial).ShowDialog<string?>(owner);

    public Task<int?> ChooseAsync(string title, IReadOnlyList<string> items, string acceptText) =>
        new ChoiceDialog(title, items, acceptText).ShowDialog<int?>(owner);

    public Task<string?> PickOpenFileAsync(string title, IReadOnlyList<FileFilter> filters, string? startDirectory) =>
        FilePickers.OpenAsync(owner, title, filters, startDirectory);

    public Task<string?> PickSaveFileAsync(string title, IReadOnlyList<FileFilter> filters, string suggestedName,
        string? startDirectory) =>
        FilePickers.SaveAsync(owner, title, filters, suggestedName, startDirectory);

    public Task<string?> GetClipboardTextAsync() => ClipboardText.GetAsync(owner);

    public Task SetClipboardTextAsync(string text) => ClipboardText.SetAsync(owner, text);

    public Task<PieceType?> PickPromotionAsync(PieceColor color) => PromotionDialog.AskAsync(owner, color);

    public Task<bool> EditEngineSettingsAsync(AppSettings settings) =>
        new EngineSettingsWindow(settings).ShowDialog<bool>(owner);
}

/// <summary>Буфер обмена окна, в котором стоит контрол.</summary>
internal static class ClipboardText
{
    public static async Task<string?> GetAsync(Visual visual)
    {
        if (TopLevel.GetTopLevel(visual)?.Clipboard is not { } clipboard) return null;
        try
        {
            return await clipboard.TryGetTextAsync();
        }
        catch
        {
            // Буфер занят другой программой или в нём не текст.
            return null;
        }
    }

    public static async Task SetAsync(Visual visual, string text)
    {
        if (TopLevel.GetTopLevel(visual)?.Clipboard is not { } clipboard) return;
        try
        {
            await clipboard.SetTextAsync(text);
        }
        catch
        {
            // Буфер занят другой программой: копирование не критично.
        }
    }
}

/// <summary>Системные диалоги выбора файла.</summary>
internal static class FilePickers
{
    private static List<FilePickerFileType> Types(IReadOnlyList<FileFilter> filters) =>
        [.. filters.Select(f => new FilePickerFileType(f.Name) { Patterns = f.Patterns })];

    private static async Task<IStorageFolder?> FolderAsync(IStorageProvider storage, string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return null;
        try
        {
            return await storage.TryGetFolderFromPathAsync(directory);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<string?> OpenAsync(TopLevel owner, string title, IReadOnlyList<FileFilter> filters,
        string? startDirectory)
    {
        var storage = owner.StorageProvider;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = Types(filters),
            SuggestedStartLocation = await FolderAsync(storage, startDirectory)
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public static async Task<string?> SaveAsync(TopLevel owner, string title, IReadOnlyList<FileFilter> filters,
        string suggestedName, string? startDirectory)
    {
        var storage = owner.StorageProvider;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = Path.GetExtension(suggestedName).TrimStart('.'),
            FileTypeChoices = Types(filters),
            SuggestedStartLocation = await FolderAsync(storage, startDirectory)
        });
        return file?.TryGetLocalPath();
    }
}

/// <summary>Основа небольших диалогов: содержимое сверху, кнопки снизу справа.</summary>
internal abstract class DialogWindow : Window
{
    protected DialogWindow(string title)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Look.Panel;
    }

    protected static StackPanel ButtonRow(params Button[] buttons)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 14, 0, 0)
        };
        row.Children.AddRange(buttons);
        return row;
    }

    protected static Button DialogButton(string text, Action onClick, bool isDefault = false, bool isCancel = false)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 90,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            IsDefault = isDefault,
            IsCancel = isCancel
        };
        button.Click += (_, _) => onClick();
        return button;
    }
}

/// <summary>Сообщение с кнопкой «ОК» или вопрос «Да/Нет».</summary>
internal sealed class MessageDialog : DialogWindow
{
    private MessageDialog(string title, string text, bool question) : base(title)
    {
        var buttons = question
            ? ButtonRow(DialogButton("Да", () => Close(true), isDefault: true),
                DialogButton("Нет", () => Close(false), isCancel: true))
            : ButtonRow(DialogButton("ОК", () => Close(true), isDefault: true, isCancel: true));

        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Children = { Look.Label(text, maxWidth: 560), buttons }
        };
    }

    public static Task ShowAsync(Window owner, string title, string text) =>
        new MessageDialog(title, text, question: false).ShowDialog<bool>(owner);

    public static Task<bool> ConfirmAsync(Window owner, string title, string text) =>
        new MessageDialog(title, text, question: true).ShowDialog<bool>(owner);
}

/// <summary>Запрос одной строки текста.</summary>
internal sealed class PromptDialog : DialogWindow
{
    public PromptDialog(string title, string message, string initial) : base(title)
    {
        var input = new TextBox { Text = initial, Width = 520, Margin = new Thickness(0, 8, 0, 0) };

        Content = new StackPanel
        {
            Margin = new Thickness(18),
            Children =
            {
                Look.Label(message),
                input,
                ButtonRow(DialogButton("ОК", () => Close(input.Text), isDefault: true),
                    DialogButton("Отмена", () => Close(null), isCancel: true))
            }
        };

        Opened += (_, _) =>
        {
            input.Focus();
            input.SelectAll();
        };
    }
}

/// <summary>Выбор одной строки из списка — например, партии из файла PGN.</summary>
internal sealed class ChoiceDialog : DialogWindow
{
    public ChoiceDialog(string title, IReadOnlyList<string> items, string acceptText) : base(title)
    {
        SizeToContent = SizeToContent.Manual;
        CanResize = true;
        Width = 640;
        Height = 420;

        var list = new ListBox { ItemsSource = items, SelectedIndex = items.Count > 0 ? 0 : -1 };
        list.DoubleTapped += (_, _) => Accept();

        var buttons = ButtonRow(DialogButton(acceptText, Accept, isDefault: true),
            DialogButton("Отмена", () => Close(null), isCancel: true));
        DockPanel.SetDock(buttons, Dock.Bottom);

        Content = new DockPanel { Margin = new Thickness(12), Children = { buttons, list } };
        return;

        void Accept()
        {
            if (list.SelectedIndex >= 0) Close((int?)list.SelectedIndex);
        }
    }
}
