using Microsoft.Maui.Controls.Shapes;
using PKForge.App.Services;
using PKForge.Domain;
using PKHeX.Core;

namespace PKForge.App.Views;

/// <summary>One line of the Pokémon list.</summary>
internal sealed record SpeciesRow(int Id, string Name);

/// <summary>Picks a Poké Ball from the game's ball names.</summary>
internal static class BallPicker
{
    public static async Task<int?> ChooseAsync(ShinyHuntPage page, int current)
    {
        var names = new List<string>();
        var ids = new List<int>();
        for (var id = 1; id < page.Data.BallNames.Count; id++)
        {
            var name = page.Data.BallNames[id];
            if (name.Length == 0 || names.Contains(name)) continue;
            names.Add(name);
            ids.Add(id);
        }
        var shown = current > 0 ? $"Poké Ball (actuelle : {ShinyUi.BallName(page.Data, current)})" : "Poké Ball";
        var choice = await page.ChooseAsync(shown, [.. names]);
        var index = choice is null ? -1 : names.IndexOf(choice);
        return index >= 0 ? ids[index] : null;
    }
}

/// <summary>The bundled picture of a game, found through the profile screen's game icons.</summary>
internal static class GameIcons
{
    public static ImageSource? For(GameVersion version)
    {
        foreach (var region in ProfileCatalog.Regions)
        {
            foreach (var game in region.Games)
            {
                if (!game.Versions.Contains(version)) continue;
                var asset = ProfileCatalog.GameAsset(region.Id, game.Id);
                return ImageSource.FromStream(async _ => (Stream?)await FileSystem.OpenAppPackageFileAsync(asset));
            }
        }
        return null;
    }
}

/// <summary>A row of the Pokémon list of the menu: the name (green or red for the chosen game), the number and the shiny picture.</summary>
internal sealed class SpeciesCell : Border
{
    private static readonly Color Ink = Color.FromArgb("#1d2742");
    private readonly ShinyHuntPage _page;
    private readonly Func<int> _selected;
    private readonly Func<int, bool?> _available;
    private readonly Label _name = ShinyUi.Txt("", 21, Ink, bold: true);
    private readonly Label _number = ShinyUi.Txt("", 15, Color.FromArgb("#6a6f80"));
    private readonly SpriteImage _image = new() { HeightRequest = 62, WidthRequest = 66, HorizontalOptions = LayoutOptions.End };

    public SpeciesCell(ShinyHuntPage page, Action<int> picked, Func<int> selected, Func<int, bool?> available)
    {
        _page = page;
        _selected = selected;
        _available = available;
        StrokeThickness = 0;
        StrokeShape = new RoundRectangle { CornerRadius = 16 };
        Padding = new Thickness(16, 4, 10, 4);
        Margin = new Thickness(0, 3);
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        grid.Add(new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { _name, _number } });
        Grid.SetColumn(_image, 1);
        grid.Add(_image);
        Content = grid;
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (BindingContext is SpeciesRow row) picked(row.Id);
        };
        GestureRecognizers.Add(tap);
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (BindingContext is not SpeciesRow row) return;
        _name.Text = row.Name.ToUpperInvariant();
        // Green: the Pokémon exists in the chosen game; red: it cannot be met there.
        _name.TextColor = _available(row.Id) switch
        {
            true => Color.FromArgb("#1f9d4a"),
            false => Color.FromArgb("#d63c3c"),
            _ => Ink,
        };
        _number.Text = $"#{row.Id:000}";
        BackgroundColor = row.Id == _selected() ? Color.FromArgb("#ffd9e3") : Color.FromArgb("#f1f2f8");
        _image.ShowShiny(_page.Sprites, row.Id);
    }
}

/// <summary>
/// The menu that starts a hunt (or changes one): game, Pokémon, method and settings, in a white panel that does not fill the screen.
/// The games are shown by their covers, the methods by their little logos, and the Pokémon list is shown in the panel too.
/// </summary>
internal sealed class ShinyCreateDialog : ContentView
{
    private static readonly Color Ink = Color.FromArgb("#1d2742");
    private static readonly Color Grey = Color.FromArgb("#6a6f80");
    private static readonly Color Pink = Color.FromArgb("#ff5a76");

