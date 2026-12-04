using ChessEmulator.Chess;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Xunit;
using ChessEmulator.UI;

namespace ChessEmulator.UiTests;

/// <summary>Запись партии: раскладка ходов, выбор хода мышью, оценки и варианты.</summary>
public class MoveListViewTests
{
    private static Game SampleGame()
    {
        var game = new Game();
        foreach (var san in new[] { "e4", "e5", "Nf3", "Nc6", "Bb5", "a6" })
            game.TryAddSan(san, out _);
        return game;
    }

    [Fact(DisplayName = "Запись партии: раскладка")]
    public Task Layout() => Ui.Run(() =>
    {
        var view = UiHarness.Sized(new MoveListView(), 320, 400);
        var background = MoveListView.BackColor;

        var blank = UiHarness.Render(view);
        Assert.True(UiHarness.InkFraction(blank, background) > 0.001, "без партии видна подсказка");
        Assert.Equal(0, view.ContentHeight);  // без партии прокручивать нечего

        view.Game = SampleGame();
        var withGame = UiHarness.Render(view);
        Assert.True(UiHarness.Difference(blank, withGame) > 500, "ходы нарисованы");
        Assert.True(UiHarness.InkFraction(withGame, background) > UiHarness.InkFraction(blank, background), "текста стало больше");
        Assert.True(view.ContentHeight > 0, "список прокручивается по содержимому");

        // Комментарий и знак добавляют текст
        var annotated = SampleGame();
        annotated.MainLine()[0].Glyph = "!";
        annotated.MainLine()[1].Comment = "симметричный ответ";
        var annotatedView = UiHarness.Sized(new MoveListView { Game = annotated }, 320, 400);
        var annotatedImage = UiHarness.Render(annotatedView);
        Assert.True(UiHarness.InkFraction(annotatedImage, background) >
            UiHarness.InkFraction(withGame, background), "комментарий и знак попали в запись");

        // Оценки движка можно скрыть
        var evaluated = SampleGame();
        foreach (var node in evaluated.MainLine()) node.EvalCp = 25;
        var withEval = UiHarness.Sized(new MoveListView { Game = evaluated }, 320, 400);
        var evalImage = UiHarness.Render(withEval);
        withEval.ShowEvaluations = false;
        withEval.Reload();
        var withoutEval = UiHarness.Render(withEval);
        Assert.True(UiHarness.Difference(evalImage, withoutEval) > 200, "оценки видны");
        Assert.True(UiHarness.InkFraction(withoutEval, background) < UiHarness.InkFraction(evalImage, background), "без оценок текста меньше");

        // Мат в оценке
        var mated = SampleGame();
        mated.MainLine()[^1].MateIn = -2;
        // оценка мата рисуется
        Assert.Null(Record.Exception(() =>
        {
            var view2 = UiHarness.Sized(new MoveListView { Game = mated }, 320, 400);
            UiHarness.Render(view2);
        }));

        // Варианты рисуются в скобках и с отступом
        var withVariation = SampleGame();
        withVariation.GoTo(withVariation.Root.MainChild!);
        withVariation.TryAddSan("c5", out _);
        withVariation.TryAddSan("Nf3", out _);
        var variationView = UiHarness.Sized(new MoveListView { Game = withVariation }, 320, 400);
        var variationImage = UiHarness.Render(variationView);
        Assert.True(variationView.ContentHeight > view.ContentHeight, "вариант занимает больше места");
        Assert.True(UiHarness.InkFraction(variationImage, background) > 0.01, "вариант виден");

        // ReSharper disable once AccessToDisposedClosure
        Assert.Null(Record.Exception(variationView.ScrollToCurrent));  // прокрутка к текущему ходу не падает
        // узкая панель раскладывается
        Assert.Null(Record.Exception(() =>
        {
            var narrow = UiHarness.Sized(new MoveListView { Game = SampleGame() }, 60, 200);
            UiHarness.Render(narrow);
        }));
        // партия без ходов раскладывается
        Assert.Null(Record.Exception(() =>
        {
            var fresh = UiHarness.Sized(new MoveListView { Game = new Game() }, 320, 200);
            UiHarness.Render(fresh);
        }));
    });

