using Avalonia;
using Avalonia.Headless;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

// Интерфейс живёт в одном потоке диспетчера, а часть проверок зависит от времени
// (анимация шкалы оценки), поэтому классы тестов не идут параллельно.
[assembly: Parallelization(Mode = ParallelMode.None)]

namespace ChessEmulator.UiTests;

/// <summary>
/// Запуск тестов интерфейса без экрана. Один сеанс Avalonia на весь процесс: окна создаются
/// и рисуются в памяти настоящим Skia, поэтому проверки по точкам работают в любой ОС.
/// </summary>
internal static class Ui
{
    private static readonly Lazy<HeadlessUnitTestSession> Session =
        new(() => HeadlessUnitTestSession.StartNew(typeof(Ui)));

    /// <summary>Точка входа, которую ищет HeadlessUnitTestSession.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<ChessApp>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    /// <summary>Выполняет тест в потоке интерфейса.</summary>
    public static Task Run(Action test) =>
        Session.Value.Dispatch(test, TestContext.Current.CancellationToken);

    /// <summary>Выполняет асинхронный тест в потоке интерфейса; ожидания прокачивают диспетчер.</summary>
    public static Task Run(Func<Task> test) =>
        // Сеанс дожидается только задачи с результатом: задачу без него он вернул бы как
        // готовое значение, и тест кончался бы на первом же ожидании, ничего не проверив.
        Session.Value.Dispatch(async () =>
        {
            await test();
            return true;
        }, TestContext.Current.CancellationToken);
}
