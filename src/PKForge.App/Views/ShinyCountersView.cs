using Microsoft.Maui.Controls.Shapes;
using PKForge.App.Services;

namespace PKForge.App.Views;

/// <summary>The list of hunts in progress, drawn as in the design: a sparkle background, big cards and a floating bar at the bottom.</summary>
public sealed class ShinyCountersView : ContentView
{
    private readonly ShinyHuntPage _page;
    private readonly VerticalStackLayout _list = new() { Spacing = 44 };
    private readonly Grid _host = new();
    private readonly BoxView _spacer = new() { Color = Colors.Transparent };
    private readonly List<HuntCard> _cards = [];
    private int _sort;
    private readonly Label _sortHint;
    private int _sortHintToken;

    private static readonly string[] SortNames = ["Plus récentes d'abord", "Par nom", "Par rencontres"];

    public ShinyCountersView(ShinyHuntPage page)
    {
        _page = page;
        var title = new DesignCanvas(1080, 219);
        title.Text("Compteur", 0, 78, 1080, 110, 62, bold: true);

        _host.Add(_list);
        var column = new VerticalStackLayout { SafeAreaEdges = SafeAreaEdges.None, Children = { title, _host, _spacer } };
        var scroll = new ScrollView { SafeAreaEdges = SafeAreaEdges.None, Content = column };

        var bar = new DesignCanvas(1080, 213) { VerticalOptions = LayoutOptions.End, InputTransparent = true, CascadeInputTransparent = false };
        bar.Place(ShinyArt.Of("shiny_counter_bar.webp"), 61, 0, 958, 157);
        bar.Place(ShinyArt.Of("shiny_icon_plus.png"), 128, 57, 53, 53);
        bar.Place(ShinyArt.Of("shiny_icon_sort.png"), 341, 57, 55, 53);
        bar.Place(ShinyArt.Of("shiny_icon_camera.png"), 667, 45, 74, 67);
        bar.Place(ShinyArt.Of("shiny_icon_guide.png"), 888, 45, 67, 67);
        bar.Tap(95, 25, 120, 120, () => _page.ShowCreate(null));
        bar.Tap(305, 25, 125, 120, () =>
        {
            _sort = (_sort + 1) % SortNames.Length;
            Rebuild();
            ShowSortName();
        });
        bar.Tap(640, 25, 125, 120, async () => await _page.NoticeAsync("Compteur automatique", "Le comptage automatique par caméra arrive bientôt."));
        bar.Tap(860, 25, 125, 120, async () => await _page.NoticeAsync("Guide Shiny Hunting", "Le guide arrive bientôt."));
        bar.Tap(470, 0, 140, 157, async () => await _page.Navigation.PopAsync());

        var root = new Grid
        {
            SafeAreaEdges = SafeAreaEdges.None,
        };
        _sortHint = new Label
        {
            FontFamily = ShinyUi.FontName,
            FontSize = 17,
            TextColor = Colors.White,
            BackgroundColor = Color.FromArgb("#B0101830"),
            Padding = new Thickness(16, 7),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 0, 120),
            IsVisible = false,
            InputTransparent = true,
        };
        root.Add(new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("shiny/shiny_counter_background.webp").GetAwaiter().GetResult()), Aspect = Aspect.AspectFill, InputTransparent = true });
        root.Add(scroll);
        root.Add(bar);
        root.Add(_sortHint);
        root.SizeChanged += (_, _) =>
        {
            if (root.Width <= 0) return;
            var k = root.Width / 1080;
            _host.Padding = new Thickness(91 * k, 0);
            _spacer.HeightRequest = 260 * k;
        };
        SafeAreaEdges = SafeAreaEdges.None;
        Content = root;
    }

    /// <summary>Tells which sort is now used, for a moment.</summary>
    private void ShowSortName()
    {
        _sortHint.Text = "Tri : " + SortNames[_sort];
        _sortHint.IsVisible = true;
        var token = ++_sortHintToken;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(1600), () => { if (token == _sortHintToken) _sortHint.IsVisible = false; });
    }

    public void Rebuild()
    {
        _list.Children.Clear();
        _cards.Clear();
        IEnumerable<Hunt> hunts = _page.Store.Hunts;
        hunts = _sort switch
        {
            1 => hunts.OrderBy(h => h.Name, StringComparer.CurrentCultureIgnoreCase),
            2 => hunts.OrderByDescending(h => h.Encounters),
            _ => hunts.OrderByDescending(h => h.CreatedUtc),
        };
        foreach (var hunt in hunts)
        {
            var card = new HuntCard(_page, hunt, Rebuild);
            _cards.Add(card);
            _list.Add(card);
        }
        if (_cards.Count == 0)
            _list.Add(ShinyUi.Txt("Aucune chasse pour le moment. Touche + pour en commencer une.", 19, Colors.White, align: TextAlignment.Center));
    }

    /// <summary>Once a second: the running timers.</summary>
    public void Tick()
    {
        foreach (var card in _cards) card.Tick();
    }
}