    [Fact(DisplayName = "Запись партии: раскладка готова сразу после Reload")]
    public Task LayoutReadyAfterReload() => Ui.Run(() =>
    {
        // Кони ходят туда-обратно: так партию можно удлинять сколько угодно.
        var game = new Game();
        void Shuffle(int times)
        {
            for (var i = 0; i < times; i++)
                foreach (var san in new[] { "Nf3", "Nf6", "Ng1", "Ng8" })
                    Assert.True(game.TryAddSan(san, out _), $"ход {san} находится");
        }

        Shuffle(1);
        var view = UiHarness.Sized(new MoveListView { Game = game }, 320, 120);
        UiHarness.Render(view);               // первая отрисовка строит раскладку
        var before = view.ContentHeight;

        Shuffle(20);
        view.Reload();
        view.ScrollToCurrent();

        // Раскладка строилась только при отрисовке, поэтому сразу после Reload список ещё
        // не знал о новых ходах — и прокрутка к последнему ходу молча не срабатывала.
        Assert.True(view.ContentHeight > before,
            $"раскладка учла новые ходы, не дожидаясь отрисовки: было {before}, стало {view.ContentHeight}");
    });

    [Fact(DisplayName = "Запись партии: правая кнопка не выбирает ход")]
    public Task RightClickDoesNotSelect() => Ui.Run(() =>
    {
        var game = SampleGame();
        var view = UiHarness.Sized(new MoveListView { Game = game }, 320, 400);
        UiHarness.Render(view);

        MoveNode? selected = null;
        view.NodeSelected += (_, node) => selected = node;

        // Находим точку, где точно есть ход: левым щелчком она выбирается.
        var point = new Point(30, 12);
        UiHarness.MouseDown(view, point);
        Assert.NotNull(selected);  // левая кнопка выбирает ход

        selected = null;
        UiHarness.MouseDown(view, point, MouseButton.Right);
        Assert.Null(selected);  // правая — не выбирает
    });

    [Fact(DisplayName = "Запись партии: выбор хода мышью")]
    public Task Selection() => Ui.Run(() =>
    {
        var game = SampleGame();
        var view = UiHarness.Sized(new MoveListView { Game = game }, 320, 400);
        var selected = new List<MoveNode>();
        view.NodeSelected += (_, node) => selected.Add(node);

        // Раскладка считается при отрисовке
        UiHarness.Render(view);

        // Проходим первую строку слева направо и собираем ходы, по которым попали
        var hits = new List<string>();
        for (var x = 4; x < 300; x += 2)
        {
            selected.Clear();
            UiHarness.MouseDown(view, new Point(x, 14));
            foreach (var node in selected)
                if (hits.Count == 0 || hits[^1] != node.San) hits.Add(node.San);
        }

        Assert.True(hits.Count >= 2, "в первой строке нашлись ходы");
        Assert.Equal("e4", hits.Count > 0 ? hits[0] : "");  // первым идёт первый ход партии
        Assert.Equal("e5", hits.Count > 1 ? hits[1] : "");  // вторым — ответ чёрных

        // Щелчок по пустому месту ничего не выбирает
        selected.Clear();
        UiHarness.MouseDown(view, new Point(10, 380));
        Assert.Empty(selected);  // щелчок по пустому месту

        // Номера ходов не выбираются — только сами ходы
        Assert.True(hits.All(san => game.MainLine().Any(n => n.San == san)), "выбранные узлы — ходы основной линии");

        // ReSharper disable once AccessToDisposedClosure
        Assert.Null(Record.Exception(() => UiHarness.MouseMove(view, new Point(40, 14))));  // движение мыши не падает
        // щелчок без партии не падает
        Assert.Null(Record.Exception(() =>
        {
            var emptyView = UiHarness.Sized(new MoveListView(), 320, 200);
            UiHarness.Render(emptyView);
            UiHarness.MouseDown(emptyView, new Point(20, 20));
        }));
    });

    [Fact(DisplayName = "Запись партии: ход под курсором подсвечен")]
    public Task Hover() => Ui.Run(() =>
    {
        var game = SampleGame();
        var view = UiHarness.Sized(new MoveListView { Game = game }, 320, 400);
        Assert.Same(game, view.Game);
        var plain = UiHarness.Render(view);

        // В этой точке стоит первый ход партии (см. RightClickDoesNotSelect), а текущий — последний.
        var point = new Point(30, 12);
        UiHarness.MouseMove(view, point, MouseButton.None);
        var hovered = UiHarness.Render(view);
        Assert.True(UiHarness.Difference(plain, hovered) > 50, "ход под курсором подсвечен");

        UiHarness.MouseLeave(view);
        var left = UiHarness.Render(view);
        Assert.Equal(0, UiHarness.Difference(plain, left));  // курсор ушёл — подсветка погасла

        // Текущий ход выделен и без курсора: наведение его не перекрашивает.
        game.GoTo(game.MainLine()[0]);
        view.Reload();
        var current = UiHarness.Render(view);
        UiHarness.MouseMove(view, point, MouseButton.None);
        var hoveredCurrent = UiHarness.Render(view);
        Assert.Equal(0, UiHarness.Difference(current, hoveredCurrent));
    });
}
