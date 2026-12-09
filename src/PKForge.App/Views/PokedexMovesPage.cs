using PKForge.App.Services;

namespace PKForge.App.Views;

/// <summary>"Capacités apprises": what a Pokémon learns, by way of learning and generation, with a search and a sheet for each move.</summary>
/// <summary>The choices made on the moves page (way of learning, generation, search...), kept by the team builder while a team is open.</summary>
public sealed class MovesFilter
{
    public string Method { get; set; } = "level-up";
    public int Generation { get; set; }
    public string Search { get; set; } = "";
    public int Type { get; set; } = -1;
    public int Category { get; set; }
    public bool? Registered { get; set; }
    public bool Used { get; set; }
}

public sealed class PokedexMovesPage : ContentPage
{
    private readonly MovesFilter? _remember;
    private bool _restore;
    private static readonly Color Red = Color.FromArgb("#EA4A67");
    private static readonly Color Pink = Color.FromArgb("#E9B5B5");
    private static readonly Color Ink = Color.FromArgb("#2B3A42");

    private static readonly string[] TypeFiles =
    [
        "normal", "fighting", "flying", "poison", "ground", "rock", "bug", "ghost", "steel",
        "fire", "water", "grass", "electric", "psychic", "ice", "dragon", "dark", "fairy",
    ];

    private static readonly string[] TypeLabels =
    [
        "Normal", "Combat", "Vol", "Poison", "Sol", "Roche", "Insecte", "Spectre", "Acier",
        "Feu", "Eau", "Plante", "Électrik", "Psy", "Glace", "Dragon", "Ténèbres", "Fée",
    ];

    private static readonly (string Key, string Label)[] Methods =
    [("level-up", "Par montée en niveau"), ("machine", "Par CT / CS"), ("egg", "Par œuf"), ("tutor", "Par tuteur")];

    private static readonly string[] Roman = ["", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX"];
    private static readonly string[] CategoryFiles = ["", "status", "physical", "special"];

    private readonly int _pokemonId;
    private readonly int _species;
    private readonly Func<int, HashSet<int>>? _known;
    private HashSet<int> _knownMoves = [];
    private bool? _registered;
    private readonly string _name;
    private List<LearnEntry> _learnset = [];
    private string _method = "level-up";
    private int _generation;
    private string _search = "";
    private int _type = -1;
    private int _category;
    private bool _searchOpen;

    private readonly Label _status = new() { FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Colors.White, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(0, 24) };
    private readonly VerticalStackLayout _rows = new() { Spacing = 10, Padding = new Thickness(18, 0, 18, 150) };
    private readonly VerticalStackLayout _searchBox = new() { IsVisible = false, Spacing = 10, Padding = new Thickness(16) };
    private readonly Label _methodPill;
    private readonly Label _generationPill;
    private readonly Grid _sheet = new() { IsVisible = false };

    private readonly Action<int>? _pick;

    /// <param name="pick">When set the page is a chooser (team builder): a tap on a move hands its id back and closes; the background is the team one.</param>
    public PokedexMovesPage(int pokemonId, string name, int species, Func<int, HashSet<int>>? known = null, Action<int>? pick = null, MovesFilter? remember = null)
    {
        _pick = pick;
        _remember = remember;
        if (remember is { Used: true })
        {
            _method = remember.Method;
            _search = remember.Search;
            _type = remember.Type;
            _category = remember.Category;
            _registered = remember.Registered;
            _restore = true;
        }
        _pokemonId = pokemonId;
        _species = species;
        _known = known;
        _name = name;
        NavigationPage.SetHasNavigationBar(this, false);
        SafeAreaEdges = SafeAreaEdges.None; // go all the way under the status bar
        BackgroundColor = Color.FromArgb(pick is null ? "#E5435F" : "#27D3E0");

        _methodPill = PillLabel(Methods[0].Label);
        _generationPill = PillLabel("Génération");
        TapOn(_methodPill, PickMethod);
        TapOn(_generationPill, PickGeneration);

        var title = new HorizontalStackLayout
        {
            Spacing = 12, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 46, 0, 22),
            Children =
            {
                Icon("icon_moves.png", 34),
                new Label { Text = $"Capacités apprises · {name}", FontFamily = ShinyUi.FontName, FontSize = 22, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center },
            },
        };

        var pills = new Grid { ColumnSpacing = 14, Margin = new Thickness(18, 0, 18, 14), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        pills.Add(_methodPill, 0);
        pills.Add(_generationPill, 1);

        var searchHeader = new Border
        {
            BackgroundColor = Red, StrokeThickness = 0, HeightRequest = 46, Margin = new Thickness(14, 0),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 20 },
            Content = new Label { Text = "Recherche", FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
        };
        TapOn(searchHeader, () => { _searchOpen = !_searchOpen; BuildSearch(); });
        var searchCard = new Border
        {
            BackgroundColor = Colors.White, StrokeThickness = 0, Margin = new Thickness(14, 6, 14, 12), Content = _searchBox, IsVisible = false,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 22 },
        };
        _searchBox.BindingContext = searchCard;

        var content = new VerticalStackLayout { Children = { title, pills, searchHeader, searchCard, _status, _rows } };
        var scroll = new ScrollView { SafeAreaEdges = SafeAreaEdges.None, Content = content };
        var root = new Grid { SafeAreaEdges = SafeAreaEdges.None };
        root.Add(new Image { Source = pick is null ? Asset("pokedex_pattern_background.webp") : ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("rotomphone/team/team_grid_background.jpg").GetAwaiter().GetResult()), Aspect = Aspect.AspectFill });
        root.Add(scroll);