    // The games in rows, oldest first, like the profile menu (one row per family of games).
    private static readonly string[][] GameRows =
    [
        ["red", "green", "blue", "yellow"],
        ["gold", "silver", "crystal"],
        ["ruby", "sapphire", "emerald"],
        ["firered", "leafgreen"],
        ["diamond", "pearl", "platinum"],
        ["heartgold", "soulsilver"],
        ["black", "white", "black2", "white2"],
        ["x", "y"],
        ["oras-r", "oras-s"],
        ["sun", "moon", "ultrasun", "ultramoon"],
        ["lgp", "lge"],
        ["sword", "shield"],
        ["bd", "sp"],
        ["pla"],
        ["scarlet", "violet"],
        ["za"],
        ["go"],
    ];

    private static readonly string[] TabNames = ["Jeu", "Pokémon", "Méthode", "Réglages"];

    private readonly ShinyHuntPage _page;
    private readonly Hunt? _editing;
    private readonly ShinyCatch? _catch;
    private readonly bool _lockSpecies;
    private readonly Action _done;
    private readonly List<SpeciesRow> _species;
    private readonly double _panelWidth;
    private readonly double _scale;
    private readonly Label[] _tabs = new Label[4];
    private readonly BoxView[] _tabLines = new BoxView[4];
    private readonly ContentView _body = new() { SafeAreaEdges = SafeAreaEdges.None };
    private readonly Border _ok;
    private Label _preview = ShinyUi.Txt("", 16, Grey);

    private int _speciesId;
    private string? _gameId;
    private string? _methodId;
    private bool _charm;
    private Dictionary<string, int> _choices = new();
    private bool _byName;

    public ShinyCreateDialog(ShinyHuntPage page, Hunt? editing, Action done, ShinyCatch? caught = null, int startTab = -1)
    {
        _page = page;
        _editing = editing;
        _catch = caught;
        _lockSpecies = caught is { Species: > 0 };
        _done = done;
        SafeAreaEdges = SafeAreaEdges.None;
        _species = [.. Enumerable.Range(1, CryCatalog.LastSpecies)
            .Select(id => new SpeciesRow(id, ShinyUi.SpeciesName(page.Data, id)))
            .Where(row => !row.Name.StartsWith('#'))];
        if (editing is not null)
        {
            _speciesId = editing.Species;
            _gameId = editing.GameId;
            _methodId = editing.MethodId;
            _charm = editing.Charm;
            _choices = new Dictionary<string, int>(editing.Choices);
        }
        if (caught is not null)
        {
            _speciesId = caught.Species;
            _gameId = string.IsNullOrEmpty(caught.GameId) ? null : caught.GameId;
            _methodId = string.IsNullOrEmpty(caught.MethodId) ? null : caught.MethodId;
            _charm = caught.Charm;
            _choices = new Dictionary<string, int>(caught.Choices);
        }

        // The panel is 1000 x 1203.5 in the design; it takes the width of the screen but never more than its height.
        var display = DeviceDisplay.Current.MainDisplayInfo;
        var screenWidth = display.Width / display.Density;
        var screenHeight = display.Height / display.Density;
        _panelWidth = Math.Max(240, Math.Min(screenWidth - 36, (screenHeight - 90) / 1.2035));
        _scale = _panelWidth / 1000;

        var canvas = new DesignCanvas(1000, 1203.5)
        {
            WidthRequest = _panelWidth,
            HeightRequest = _panelWidth * 1.2035,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        canvas.Place(ShinyArt.Of("shiny_menu_panel.webp"), 0, 0, 1000, 1203.5);

        var tabs = new Grid { ColumnSpacing = 4 };
        for (var i = 0; i < _tabs.Length; i++)
        {
            tabs.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var index = i;
            var label = ShinyUi.Txt(TabNames[i], Math.Max(13, 44 * _scale), Grey, bold: true, align: TextAlignment.Center);
            var line = new BoxView { HeightRequest = 4, CornerRadius = 2, Color = Colors.Transparent };
            _tabs[i] = label;
            _tabLines[i] = line;
            var cell = new VerticalStackLayout { Spacing = 4, Children = { label, line } };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => { if (index != 1 || !_lockSpecies) ShowTab(index); };
            cell.GestureRecognizers.Add(tap);
            Grid.SetColumn(cell, i);
            tabs.Add(cell);
        }
        canvas.Place(tabs, 30, 24, 940, 84);
        canvas.Place(_body, 28, 120, 944, 890);
        canvas.Tap(425, 1055, 150, 140, _page.HideOverlay);

        var okLabel = ShinyUi.Txt("✓", Math.Max(20, 80 * _scale), Colors.White, bold: true, align: TextAlignment.Center);
        okLabel.VerticalTextAlignment = TextAlignment.Center;
        _ok = new Border
        {
            BackgroundColor = Pink,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 45 * _scale },
            Content = okLabel,
            IsVisible = false,
        };
        var create = new TapGestureRecognizer();
        create.Tapped += (_, _) => Create();
        _ok.GestureRecognizers.Add(create);
        canvas.Place(_ok, 790, 1088, 90, 90);

        var dim = new BoxView { Color = Color.FromArgb("#99000000") };
        var dimTap = new TapGestureRecognizer();
        dimTap.Tapped += (_, _) => _page.HideOverlay();
        dim.GestureRecognizers.Add(dimTap);
        Content = new Grid { SafeAreaEdges = SafeAreaEdges.None, Children = { dim, canvas } };
        LoadAvailability();
        ShowTab(startTab >= 0 ? startTab : editing is null ? 0 : 3);
    }