/// <summary>One counter, laid out in the units of the 899 x 1055 card of the design.</summary>
internal sealed class HuntCard : DesignCanvas
{
    private readonly ShinyHuntPage _page;
    private readonly Hunt _hunt;
    private readonly Action _changed;
    private readonly Label _title;
    private readonly Label _total;
    private readonly Label _session;
    private readonly Label _count;
    private readonly Label[] _stats = new Label[6];
    private readonly SpriteImage _mon = new();
    private readonly Image _play = ShinyArt.Of("shiny_counter_play.png");
    private readonly Image _pause = ShinyArt.Of("shiny_counter_pause.png");
    private readonly VerticalStackLayout _panel = new() { Spacing = 10, Padding = new Thickness(26, 22) };
    private readonly Border _oddsBox;
    private readonly List<View> _settingsViews = [];
    private ShinyDvPanel _dvBox = null!;
    private readonly List<View> _foundViews = [];
    private Label _gameValue = null!;
    private Label _methodValue = null!;
    private Label _foundName = null!;
    private Label _foundCount = null!;
    private Label _foundTime = null!;
    private bool _oddsOpen;

    // What the player may change before the shiny is saved to the collection.
    private string _draftName = "";
    private int _draftBall = 4;
    private string _draftDescription = "";

    public HuntCard(ShinyHuntPage page, Hunt hunt, Action changed) : base(899, 1055)
    {
        _page = page;
        _hunt = hunt;
        _changed = changed;

        Place(ShinyArt.Of("shiny_counter_card.webp"), 0, 0, 899, 1055);
        _title = Text("", 0, 12, 899, 86, 62, bold: true);
        _total = Text("", 0, 86, 899, 58, 40);
        _session = Text("", 0, 143, 899, 58, 40);

        Place(_mon, 200, 190, 500, 450);
        var count = new TapGestureRecognizer();
        count.Tapped += (_, _) => CountOne();
        _mon.GestureRecognizers.Add(count);

        _count = Text("0", 253, 653, 392, 88, 62, bold: true);
        _count.LineBreakMode = LineBreakMode.NoWrap;

        // The six figures of the card: base rate, charm rolls, method rolls / current rate, chain maximum, chance so far.
        double[] left = [733, 839, 957];
        for (var i = 0; i < 3; i++)
        {
            _stats[i] = Text("", 6, left[i], 266, 100, 24);
            _stats[i + 3] = Text("", 630, left[i], 266, 100, 24);
            _stats[i].LineBreakMode = LineBreakMode.WordWrap;
            _stats[i + 3].LineBreakMode = LineBreakMode.WordWrap;
        }
        Tap(0, 727, 275, 328, ShowOdds);
        Tap(624, 727, 275, 328, ShowOdds);

        Place(_play, 384.5, 791, 130, 130);
        Place(_pause, 384.5, 791, 130, 130);
        var toggle = new TapGestureRecognizer();
        toggle.Tapped += (_, _) => TogglePlay();
        _play.GestureRecognizers.Add(toggle);
        var toggle2 = new TapGestureRecognizer();
        toggle2.Tapped += (_, _) => TogglePlay();
        _pause.GestureRecognizers.Add(toggle2);

        var sparkle = Place(ShinyArt.Of("shiny_counter_sparkle.png"), 400, 957, 91, 91);
        var found = new TapGestureRecognizer();
        found.Tapped += (_, _) => ShowCaught();
        sparkle.GestureRecognizers.Add(found);

        Tap(800, 30, 90, 110, ShowSettings);

        BuildSettings();
        BuildFound();

        _oddsBox = new Border
        {
            IsVisible = false,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 36 },
            Background = new LinearGradientBrush(
                new GradientStopCollection { new GradientStop(Color.FromArgb("#3a2d63"), 0f), new GradientStop(Color.FromArgb("#27526f"), 1f) },
                new Point(0, 0), new Point(1, 1)),
            Content = new ScrollView { SafeAreaEdges = SafeAreaEdges.None, Content = _panel },
        };
        Place(_oddsBox, 0, 0, 899, 1055);
        // First generation: the DV calculator sits on the top of the card, so the counter stays visible under it.
        _dvBox = new ShinyDvPanel(_page, _hunt, HideAll, ShowOdds);
        Place(_dvBox, 0, 0, 899, 640);