        var exit = new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("rotomphone/shell/menu_close_button.png").GetAwaiter().GetResult()), HeightRequest = 78, VerticalOptions = LayoutOptions.End, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 0, 18) };
        TapOn(exit, () => _ = Navigation.PopAsync());
        root.Add(exit);
        root.Add(_sheet);
        Content = root;

        BuildSearch();
        _ = LoadAsync();
    }

    private static ImageSource Asset(string file) =>
        ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync($"rotomphone/pokedex/{file}").GetAwaiter().GetResult());

    private static Image Icon(string file, double size) => new() { Source = Asset(file), WidthRequest = size, HeightRequest = size, VerticalOptions = LayoutOptions.Center };

    private static Label PillLabel(string text) => new()
    {
        Text = text, FontFamily = ShinyUi.FontName, FontSize = 17, TextColor = Colors.White, BackgroundColor = Pink, HeightRequest = 48,
        HorizontalTextAlignment = TextAlignment.Center, VerticalTextAlignment = TextAlignment.Center, Padding = new Thickness(10, 0),
    };

    private static void TapOn(View view, Action tapped)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => tapped();
        view.GestureRecognizers.Add(tap);
    }

    private async Task LoadAsync()
    {
        _status.Text = "Chargement…";
        var table = await DexMoves.TableAsync();
        var learnset = await DexMoves.LearnsetAsync(_pokemonId);
        if (table is null || learnset is null)
        {
            _status.Text = "Indisponible hors connexion. Les capacités seront enregistrées dès que le téléphone sera en ligne.";
            return;
        }
        _learnset = learnset;
        if (_known is not null) _knownMoves = await Task.Run(() => _known(_species));
        SetMethod(_method);
    }

    private void SetMethod(string method)
    {
        var wanted = _restore && _remember is { Generation: > 0 } ? _remember.Generation : 0;
        _restore = false;
        _method = method;
        _methodPill.Text = Methods.First(m => m.Key == method).Label;
        var generations = _learnset.Where(l => l.Method == method).Select(l => l.Generation).Distinct().OrderBy(g => g).ToList();
        _generation = generations.Count > 0 ? (generations.Contains(wanted) ? wanted : generations[^1]) : 0;
        Refresh();
    }

    private async void PickMethod()
    {
        var choice = await DisplayActionSheetAsync("Façon d'apprendre", "Annuler", null, Methods.Select(m => m.Label).ToArray());
        var picked = Methods.FirstOrDefault(m => m.Label == choice);
        if (picked.Key is not null) SetMethod(picked.Key);
    }

    private async void PickGeneration()
    {
        var generations = _learnset.Where(l => l.Method == _method).Select(l => l.Generation).Distinct().OrderBy(g => g).ToList();
        if (generations.Count == 0) return;
        var labels = generations.Select(g => "Génération " + Roman[g]).ToArray();
        var choice = await DisplayActionSheetAsync("Génération", "Annuler", null, labels);
        var at = Array.IndexOf(labels, choice);
        if (at < 0) return;
        _generation = generations[at];
        Refresh();
    }

    private void BuildSearch()
    {
        ((Border)_searchBox.BindingContext).IsVisible = _searchOpen;
        _searchBox.IsVisible = _searchOpen;
        _searchBox.Children.Clear();
        _searchBox.Add(SearchRow("Nom de la capacité", _search.Length > 0 ? _search : null, async () =>
        {
            var text = await DisplayPromptAsync("Nom de la capacité", "Une partie du nom :", "OK", "Annuler", initialValue: _search);
            if (text is null) return;
            _search = text.Trim();
            BuildSearch();
            Refresh();
        }, () => { _search = ""; BuildSearch(); Refresh(); }));
        _searchBox.Add(SearchRow("Enregistré ?", _registered is { } reg ? (reg ? "Oui" : "Non") : null, async () =>
        {
            var choice = await DisplayActionSheetAsync("Enregistré ?", "Annuler", null, "Oui", "Non");
            if (choice is not ("Oui" or "Non")) return;
            _registered = choice == "Oui";
            BuildSearch();
            Refresh();
        }, () => { _registered = null; BuildSearch(); Refresh(); }));
        _searchBox.Add(SearchRow("Type", _type >= 0 ? TypeLabels[_type] : null, async () =>
        {
            var choice = await DisplayActionSheetAsync("Type", "Annuler", null, TypeLabels);
            var at = Array.IndexOf(TypeLabels, choice);
            if (at < 0) return;
            _type = at;
            BuildSearch();
            Refresh();
        }, () => { _type = -1; BuildSearch(); Refresh(); }));
        string[] categories = ["Physique", "Spéciale", "Statut"];
        _searchBox.Add(SearchRow("Catégorie", _category > 0 ? categories[_category == 2 ? 0 : _category == 3 ? 1 : 2] : null, async () =>
        {
            var choice = await DisplayActionSheetAsync("Catégorie", "Annuler", null, categories);
            _category = choice == "Physique" ? 2 : choice == "Spéciale" ? 3 : choice == "Statut" ? 1 : _category;
            BuildSearch();
            Refresh();
        }, () => { _category = 0; BuildSearch(); Refresh(); }));
    }

    private static View SearchRow(string label, string? value, Action open, Action clear)
    {
        var left = new Border
        {
            BackgroundColor = Red, StrokeThickness = 0, WidthRequest = 150, HeightRequest = 40,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(20, 0, 20, 0) },
            Content = new Label { Text = label, FontFamily = ShinyUi.FontName, FontSize = 14, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
        };
        var text = new Label { Text = value ?? "—", FontFamily = ShinyUi.FontName, FontSize = 15, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center };
        var cross = new Image { Source = Asset("icon_close_red.png"), WidthRequest = 26, HeightRequest = 26, IsVisible = value is not null, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(6, 0) };
        TapOn(cross, clear);
        var inner = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, Padding = new Thickness(14, 0, 4, 0) };
        inner.Add(text, 0);
        inner.Add(cross, 1);
        var right = new Border
        {
            BackgroundColor = Pink, StrokeThickness = 0, HeightRequest = 40,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(0, 20, 0, 20) },
            Content = inner,
        };
        TapOn(left, open);
        TapOn(right, open);
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
        row.Add(left, 0);
        row.Add(right, 1);
        return row;
    }

    private void Refresh()
    {
        if (_remember is not null)
        {
            _remember.Used = true;
            _remember.Method = _method;
            _remember.Generation = _generation;
            _remember.Search = _search;
            _remember.Type = _type;
            _remember.Category = _category;
            _remember.Registered = _registered;
        }
        _rows.Children.Clear();
        _generationPill.Text = _generation > 0 ? "Génération " + Roman[_generation] : "Génération";
        var items = _learnset.Where(l => l.Method == _method && l.Generation == _generation)
            .Select(l => (Entry: l, Move: DexMoves.Move(l.MoveId)))
            .Where(x => x.Move is not null)
            .Where(x => _search.Length == 0 || x.Move!.NameFr.Contains(_search, StringComparison.OrdinalIgnoreCase))
            .Where(x => _registered is not { } wanted || _knownMoves.Contains(x.Move!.Id) == wanted)
            .Where(x => _type < 0 || x.Move!.Type == _type)
            .Where(x => _category == 0 || x.Move!.Category == _category)
            .OrderBy(x => _method == "level-up" ? x.Entry.Level : 0)
            .ThenBy(x => x.Move!.NameFr, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        _status.Text = items.Count == 0 ? "Aucune capacité." : "";
        foreach (var (entry, move) in items)
        {
            var m = move!;
            var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 0), ColumnDefinitions = { new ColumnDefinition(30), new ColumnDefinition(54), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) } };
            if (_knownMoves.Contains(m.Id))
                grid.Add(new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("rotomphone/balls/ball_poke.png").GetAwaiter().GetResult()), WidthRequest = 26, HeightRequest = 26, VerticalOptions = LayoutOptions.Center }, 0);
            grid.Add(new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync($"rotomphone/shell/home_type_{TypeFiles[m.Type]}.png").GetAwaiter().GetResult()), WidthRequest = 44, HeightRequest = 44, VerticalOptions = LayoutOptions.Center }, 1);
            grid.Add(new Label { Text = m.NameFr, FontFamily = ShinyUi.FontName, FontSize = 19, TextColor = Ink, VerticalOptions = LayoutOptions.Center }, 2);
            if (_method == "level-up") grid.Add(new Label { Text = entry.Level > 0 ? $"N. {entry.Level}" : "—", FontFamily = ShinyUi.FontName, FontSize = 16, TextColor = Red, VerticalOptions = LayoutOptions.Center }, 3);
            if (m.Category is >= 1 and <= 3)
                grid.Add(new Image { Source = Asset($"move_category_{CategoryFiles[m.Category]}.png"), WidthRequest = 66, HeightRequest = 32, VerticalOptions = LayoutOptions.Center }, 4);
            var row = new Border
            {
                BackgroundColor = Colors.White, StrokeThickness = 0, HeightRequest = 62,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 31 },
                Content = grid,
            };
            TapOn(row, () =>
            {
                if (_pick is { } pick) { pick(m.Id); _ = Navigation.PopAsync(); }
                else ShowSheet(m);
            });
            _rows.Add(row);
        }
    }

    private async void ShowSheet(MoveInfo move)
    {
        string[] categoryNames = ["", "Statut", "Physique", "Spéciale"];
        var description = new Label { Text = "…", FontFamily = ShinyUi.FontName, FontSize = 17, TextColor = Ink, Padding = new Thickness(16, 12) };
        View Box(string text) => new Border
        {
            BackgroundColor = Color.FromArgb("#EEEEEA"), StrokeThickness = 0, HeightRequest = 56,
            Content = new Label { Text = text, FontFamily = ShinyUi.FontName, FontSize = 17, TextColor = Red, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
        };
        var typeRow = new HorizontalStackLayout
        {
            Spacing = 12, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 14),
            Children =
            {
                new Label { Text = "Type", FontFamily = ShinyUi.FontName, FontSize = 17, TextColor = Red, VerticalOptions = LayoutOptions.Center },
                new Image { Source = Asset($"type_pill_{TypeFiles[move.Type]}.png"), HeightRequest = 34 },
                new Label { Text = "Catégorie", FontFamily = ShinyUi.FontName, FontSize = 17, TextColor = Red, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(12, 0, 0, 0) },
            },
        };
        if (move.Category is >= 1 and <= 3) typeRow.Add(new Image { Source = Asset($"move_category_{CategoryFiles[move.Category]}.png"), WidthRequest = 66, HeightRequest = 32 });
        else typeRow.Add(new Label { Text = categoryNames[0], TextColor = Red });

        var stats = new Grid { ColumnSpacing = 6, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        stats.Add(Box(move.Power > 0 ? $"Puissance: {move.Power}" : "Puissance: —"), 0);
        stats.Add(Box(move.Accuracy > 0 ? $"Précision: {move.Accuracy}%" : "Précision: —"), 1);
        stats.Add(Box($"PP: {move.Pp}"), 2);

        var search = new Button { Text = "Chercher dans mes boîtes", FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Red, BackgroundColor = Colors.White, BorderColor = Red, BorderWidth = 3, CornerRadius = 26, HeightRequest = 54, Margin = new Thickness(0, 14, 0, 0) };
        search.Clicked += (_, _) =>
        {
            _sheet.IsVisible = false;
            var id = move.Id;
            BoxFinder.InBoxes?.Invoke(pk => pk.Move1 == id || pk.Move2 == id || pk.Move3 == id || pk.Move4 == id, move.NameFr);
        };

        var close = new Image { Source = Asset("icon_close_red.png"), WidthRequest = 36, HeightRequest = 36, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 14, 0) };
        TapOn(close, () => _sheet.IsVisible = false);
        var header = new Grid { BackgroundColor = Red, HeightRequest = 64 };
        header.Add(new Label { Text = move.NameFr, FontFamily = ShinyUi.FontName, FontSize = 24, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center });
        header.Add(close);

        var panel = new VerticalStackLayout
        {
            BackgroundColor = Colors.White, VerticalOptions = LayoutOptions.End, Spacing = 6,
            Children = { header, new VerticalStackLayout { Padding = new Thickness(14, 0, 14, 24), Children = { typeRow, new Border { BackgroundColor = Color.FromArgb("#EEEEEA"), StrokeThickness = 0, Content = description }, new BoxView { HeightRequest = 6, Color = Colors.Transparent }, stats, search } } },
        };
        panel.GestureRecognizers.Add(new TapGestureRecognizer());
        _sheet.Children.Clear();
        _sheet.BackgroundColor = Color.FromArgb("#66000000");
        var dismiss = new TapGestureRecognizer();
        dismiss.Tapped += (_, _) => _sheet.IsVisible = false;
        _sheet.GestureRecognizers.Clear();
        _sheet.GestureRecognizers.Add(dismiss);
        _sheet.Add(panel);
        _sheet.IsVisible = true;
        description.Text = await DexMoves.DescriptionAsync(move.Id) ?? "Description indisponible hors connexion.";
    }
}