    private HuntGame? Game => _gameId is null ? null : ShinyOdds.Game(_gameId);

    private HuntMethod? Method => Game is { } game && _methodId is not null ? ShinyOdds.Method(game, _methodId) : null;

    private bool Ready => _speciesId > 0 && Method is not null;

    /// <summary>Whether the Pokémon exists in the chosen game; null while no game is chosen.</summary>
    private bool? AvailableInGame(int species) => _obtainable is { } set ? set.Contains(species) : null;

    private HashSet<int>? _obtainable;
    private int _tabIndex;

    /// <summary>Works out, in the background, which Pokémon can be obtained in the chosen game.</summary>
    private void LoadAvailability()
    {
        _obtainable = null;
        if (Game is not { CollectionOnly: false } game) return;
        var id = game.Id;
        _ = Task.Run(() =>
        {
            var set = ShinyAvailability.Get(_page.Encounters, game);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_gameId != id) return;
                _obtainable = set;
                if (_tabIndex == 1) ShowTab(1);
            });
        });
    }

    private void ShowTab(int index)
    {
        _tabIndex = index;
        for (var i = 0; i < _tabs.Length; i++)
        {
            _tabs[i].TextColor = i == index ? Pink : Grey;
            _tabLines[i].Color = i == index ? Pink : Colors.Transparent;
        }
        _body.Content = index switch
        {
            0 => BuildGames(),
            1 => BuildSpecies(),
            2 => BuildMethods(),
            _ => BuildSettings(),
        };
        _ok.IsVisible = Ready;
    }

    private static Border Field(View content) => new()
    {
        Stroke = Pink,
        StrokeThickness = 2,
        StrokeShape = new RoundRectangle { CornerRadius = 22 },
        Padding = new Thickness(14, 0),
        HeightRequest = 44,
        Content = content,
    };

    // ── Game ─────────────────────────────────────────────────────────────────

    private View BuildGames()
    {
        var cover = Math.Floor((944 * _scale - 3 * 10) / 4);
        var stack = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(0, 0, 0, 12) };
        foreach (var ids in GameRows)
        {
            var line = new HorizontalStackLayout { Spacing = 10, HorizontalOptions = LayoutOptions.Center };
            foreach (var id in ids)
            {
                if (ShinyOdds.Game(id) is not { } game || game.CollectionOnly && _catch is null) continue;
                var picture = new Image
                {
                    Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("shiny/game_" + id.Replace('-', '_') + ".webp").GetAwaiter().GetResult()),
                    Aspect = Aspect.AspectFit,
                    WidthRequest = cover,
                    HeightRequest = cover * 0.963,
                };
                var frame = new Border
                {
                    Stroke = Pink,
                    StrokeThickness = id == _gameId ? 4 : 0,
                    StrokeShape = new RoundRectangle { CornerRadius = 14 },
                    Padding = 0,
                    Content = picture,
                };
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) => PickGame(game.Id);
                frame.GestureRecognizers.Add(tap);
                line.Add(frame);
            }
            if (line.Count > 0) stack.Add(line);
        }
        return new ScrollView { SafeAreaEdges = SafeAreaEdges.None, Content = stack };
    }

    private void PickGame(string id)
    {
        _gameId = id;
        var game = Game;
        // A method the new game does not have is dropped; so is a charm it cannot use.
        if (game is not null && ShinyOdds.Method(game, _methodId ?? "") is null)
        {
            _methodId = null;
            _choices = new();
        }
        if (game is not null && !game.HasCharm) _charm = false;
        LoadAvailability();
        ShowTab(_speciesId == 0 ? 1 : _methodId is null ? 2 : 3);
    }

    // ── Pokémon ──────────────────────────────────────────────────────────────

    private View BuildSpecies()
    {
        var query = new Entry
        {
            Placeholder = "Rechercher…",
            FontFamily = ShinyUi.FontName,
            TextColor = Ink,
            PlaceholderColor = Grey,
            BackgroundColor = Colors.Transparent,
        };
        var list = new CollectionView
        {
            SelectionMode = SelectionMode.None,
            ItemTemplate = new DataTemplate(() => new SpeciesCell(_page, PickSpecies, () => _speciesId, AvailableInGame)),
            ItemsSource = SpeciesList(""),
        };
        query.TextChanged += (_, _) => list.ItemsSource = SpeciesList(query.Text);
        var sort = new Button { Text = _byName ? "A–Z" : "N°", FontFamily = ShinyUi.FontName, FontSize = 15, TextColor = Colors.White, BackgroundColor = Pink, CornerRadius = 20, HeightRequest = 40, Padding = new Thickness(14, 0) };
        sort.Clicked += (_, _) =>
        {
            _byName = !_byName;
            sort.Text = _byName ? "A–Z" : "N°";
            list.ItemsSource = SpeciesList(query.Text);
        };
        var shuffle = new Button { Text = "Au hasard", FontFamily = ShinyUi.FontName, FontSize = 15, TextColor = Colors.White, BackgroundColor = Pink, CornerRadius = 20, HeightRequest = 40, Padding = new Thickness(14, 0) };
        shuffle.Clicked += (_, _) => PickSpecies(_species[System.Random.Shared.Next(_species.Count)].Id);

        var tools = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 0, 0, 8) };
        tools.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        tools.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        tools.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        tools.Add(Field(query));
        Grid.SetColumn(sort, 1);
        tools.Add(sort);
        Grid.SetColumn(shuffle, 2);
        tools.Add(shuffle);

        var grid = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        grid.Add(tools);
        Grid.SetRow(list, 1);
        grid.Add(list);
        return grid;
    }

    private List<SpeciesRow> SpeciesList(string? text)
    {
        IEnumerable<SpeciesRow> rows = _species;
        var query = text?.Trim() ?? "";
        if (query.Length > 0)
            rows = rows.Where(r => TextFold.Has(r.Name, query)
                                   || r.Id.ToString().Contains(query, StringComparison.Ordinal));
        if (_byName) rows = rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
        return [.. rows];
    }

    private void PickSpecies(int id)
    {
        _speciesId = id;
        ShowTab(_gameId is null ? 0 : _methodId is null ? 2 : 3);
    }

    // ── Method ───────────────────────────────────────────────────────────────

    private View BuildMethods()
    {
        if (Game is not { } game)
            return ShinyUi.Txt("Choisis d'abord un jeu : les méthodes dépendent du jeu.", 18, Grey, align: TextAlignment.Center);
        var stack = new VerticalStackLayout { Spacing = 8, Padding = new Thickness(0, 0, 0, 12) };
        foreach (var method in game.Methods)
        {
            var current = method;
            var icon = new Image
            {
                Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("shiny/method_" + current.Id + ".png").GetAwaiter().GetResult()),
                WidthRequest = 52,
                HeightRequest = 52,
                VerticalOptions = LayoutOptions.Center,
            };
            var texts = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center };
            texts.Add(ShinyUi.Txt(method.Name, 20, Ink, bold: true));
            texts.Add(ShinyUi.Txt($"Taux : {ShinyOdds.Compute(game, method, false, new Dictionary<string, int>()).Current}", 14, Grey));
            var row = new Grid { ColumnSpacing = 14, ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
            row.Add(icon);
            Grid.SetColumn(texts, 1);
            row.Add(texts);
            var card = new Border
            {
                BackgroundColor = method.Id == _methodId ? Color.FromArgb("#ffd9e3") : Color.FromArgb("#f1f2f8"),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 16 },
                Padding = new Thickness(12, 8),
                Content = row,
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => PickMethod(current);
            card.GestureRecognizers.Add(tap);
            stack.Add(card);
        }
        return new ScrollView { SafeAreaEdges = SafeAreaEdges.None, Content = stack };
    }

    private void PickMethod(HuntMethod method)
    {
        if (_methodId != method.Id) _choices = new();
        _methodId = method.Id;
        ShowTab(_speciesId == 0 ? 1 : 3);
    }

    // ── Settings ─────────────────────────────────────────────────────────────

    private View BuildSettings()
    {
        if (Method is not { } method || Game is not { } game)
            return ShinyUi.Txt("Choisis un jeu et une méthode pour régler la chasse.", 18, Grey, align: TextAlignment.Center);

        _preview = ShinyUi.Txt("", 16, Ink, bold: true);
        var stack = new VerticalStackLayout { Spacing = 16, Padding = new Thickness(0, 0, 0, 24) };
        var species = _speciesId > 0 ? ShinyUi.SpeciesName(_page.Data, _speciesId) : "Pokémon à choisir";
        stack.Add(ShinyUi.Txt($"{species} · {game.Name} · {method.Name}", 16, Grey));
        if (game.HasCharm && method.CharmApplies)
        {
            var toggle = new Switch { IsToggled = _charm, OnColor = Pink, VerticalOptions = LayoutOptions.Center };
            toggle.Toggled += (_, args) =>
            {
                _charm = args.Value;
                UpdatePreview();
            };
            var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            row.Add(ShinyUi.Txt("Charme Chroma", 20, Ink));
            Grid.SetColumn(toggle, 1);
            row.Add(toggle);
            stack.Add(row);
        }
        foreach (var group in ShinyOdds.OptionsOf(method))
        {
            stack.Add(ShinyUi.Txt(group.Label, 20, Ink));
            var chips = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
            var buttons = new List<Button>();
            for (var i = 0; i < group.Choices.Length; i++)
            {
                var index = i;
                var chip = new Button
                {
                    Text = group.Choices[i].Label,
                    FontFamily = ShinyUi.FontName,
                    FontSize = 16,
                    CornerRadius = 18,
                    HeightRequest = 38,
                    Padding = new Thickness(16, 0),
                    Margin = new Thickness(0, 0, 8, 8),
                };
                chip.Clicked += (_, _) =>
                {
                    _choices[group.Id] = index;
                    Highlight(buttons, index);
                    UpdatePreview();
                };
                buttons.Add(chip);
                chips.Add(chip);
            }
            Highlight(buttons, Math.Clamp(_choices.GetValueOrDefault(group.Id), 0, group.Choices.Length - 1));
            stack.Add(chips);
        }
        stack.Add(_preview);
        UpdatePreview();
        return new ScrollView { SafeAreaEdges = SafeAreaEdges.None, Content = stack };
    }

    private static void Highlight(List<Button> chips, int selected)
    {
        for (var i = 0; i < chips.Count; i++)
        {
            chips[i].BackgroundColor = i == selected ? Pink : Color.FromArgb("#eceef5");
            chips[i].TextColor = i == selected ? Colors.White : Ink;
        }
    }

    private void UpdatePreview()
    {
        if (Game is not { } game || Method is not { } method) return;
        var odds = ShinyOdds.Compute(game, method, _charm, _choices);
        _preview.Text = ShinyOdds.Grows(method)
            ? $"Taux au départ : {odds.Current}  ·  au maximum : {ShinyOdds.Compute(game, method, _charm, _choices, 100000).Current}"
            : $"Taux actuel : {odds.Current}";
    }

    // ── Create ───────────────────────────────────────────────────────────────

    private void Create()
    {
        if (!Ready || _gameId is null || _methodId is null) return;
        var name = ShinyUi.SpeciesName(_page.Data, _speciesId);
        if (_catch is { } caught)
        {
            if (caught.Species != _speciesId && (caught.Name.Length == 0 || caught.Species == 0)) caught.Name = name;
            caught.Species = _speciesId;
            caught.GameId = _gameId;
            caught.MethodId = _methodId;
            caught.Charm = _charm;
            caught.Choices = new Dictionary<string, int>(_choices);
        }
        else if (_editing is { } hunt)
        {
            hunt.Settle();
            if (hunt.Species != _speciesId) hunt.Name = name;
            hunt.Species = _speciesId;
            hunt.GameId = _gameId;
            hunt.MethodId = _methodId;
            hunt.Charm = _charm;
            hunt.Choices = new Dictionary<string, int>(_choices);
            _page.Store.Save();
        }
        else
        {
            _page.Store.Add(new Hunt
            {
                Species = _speciesId,
                Name = name,
                GameId = _gameId,
                MethodId = _methodId,
                Charm = _charm,
                Choices = new Dictionary<string, int>(_choices),
            });
        }
        _done();
    }
}
