using PKForge.App.Services;

namespace PKForge.App.Views;

/// <summary>"Autres Dex": every move or ability in a list, with a game filter, a search and a sheet for each entry.</summary>
public sealed class OtherDexPage : ContentPage
{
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

    private static readonly string[] CategoryFiles = ["", "status", "physical", "special"];

    /// <summary>The game filters of the design: the stamps of each game and the generation it belongs to.</summary>
    private static readonly (string[] Stamps, int Generation)[] Games =
    [
        (["letsgo_pikachu", "letsgo_evolie"], 7), (["epee", "bouclier"], 8), (["diamant_etincelant", "perle_scintillante"], 8),
        (["legends_arceus"], 8), (["ecarlate", "violet"], 9), (["legends_za"], 9),
    ];

    private readonly Func<(HashSet<int> Moves, HashSet<int> Abilities)>? _known;
    private HashSet<int> _knownMoves = [];
    private HashSet<int> _knownAbilities = [];
    private bool _abilities;
    private int _game = -1;
    private string _search = "";
    private bool? _registered;
    private int _type = -1;
    private int _category;
    private bool _searchOpen;
    private List<AbilityInfo> _abilityList = [];

    private readonly Label _status = new() { FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Colors.White, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(0, 24) };
    private readonly CollectionView _list = new() { SelectionMode = SelectionMode.None, Margin = new Thickness(18, 0), ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 10 }, Footer = new BoxView { HeightRequest = 130, Color = Colors.Transparent } };
    private static readonly Dictionary<string, ImageSource> Sources = [];
    private readonly VerticalStackLayout _searchBox = new() { IsVisible = false, Spacing = 10, Padding = new Thickness(16) };
    private readonly Border _searchCard;
    private readonly Label _kindPill;
    private readonly Grid _gamePill;
    private readonly Grid _overlay = new() { IsVisible = false };

    public OtherDexPage(Func<(HashSet<int> Moves, HashSet<int> Abilities)>? known)
    {
        _known = known;
        NavigationPage.SetHasNavigationBar(this, false);
        SafeAreaEdges = SafeAreaEdges.None; // go all the way under the status bar
        BackgroundColor = Color.FromArgb("#E5435F");

        _kindPill = PillLabel("Capacités");
        _gamePill = new Grid { BackgroundColor = Pink, HeightRequest = 48 };
        SetGamePill();
        TapOn(_kindPill, PickKind);
        TapOn(_gamePill, PickGame);

        var title = new HorizontalStackLayout
        {
            Spacing = 12, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 46, 0, 22),
            Children = { new Label { Text = "Autres Dex", FontFamily = ShinyUi.FontName, FontSize = 26, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center } },
        };
        var pills = new Grid { ColumnSpacing = 14, Margin = new Thickness(18, 0, 18, 14), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        pills.Add(_kindPill, 0);
        pills.Add(_gamePill, 1);

        var searchHeader = new Border
        {
            BackgroundColor = Red, StrokeThickness = 0, HeightRequest = 46, Margin = new Thickness(14, 0),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 20 },
            Content = new Label { Text = "Recherche", FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
        };
        TapOn(searchHeader, () => { _searchOpen = !_searchOpen; BuildSearch(); });
        _searchCard = new Border
        {
            BackgroundColor = Colors.White, StrokeThickness = 0, Margin = new Thickness(14, 6, 14, 12), Content = _searchBox, IsVisible = false,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 22 },
        };

        _list.ItemTemplate = new DataTemplate(BuildRow);
        var content = new VerticalStackLayout { Children = { title, pills, searchHeader, _searchCard, _status } };
        var body = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        body.Add(content, 0, 0);
        body.Add(_list, 0, 1);
        var root = new Grid { SafeAreaEdges = SafeAreaEdges.None };
        root.Add(new Image { Source = Asset("pokedex_pattern_background.webp"), Aspect = Aspect.AspectFill });
        root.Add(body);
        var exit = new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("rotomphone/shell/menu_close_button.png").GetAwaiter().GetResult()), HeightRequest = 78, VerticalOptions = LayoutOptions.End, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 0, 18) };
        TapOn(exit, () => _ = Navigation.PopAsync());
        root.Add(exit);
        root.Add(_overlay);
        Content = root;

        BuildSearch();
        _ = LoadAsync();
    }

    private static ImageSource Asset(string file) =>
        ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync($"rotomphone/pokedex/{file}").GetAwaiter().GetResult());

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
        var moves = await DexMoves.TableAsync();
        var abilities = await DexAbilities.AllAsync();
        if (moves is null || abilities is null)
        {
            _status.Text = "Indisponible hors connexion. Les listes seront chargées dès que le téléphone sera en ligne.";
            return;
        }
        _abilityList = abilities;
        if (_known is not null)
        {
            var (m, a) = await Task.Run(_known);
            _knownMoves = m;
            _knownAbilities = a;
        }
        Refresh();
    }

    // The little white choices of the design: "Capacités" / "Talents", and the games with their stamps.
    private void ShowChoices(IReadOnlyList<View> choices, IReadOnlyList<Action> picks)
    {
        var list = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(26, 24) };
        for (var i = 0; i < choices.Count; i++)
        {
            var pick = picks[i];
            var pill = new Border
            {
                BackgroundColor = Colors.White, StrokeThickness = 0, HeightRequest = 60,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 30 },
                Content = choices[i],
            };
            TapOn(pill, () => { _overlay.IsVisible = false; pick(); });
            list.Add(pill);
        }
        _overlay.Children.Clear();
        _overlay.BackgroundColor = Color.FromArgb("#99000000");
        _overlay.GestureRecognizers.Clear();
        TapOn(_overlay, () => _overlay.IsVisible = false);
        _overlay.Add(new ScrollView { Content = list, VerticalOptions = LayoutOptions.Center, MaximumHeightRequest = 640 });
        _overlay.IsVisible = true;
    }

    private static View TextChoice(string text) => new Label { Text = text, FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Ink, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };

    private static View StampChoice(string[] stamps)
    {
        var row = new HorizontalStackLayout { Spacing = 18, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        foreach (var stamp in stamps)
            row.Add(new Image { Source = Asset($"stamp_{stamp}.png"), HeightRequest = 44, WidthRequest = 44 });
        return row;
    }

    private void SetGamePill()
    {
        _gamePill.Children.Clear();
        _gamePill.Add(_game < 0 ? new Label { Text = "Tous", FontFamily = ShinyUi.FontName, FontSize = 17, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center } : StampChoice(Games[_game].Stamps));
    }

    private void PickKind() =>
        ShowChoices([TextChoice("Capacités"), TextChoice("Talents")], [() => SetKind(false), () => SetKind(true)]);

    private void SetKind(bool abilities)
    {
        _abilities = abilities;
        _kindPill.Text = abilities ? "Talents" : "Capacités";
        _type = -1;
        _category = 0;
        _search = "";
        BuildSearch();
        Refresh();
    }

    private void PickGame()
    {
        var choices = new List<View> { TextChoice("Tous") };
        var picks = new List<Action> { () => SetGame(-1) };
        for (var i = 0; i < Games.Length; i++)
        {
            var at = i;
            choices.Add(StampChoice(Games[i].Stamps));
            picks.Add(() => SetGame(at));
        }
        ShowChoices(choices, picks);
    }

    private void SetGame(int game)
    {
        _game = game;
        SetGamePill();
        Refresh();
    }

    private void BuildSearch()
    {
        _searchCard.IsVisible = _searchOpen;
        _searchBox.IsVisible = _searchOpen;
        _searchBox.Children.Clear();
        var noun = _abilities ? "du talent" : "de la capacité";
        _searchBox.Add(SearchRow("Nom " + noun, _search.Length > 0 ? _search : null, async () =>
        {
            var text = await DisplayPromptAsync("Nom " + noun, "Une partie du nom :", "OK", "Annuler", initialValue: _search);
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
        if (_abilities) return;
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

    /// <summary>One line of the list (a move or an ability).</summary>
    private sealed record RowItem(string Name, bool Known, string? TypeFile, string? CategoryFile, Action Tap);

    private static ImageSource Cached(string path)
    {
        lock (Sources)
        {
            if (!Sources.TryGetValue(path, out var source))
                Sources[path] = source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync(path).GetAwaiter().GetResult());
            return source;
        }
    }

    // Only the lines on screen are built, so the 900 moves scroll smoothly.
    private static View BuildRow()
    {
        var ball = new Image { Source = Cached("rotomphone/balls/ball_poke.png"), WidthRequest = 26, HeightRequest = 26, VerticalOptions = LayoutOptions.Center };
        var type = new Image { WidthRequest = 44, HeightRequest = 44, VerticalOptions = LayoutOptions.Center };
        var label = new Label { FontFamily = ShinyUi.FontName, FontSize = 19, TextColor = Ink, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        var category = new Image { WidthRequest = 66, HeightRequest = 32, VerticalOptions = LayoutOptions.Center };
        var grid = new Grid { ColumnSpacing = 12, Padding = new Thickness(14, 0), ColumnDefinitions = { new ColumnDefinition(30), new ColumnDefinition(54), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        grid.Add(ball, 0);
        grid.Add(type, 1);
        grid.Add(label, 2);
        grid.Add(category, 3);
        var row = new Border
        {
            BackgroundColor = Colors.White, StrokeThickness = 0, HeightRequest = 62,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 31 },
            Content = grid,
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => (row.BindingContext as RowItem)?.Tap();
        row.GestureRecognizers.Add(tap);
        row.BindingContextChanged += (_, _) =>
        {
            if (row.BindingContext is not RowItem item) return;
            ball.IsVisible = item.Known;
            label.Text = item.Name;
            type.IsVisible = item.TypeFile is not null;
            type.Source = item.TypeFile is null ? null : Cached($"rotomphone/shell/home_type_{item.TypeFile}.png");
            category.IsVisible = item.CategoryFile is not null;
            category.Source = item.CategoryFile is null ? null : Cached($"rotomphone/pokedex/move_category_{item.CategoryFile}.png");
            grid.ColumnDefinitions[1].Width = item.TypeFile is null ? new GridLength(0) : new GridLength(54);
        };
        return row;
    }

    private void Refresh()
    {
        var generation = _game >= 0 ? Games[_game].Generation : 99;
        List<RowItem> items;
        if (_abilities)
        {
            items = _abilityList
                .Where(a => a.Generation <= generation)
                .Where(a => _search.Length == 0 || a.NameFr.Contains(_search, StringComparison.OrdinalIgnoreCase))
                .Where(a => _registered is not { } wanted || _knownAbilities.Contains(a.Id) == wanted)
                .OrderBy(a => a.NameFr, StringComparer.CurrentCultureIgnoreCase)
                .Select(a => new RowItem(a.NameFr, _knownAbilities.Contains(a.Id), null, null, () => ShowSheet(a.NameFr, null, () => DexAbilities.DescriptionAsync(a.Id))))
                .ToList();
        }
        else
        {
            items = DexMoves.All
                .Where(m => DexMoves.GenerationOf(m.Id) <= generation)
                .Where(m => _search.Length == 0 || m.NameFr.Contains(_search, StringComparison.OrdinalIgnoreCase))
                .Where(m => _registered is not { } wanted || _knownMoves.Contains(m.Id) == wanted)
                .Where(m => _type < 0 || m.Type == _type)
                .Where(m => _category == 0 || m.Category == _category)
                .OrderBy(m => m.NameFr, StringComparer.CurrentCultureIgnoreCase)
                .Select(m => new RowItem(m.NameFr, _knownMoves.Contains(m.Id), TypeFiles[m.Type], m.Category is >= 1 and <= 3 ? CategoryFiles[m.Category] : null, () => ShowSheet(m.NameFr, m, () => DexMoves.DescriptionAsync(m.Id))))
                .ToList();
        }
        _list.ItemsSource = items;
        _status.Text = items.Count == 0 ? (_abilities ? "Aucun talent." : "Aucune capacité.") : "";
    }

    private async void ShowSheet(string name, MoveInfo? move, Func<Task<string?>> describe)
    {
        var description = new Label { Text = "…", FontFamily = ShinyUi.FontName, FontSize = 17, TextColor = Ink, Padding = new Thickness(16, 12) };
        View Box(string text) => new Border
        {
            BackgroundColor = Color.FromArgb("#EEEEEA"), StrokeThickness = 0, HeightRequest = 56,
            Content = new Label { Text = text, FontFamily = ShinyUi.FontName, FontSize = 17, TextColor = Red, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
        };
        var body = new VerticalStackLayout { Padding = new Thickness(14, 0, 14, 24), Spacing = 6 };
        if (move is not null)
        {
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
            body.Add(typeRow);
        }
        else body.Add(new BoxView { HeightRequest = 8, Color = Colors.Transparent });
        body.Add(new Border { BackgroundColor = Color.FromArgb("#EEEEEA"), StrokeThickness = 0, Content = description });
        if (move is not null)
        {
            var stats = new Grid { ColumnSpacing = 6, Margin = new Thickness(0, 6, 0, 0), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
            stats.Add(Box(move.Power > 0 ? $"Puissance: {move.Power}" : "Puissance: —"), 0);
            stats.Add(Box(move.Accuracy > 0 ? $"Précision: {move.Accuracy}%" : "Précision: —"), 1);
            stats.Add(Box($"PP: {move.Pp}"), 2);
            body.Add(stats);
        }
        var search = new Button { Text = "Chercher un Pokémon", FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Red, BackgroundColor = Colors.White, BorderColor = Red, BorderWidth = 3, CornerRadius = 26, HeightRequest = 54, Margin = new Thickness(0, 14, 0, 0) };
        search.Clicked += async (_, _) => await DisplayAlertAsync("Bientôt", "La recherche des Pokémon qui ont ce talent ou cette capacité n'existe pas encore.", "OK");
        body.Add(search);

        var close = new Image { Source = Asset("icon_close_red.png"), WidthRequest = 36, HeightRequest = 36, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 14, 0) };
        TapOn(close, () => _overlay.IsVisible = false);
        var header = new Grid { BackgroundColor = Red, HeightRequest = 64 };
        header.Add(new Label { Text = name, FontFamily = ShinyUi.FontName, FontSize = 24, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center });
        header.Add(close);

        var panel = new VerticalStackLayout { BackgroundColor = Colors.White, VerticalOptions = LayoutOptions.End, Spacing = 6, Children = { header, body } };
        panel.GestureRecognizers.Add(new TapGestureRecognizer());
        _overlay.Children.Clear();
        _overlay.BackgroundColor = Color.FromArgb("#66000000");
        _overlay.GestureRecognizers.Clear();
        TapOn(_overlay, () => _overlay.IsVisible = false);
        _overlay.Add(panel);
        _overlay.IsVisible = true;
        description.Text = await describe() ?? "Description indisponible hors connexion.";
    }
}