        _mon.ShowShiny(_page.Sprites, _hunt.Species);
        Refresh();
    }

    private HuntGame? Game => ShinyOdds.Game(_hunt.GameId);

    private HuntMethod? Method => Game is { } game ? ShinyOdds.Method(game, _hunt.MethodId) : null;

    public void Refresh()
    {
        _title.Text = _hunt.Name;
        _count.Text = _hunt.Encounters.ToString();
        _play.IsVisible = !_hunt.Running;
        _pause.IsVisible = _hunt.Running;
        UpdateStats();
        Tick();
        // The odds panel follows the count while it is open (a chain grows with every encounter).
        if (_oddsOpen && _oddsBox.IsVisible) ShowOdds();
    }

    private void UpdateStats()
    {
        foreach (var label in _stats) label.Text = "";
        if (Game is not { } game || Method is not { } method) return;
        var odds = ShinyOdds.Compute(game, method, _hunt.Charm, _hunt.Choices, _hunt.Encounters);
        _stats[0].Text = $"Taux de base\n{odds.Base}";
        _stats[1].Text = $"Relance du charme\nchroma {(odds.Fixed ? "—" : "+" + odds.CharmRolls)}";
        _stats[2].Text = $"Relance de la méthode\n{(odds.Fixed ? "—" : "+" + odds.MethodRolls)}";
        _stats[3].Text = $"Taux actuel\n{odds.Current}";
        if (ShinyOdds.Grows(method))
            _stats[4].Text = $"Taux maximum de la\nchaîne {ShinyOdds.Compute(game, method, _hunt.Charm, _hunt.Choices, 100000).Current}";
        _stats[5].Text = $"Chances à ce jour\n{ShinyOdds.ChanceAfter(game, method, _hunt.Charm, _hunt.Choices, _hunt.Encounters):0.#} %";
    }

    public void Tick()
    {
        _total.Text = ShinyUi.Duration(_hunt.TotalNowMs);
        _session.Text = ShinyUi.Duration(_hunt.SessionNowMs);
    }

    private void TogglePlay()
    {
        if (_hunt.Running) _hunt.Pause();
        else _hunt.Start();
        _page.Store.Save();
        Refresh();
    }

    private void CountOne()
    {
        if (!_hunt.Running) return;
        _hunt.Settle();
        _hunt.SessionMs = 0;
        _hunt.Encounters += Math.Max(1, _hunt.Increment);
        _page.Store.Save();
        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch (Exception) { /* no vibrator */ }
        Refresh();
    }

    private async Task ResetAsync()
    {
        if (!await _page.ConfirmAsync("Remettre à zéro ?", $"Le compteur de {_hunt.Name} repart de 0.", "Remettre à zéro")) return;
        _hunt.Settle();
        _hunt.Encounters = 0;
        _hunt.SessionMs = 0;
        _page.Store.Save();
        Refresh();
    }

    // ── Panels ───────────────────────────────────────────────────────────────

    private void HideAll()
    {
        _oddsOpen = false;
        _oddsBox.IsVisible = false;
        foreach (var view in _settingsViews) view.IsVisible = false;
        _dvBox.IsVisible = false;
        foreach (var view in _foundViews) view.IsVisible = false;
    }

    private void BuildSettings()
    {
        void Add(View view) { view.IsVisible = false; _settingsViews.Add(view); }
        Add(Place(ShinyArt.Of("shiny_counter_settings_panel.webp"), 0, 0, 899, 588));
        Add(Text("Paramètres de la chasse", 0, 10, 899, 64, 36));
        Add(Text("Jeu", 39, 45, 270, 60, 30));
        Add(Text("Méthode", 39, 95, 270, 60, 30));
        _gameValue = Text("", 590, 45, 270, 60, 30);
        _methodValue = Text("", 590, 95, 270, 60, 30);
        Add(_gameValue);
        Add(_methodValue);
        Add(Text("Ajuster l'incrément", 174, 180, 561, 76, 34));
        Add(Text("Ajuster le minuteur", 174, 269, 561, 76, 34));
        Add(Text("Ajuster les rencontres", 174, 361, 561, 76, 34));
        // Invisible buttons over the drawing: the pink bars, the icons and the cross.
        Tap(174, 180, 561, 76, async () => await AdjustIncrementAsync(), Add);
        Tap(174, 269, 561, 76, async () => await AdjustTimerAsync(), Add);
        Tap(174, 361, 561, 76, async () => await AdjustEncountersAsync(), Add);
        Tap(75, 495, 70, 70, async () => { await ResetAsync(); }, Add);
        Tap(140, 495, 85, 70, async () => await _page.Navigation.PushAsync(new PokedexEntryPage(DexCatalog.All, Math.Max(0, _hunt.Species - 1))), Add);
        Tap(775, 495, 85, 70, async () => await DeleteAsync(), Add);
        Tap(810, 25, 75, 75, HideAll, Add);
        Tap(39, 45, 820, 110, () => _page.ShowCreate(_hunt), Add);
    }

    private static bool IsFirstGeneration(string gameId) => gameId is "red" or "green" or "blue" or "yellow";

    private void BuildFound()
    {
        void Add(View view) { view.IsVisible = false; _foundViews.Add(view); }
        Add(Place(ShinyArt.Of("shiny_counter_found_panel.webp"), 0, 724, 899, 331));
        Add(Text("Félicitations !", 0, 748, 899, 60, 40, bold: true));
        Add(Text("Pokémon", 39, 811, 270, 50, 32));
        Add(Text("Rencontres", 39, 869, 270, 50, 32));
        Add(Text("Temps total", 39, 926, 270, 50, 32));
        _foundName = Text("", 590, 811, 270, 50, 32);
        _foundCount = Text("", 590, 869, 270, 50, 32);
        _foundTime = Text("", 590, 926, 270, 50, 32);
        Add(_foundName);
        Add(_foundCount);
        Add(_foundTime);
        Tap(815, 730, 70, 60, HideAll, Add);
        Tap(45, 960, 90, 90, async () => await EditDraftAsync(), Add);
        Tap(745, 955, 110, 95, async () => await CatchAsync(), Add);
    }

    private void Tap(double x, double y, double w, double h, Func<Task> action, Action<View> register)
    {
        var area = new BoxView { Color = Colors.Transparent, IsVisible = false };
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await action();
        area.GestureRecognizers.Add(tap);
        Place(area, x, y, w, h);
        register(area);
    }

    private void Tap(double x, double y, double w, double h, Action action, Action<View> register) =>
        Tap(x, y, w, h, () => { action(); return Task.CompletedTask; }, register);

    private void OpenOdds(string title)
    {
        HideAll();
        _panel.Children.Clear();
        var header = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        header.Add(ShinyUi.Txt(title, 19, bold: true));
        var close = new Button
        {
            Text = "✕",
            FontSize = 18,
            TextColor = Colors.White,
            BackgroundColor = Colors.Transparent,
            WidthRequest = 44,
            HeightRequest = 36,
            Padding = 0,
        };
        close.Clicked += (_, _) => HideAll();
        Grid.SetColumn(close, 1);
        header.Add(close);
        _panel.Add(header);
        _oddsBox.IsVisible = true;
    }

    private static View Row(string left, string right, bool bold = false)
    {
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        row.Add(ShinyUi.Txt(left, 18, bold: bold));
        var value = ShinyUi.Txt(right, 18, bold: bold, align: TextAlignment.End);
        Grid.SetColumn(value, 1);
        row.Add(value);
        return row;
    }

    private void ShowOdds()
    {
        OpenOdds("CHANCES CHROMATIQUES");
        _oddsOpen = true;
        if (IsFirstGeneration(_hunt.GameId))
        {
            var dv = ShinyUi.Txt("➜ Calculateur de DV", 18, Color.FromArgb("#ffd54a"), bold: true);
            var open = new TapGestureRecognizer();
            open.Tapped += (_, _) => ShowDv();
            dv.GestureRecognizers.Add(open);
            _panel.Add(dv);
            var note = ShinyUi.Txt("En 1re génération, aucun Pokémon n'est chromatique dans le jeu : ce sont les DV qui décident s'il le sera après un transfert vers Or, Argent ou Cristal.", 14, ShinyUi.Muted);
            note.LineBreakMode = LineBreakMode.WordWrap;
            _panel.Add(note);
        }
        if (Game is not { } game || Method is not { } method)
        {
            _panel.Add(ShinyUi.Txt("Le jeu ou la méthode de cette chasse n'existe plus.", 17, ShinyUi.Muted));
            return;
        }
        var odds = ShinyOdds.Compute(game, method, _hunt.Charm, _hunt.Choices, _hunt.Encounters);
        // The settings of the hunt that the card does not show (charm, sandwich, Pokédex level...).
        if (game is { HasCharm: true }) _panel.Add(Row("Charme Chroma", _hunt.Charm ? "Oui" : "Non"));
        foreach (var line in ShinyHuntText.OptionLines(method, _hunt.Choices))
            _panel.Add(Row(line.Label, line.Value));
        _panel.Add(new BoxView { HeightRequest = 2, Color = Colors.White, Opacity = 0.4 });
        _panel.Add(Row("Taux de base", odds.Base));
        _panel.Add(Row("Relances du Charme Chroma", odds.Fixed ? "—" : $"+{odds.CharmRolls}"));
        _panel.Add(Row("Relances de la méthode", odds.Fixed ? "—" : $"+{odds.MethodRolls}"));
        _panel.Add(new BoxView { HeightRequest = 2, Color = Colors.White, Opacity = 0.4 });
        _panel.Add(Row(ShinyOdds.Grows(method) ? "Taux actuel (selon la chaîne)" : "Taux actuel", odds.Current, bold: true));
        if (ShinyOdds.Grows(method))
            _panel.Add(Row("Taux au maximum de la chaîne", ShinyOdds.Compute(game, method, _hunt.Charm, _hunt.Choices, 100000).Current));
        if (_hunt.Encounters > 0)
            _panel.Add(Row("Chance de l'avoir déjà trouvé", $"{ShinyOdds.ChanceAfter(game, method, _hunt.Charm, _hunt.Choices, _hunt.Encounters):0.#} %"));
        _panel.Add(new BoxView { HeightRequest = 2, Color = Colors.White, Opacity = 0.4 });
        // Where the hunt stands against the usual milestones.
        foreach (var percent in new[] { 50, 90, 99 })
        {
            var needed = ShinyOdds.EncountersFor(game, method, _hunt.Charm, _hunt.Choices, percent);
            var leftToDo = needed - _hunt.Encounters;
            _panel.Add(Row($"{percent} % de chance", leftToDo > 0 ? $"{needed} rencontres (encore {leftToDo})" : $"{needed} rencontres (atteint)"));
        }
    }

    private void ShowDv()
    {
        HideAll();
        _dvBox.Refresh();
        _dvBox.IsVisible = true;
    }

    private void ShowCaught()
    {
        if (_draftName.Length == 0) _draftName = _hunt.Name;
        HideAll();
        _foundName.Text = _hunt.Name;
        _foundCount.Text = _hunt.Encounters.ToString();
        _foundTime.Text = ShinyUi.Duration(_hunt.TotalNowMs);
        foreach (var view in _foundViews) view.IsVisible = true;
    }

    private void ShowSettings()
    {
        HideAll();
        _gameValue.Text = Game?.Name ?? "?";
        _methodValue.Text = Method?.Name ?? "?";
        foreach (var view in _settingsViews) view.IsVisible = true;
    }

    private async Task EditDraftAsync()
    {
        var choice = await _page.ChooseAsync("Modifier les informations", "Jeu et méthode", "Temps total", "Rencontres", "Surnom", "Poké Ball", "Description");
        switch (choice)
        {
            case "Jeu et méthode":
                HideAll();
                _page.ShowCreate(_hunt);
                break;
            case "Temps total":
                await AdjustTimerAsync();
                ShowCaught();
                break;
            case "Rencontres":
                await AdjustEncountersAsync();
                ShowCaught();
                break;
            case "Surnom":
                var name = await _page.AskAsync("Surnom", "Comment s'appelle ce chromatique ?", _draftName, false);
                if (!string.IsNullOrWhiteSpace(name)) _draftName = name.Trim();
                break;
            case "Poké Ball":
                var ball = await BallPicker.ChooseAsync(_page, _draftBall);
                if (ball is { } id) _draftBall = id;
                break;
            case "Description":
                var text = await _page.AskAsync("Description", "Un petit mot sur cette capture.", _draftDescription, false);
                if (text is not null) _draftDescription = text.Trim();
                break;
        }
    }

    private async Task CatchAsync()
    {
        _page.Store.Catch(_hunt, string.IsNullOrWhiteSpace(_draftName) ? _hunt.Name : _draftName, _draftBall, _draftDescription);
        _changed();
    }

    private async Task AdjustIncrementAsync()
    {
        var text = await _page.AskAsync("Incrément", "Nombre ajouté à chaque rencontre.", _hunt.Increment.ToString(), true);
        if (!int.TryParse(text, out var value) || value is < 1 or > 9999) return;
        _hunt.Increment = value;
        _page.Store.Save();
    }

    private async Task AdjustTimerAsync()
    {
        var text = await _page.AskAsync("Minuteur", "Temps total de la chasse (h:mm:ss).", ShinyUi.Clock(_hunt.TotalNowMs), false);
        if (ShinyUi.ParseDuration(text) is not { } milliseconds) return;
        _hunt.Settle();
        _hunt.TotalMs = milliseconds;
        _page.Store.Save();
        Refresh();
    }

    private async Task AdjustEncountersAsync()
    {
        var text = await _page.AskAsync("Rencontres", "Nombre de rencontres.", _hunt.Encounters.ToString(), true);
        if (!int.TryParse(text, out var value) || value < 0) return;
        _hunt.Encounters = value;
        _page.Store.Save();
        Refresh();
    }

    private async Task DeleteAsync()
    {
        if (!await _page.ConfirmAsync("Supprimer la chasse ?", $"La chasse de {_hunt.Name} sera effacée, sans passer par la collection.", "Supprimer")) return;
        _page.Store.Remove(_hunt);
        _changed();
    }
}

/// <summary>Text lines about the settings of a hunt, shared by the counters and the collection.</summary>
internal static class ShinyHuntText
{
    public static IEnumerable<(string Label, string Value)> OptionLines(HuntMethod? method, IReadOnlyDictionary<string, int> choices)
    {
        if (method is null) yield break;
        foreach (var group in ShinyOdds.OptionsOf(method))
        {
            var index = Math.Clamp(choices.GetValueOrDefault(group.Id), 0, group.Choices.Length - 1);
            yield return (group.Label, group.Choices[index].Label);
        }
    }
}
