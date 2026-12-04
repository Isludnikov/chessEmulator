using System.Reflection;
using ChessEmulator.Engine;
using ChessEmulator.UI;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Xunit;

namespace ChessEmulator.UiTests;

/// <summary>Окно «Журнал UCI…» без показа на экране.</summary>
public sealed class UciLogWindowTests
{
    /// <summary>Сколько обработчиков подписано на журнал (у события поле с тем же именем).</summary>
    private static int SubscriberCount(UciLog log)
    {
        var field = typeof(UciLog).GetField("EntryAdded", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return ((Delegate?)field.GetValue(log))?.GetInvocationList().Length ?? 0;
    }

    [Fact(DisplayName = "Журнал UCI: строки анализа скрыты, остальные видны")]
    public Task ФильтрInfo() => Ui.Run(() =>
    {
        var log = new UciLog();
        log.Add("> position startpos");
        log.Add("< info depth 12 pv e2e4");
        log.Add("< bestmove e2e4");

        var form = new UciLogWindow(log);

        var shown = form.LogText;
        Assert.Contains("> position startpos", shown);  // команда видна
        Assert.Contains("< bestmove e2e4", shown);  // ответ виден
        Assert.DoesNotContain("info depth 12", shown);  // анализ скрыт по умолчанию

        form.ShowInfoBox.IsChecked = true;
        Assert.Contains("info depth 12", form.LogText);  // с галочкой виден и анализ
    });

    [Fact(DisplayName = "Журнал UCI: новые записи дописываются")]
    public Task ДописываниеЗаписей() => Ui.Run(() =>
    {
        var log = new UciLog();
        var form = new UciLogWindow(log);

        log.Add("> go movetime 1000");
        log.Add("< info depth 1 pv e2e4");
        log.Add("< bestmove e2e4");
        form.Flush();

        var shown = form.LogText;
        Assert.Contains("> go movetime 1000", shown);  // команда попала в окно
        Assert.Contains("< bestmove e2e4", shown);  // и ответ тоже
        Assert.DoesNotContain("info depth 1", shown);  // фильтр работает и на лету

        Assert.True(shown.IndexOf("> go movetime 1000", StringComparison.Ordinal)
                    < shown.IndexOf("< bestmove e2e4", StringComparison.Ordinal),
            "порядок сохранён");

        // При закрытии окно отписывается от журнала: иначе оно копило бы строки вечно
        // и трогало поле, которого уже нет на экране.
        Assert.Equal(1, SubscriberCount(log));
        form.Detach();
        Assert.Equal(0, SubscriberCount(log));
        Assert.Null(Record.Exception(() => log.Add("> stop")));  // журнал живёт дальше без окна
    });

    [Fact(DisplayName = "Журнал UCI: пустая пачка и закрытое окно")]
    public Task СбросБезЗаписей() => Ui.Run(() =>
    {
        var log = new UciLog();
        log.Add("> isready");
        var form = new UciLogWindow(log);
        var before = form.LogText;

        form.Flush();  // за время между тиками ничего не пришло
        Assert.Equal(before, form.LogText);

        // С выключенной прокруткой записи дописываются точно так же.
        UiHarness.ByText<CheckBox>(form, "Прокручивать").IsChecked = false;
        log.Add("< readyok");
        form.Flush();
        Assert.Contains("< readyok", form.LogText);

        // Тик таймера, поставленный в очередь до закрытия окна, не должен трогать
        // уже освобождённое поле с текстом.
        log.Add("> go infinite");
        form.Detach();
        Assert.Null(Record.Exception(() => form.Flush()));
    });
}
