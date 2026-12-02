using PKForge.App.Services;
using PKHeX.Core;

namespace PKForge.App.Views;

public enum DexPanelMode { Search, Sort }

/// <summary>
/// The two panels of the Pokédex menu. "Rechercher": name, registered or not, two types, ability. "Trier": generation, type pills and the order.
/// Every change is applied to the grid at once.
/// </summary>
public sealed class PokedexPanel : Grid
{
    private static readonly Color Red = Color.FromArgb("#EA4A67");
    private static readonly Color Pink = Color.FromArgb("#E9B5B5");
    private static readonly Color Ink = Color.FromArgb("#2B3A42");

    private static readonly string[] TypeLabels =
    [
        "Normal", "Combat", "Vol", "Poison", "Sol", "Roche", "Insecte", "Spectre", "Acier",
        "Feu", "Eau", "Plante", "Électrik", "Psy", "Glace", "Dragon", "Ténèbres", "Fée",
    ];

    private static readonly string[] TypeFiles =
    [
        "normal", "fighting", "flying", "poison", "ground", "rock", "bug", "ghost", "steel",
        "fire", "water", "grass", "electric", "psychic", "ice", "dragon", "dark", "fairy",
    ];

    private static readonly (DexSort Sort, string Label)[] Sorts =
    [
        (DexSort.Number, "Numéro"), (DexSort.Name, "Nom"), (DexSort.Total, "Total"), (DexSort.Hp, "PV"), (DexSort.Attack, "Attaque"),
        (DexSort.Defense, "Défense"), (DexSort.Height, "Taille"), (DexSort.Weight, "Poids"), (DexSort.SpAttack, "Atq. Spé."), (DexSort.SpDefense, "Déf. Spé."), (DexSort.Speed, "Vitesse"),
    ];

    private static readonly (int Gen, string File)[] GenFiles =
        [(1, "gen_1"), (2, "gen_2"), (3, "gen_3"), (4, "gen_4"), (5, "gen_5"), (6, "gen_6"), (7, "gen_7"), (8, "gen_8"), (10, "gen_8_1"), (9, "gen_9")];

    private static readonly GameStrings French = GameInfo.GetStrings("fr");

    private readonly DexQuery _query;
    private readonly Action _changed;
    private readonly DexPanelMode _mode;
    private readonly VerticalStackLayout _content = new() { Spacing = 10 };
    private readonly Grid _popup = new() { IsVisible = false, BackgroundColor = Color.FromArgb("#66000000") };

    public PokedexPanel(DexQuery query, DexPanelMode mode, Action changed)
    {
        _query = query;
        _mode = mode;
        _changed = changed;
        IsVisible = false;
        BackgroundColor = Color.FromArgb("#99000000");

        var scroll = new ScrollView { Content = _content };
        var card = new Border
        {
            BackgroundColor = Color.FromArgb("#E8E8E8"),
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 22 },
            Margin = new Thickness(26, 90, 26, 150),
            Padding = new Thickness(12),
            Content = scroll,
        };
        card.GestureRecognizers.Add(new TapGestureRecognizer());
        var close = new TapGestureRecognizer();
        close.Tapped += (_, _) => IsVisible = false;
        GestureRecognizers.Add(close);
        Add(card);

        var popupTap = new TapGestureRecognizer();
        popupTap.Tapped += (_, _) => _popup.IsVisible = false;
        _popup.GestureRecognizers.Add(popupTap);
        Add(_popup);
    }

    public void Open()
    {
        _popup.IsVisible = false;
        Build();
        IsVisible = true;
    }

    private void Changed()
    {
        _changed();
        Build();
    }

    private static Label Title(string text) =>
        new() { Text = text, FontFamily = ShinyUi.FontName, FontSize = 20, TextColor = Ink, HorizontalTextAlignment = TextAlignment.Center };

    private static Label Section(string text) =>
        new() { Text = text, FontFamily = ShinyUi.FontName, FontSize = 14, TextColor = Ink, Margin = new Thickness(4, 6, 0, 0) };

    private void Build()
    {
        _content.Children.Clear();
        if (_mode == DexPanelMode.Search) BuildSearch();
        else BuildSort();
    }

    // ── Rechercher ───────────────────────────────────────────────────────────

    private void BuildSearch()
    {
        _content.Add(Title(_query.Filters > 0 ? $"Rechercher ({_query.Filters})" : "Rechercher"));
        _content.Add(Row("Nom", _query.Name.Length > 0 ? _query.Name : null, OpenName, () => _query.Name = ""));
        _content.Add(Row("Enregistré", _query.Registered is { } r ? (r ? "Oui" : "Non") : null, OpenRegistered, () => _query.Registered = null));
        _content.Add(Row("Type 1", _query.Type1 is { } a ? TypeLabels[a - 1] : null, () => OpenTypes(true), () => _query.Type1 = null));
        _content.Add(Row("Type 2", _query.Type2 is { } b ? TypeLabels[b - 1] : null, () => OpenTypes(false), () => _query.Type2 = null));
        _content.Add(Row("Talent", _query.Ability is { } t && t < French.abilitylist.Length ? French.abilitylist[t] : null, OpenAbilities, () => _query.Ability = null));
        _content.Add(Row("Couleur", _query.Color is { } co && DexTable.Current?.ColorNames.TryGetValue(co, out var cn) == true ? cn : null, OpenColors, () => _query.Color = null));
        _content.Add(Row("Apparence", _query.Shape is { } sh && DexTable.Current?.ShapeNames.TryGetValue(sh, out var sn) == true ? sn : null, OpenShapes, () => _query.Shape = null));
        _content.Add(Row("Forme", _query.FormKind is { } fk ? FormKinds.First(x => x.Key == fk).Label : null, OpenFormKinds, () => _query.FormKind = null));
        var clear = Pill("Tout effacer", "#FFFFFF", Ink);
        clear.Clicked += (_, _) =>
        {
            _query.Name = "";
            _query.Registered = null;
            _query.Type1 = _query.Type2 = _query.Ability = null;
            _query.Color = _query.Shape = null;
            _query.FormKind = null;
            Changed();
        };
        var done = Pill("Fermer", "#EA4A67", Colors.White);
        done.Clicked += (_, _) => IsVisible = false;
        var buttons = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        buttons.Add(clear, 0);
        buttons.Add(done, 1);
        _content.Add(buttons);
    }

    private View Row(string label, string? value, Action open, Action clear)
    {
        var left = new Border
        {
            BackgroundColor = Red, StrokeThickness = 0, WidthRequest = 112, HeightRequest = 38,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(19, 0, 19, 0) },
            Content = new Label { Text = label, FontFamily = ShinyUi.FontName, FontSize = 13, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
        };
        var text = new Label { Text = value ?? "—", FontFamily = ShinyUi.FontName, FontSize = 14, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
        var cross = new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("rotomphone/pokedex/icon_close_red.png").GetAwaiter().GetResult()), WidthRequest = 26, HeightRequest = 26, IsVisible = value is not null, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(6, 0) };
        var inner = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, Padding = new Thickness(14, 0, 4, 0) };
        inner.Add(text, 0);
        inner.Add(cross, 1);
        var right = new Border
        {
            BackgroundColor = Pink, StrokeThickness = 0, HeightRequest = 38,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = new CornerRadius(0, 19, 0, 19) },
            Content = inner,
        };
        var crossTap = new TapGestureRecognizer();
        crossTap.Tapped += (_, _) => { clear(); Changed(); };
        cross.GestureRecognizers.Add(crossTap);
        var openTap = new TapGestureRecognizer();
        openTap.Tapped += (_, _) => open();
        left.GestureRecognizers.Add(openTap);
        right.GestureRecognizers.Add(openTap);
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
        row.Add(left, 0);
        row.Add(right, 1);
        return row;
    }

    private static Button Pill(string text, string back, Color fore) =>
        new() { Text = text, FontFamily = ShinyUi.FontName, FontSize = 15, BackgroundColor = Color.FromArgb(back), TextColor = fore, CornerRadius = 20, HeightRequest = 42 };

    private Dictionary<string, Color>? _swatch;
    private Dictionary<string, string>? _icons;

    private static readonly Dictionary<int, string> ShapeFiles = new()
    {
        [1] = "ball", [2] = "squiggle", [3] = "fish", [4] = "arms", [5] = "blob", [6] = "upright", [7] = "legs",
        [8] = "quadruped", [9] = "wings", [10] = "tentacles", [11] = "heads", [12] = "humanoid", [13] = "bug_wings", [14] = "armor",
    };

    private void ShowList(Entry? entry, Func<string, IReadOnlyList<(string Text, Action Pick)>> build)
    {
        var list = new VerticalStackLayout { Spacing = 8, Padding = new Thickness(12, 10) };

        void Fill(string text)
        {
            list.Children.Clear();
            foreach (var (label, pick) in build(text))
            {
                var pill = new Border
                {
                    BackgroundColor = Pink, StrokeThickness = 0, HeightRequest = 38, Padding = new Thickness(16, 0),
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 19 },
                    Content = _swatch is not null && _swatch.TryGetValue(label, out var swatch)
                        ? new HorizontalStackLayout
                        {
                            Spacing = 12,
                            Children =
                            {
                                new Border { BackgroundColor = swatch, WidthRequest = 22, HeightRequest = 22, Stroke = Colors.White, StrokeThickness = 2, VerticalOptions = LayoutOptions.Center, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 } },
                                new Label { Text = label, FontFamily = ShinyUi.FontName, FontSize = 14, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center },
                            },
                        }
                        : _icons is not null && _icons.TryGetValue(label, out var iconFile)
                            ? new HorizontalStackLayout
                            {
                                Spacing = 12,
                                Children =
                                {
                                    new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync($"rotomphone/pokedex/{iconFile}.png").GetAwaiter().GetResult()), WidthRequest = 28, HeightRequest = 28, VerticalOptions = LayoutOptions.Center },
                                    new Label { Text = label, FontFamily = ShinyUi.FontName, FontSize = 14, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center },
                                },
                            }
                            : new Label { Text = label, FontFamily = ShinyUi.FontName, FontSize = 14, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center },
                };
                var tap = new TapGestureRecognizer();
                tap.Tapped += (_, _) =>
                {
                    pick();
                    _popup.IsVisible = false;
                    Changed();
                };
                pill.GestureRecognizers.Add(tap);
                list.Add(pill);
            }
        }

        Fill(entry?.Text ?? "");
        if (entry is not null) entry.TextChanged += (_, e) => Fill(e.NewTextValue ?? "");
        var stack = new VerticalStackLayout { Spacing = 6 };
        if (entry is not null) stack.Add(entry);
        stack.Add(new ScrollView { Content = list, MaximumHeightRequest = 420 });
        var box = new Border
        {
            BackgroundColor = Color.FromArgb("#E8E8E8"), StrokeThickness = 0, Margin = new Thickness(36, 140), Padding = new Thickness(6),
            VerticalOptions = LayoutOptions.Start,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 22 },
            Content = stack,
        };
        box.GestureRecognizers.Add(new TapGestureRecognizer());
        _popup.Children.Clear();
        _popup.Add(box);
        _popup.IsVisible = true;
        entry?.Focus();
    }

    private void OpenName()
    {
        var entry = new Entry { Text = _query.Name, Placeholder = "Nom du Pokémon", FontFamily = ShinyUi.FontName, TextColor = Ink, Margin = new Thickness(10, 4) };
        entry.TextChanged += (_, e) => _query.Name = e.NewTextValue ?? "";
        entry.Completed += (_, _) => { _popup.IsVisible = false; Changed(); };
        ShowList(entry, text =>
        {
            _query.Name = text;
            return DexCatalog.All
                .Where(x => text.Trim().Length > 0 && x.NameFr.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
                .Take(30).Select(x => (x.NameFr, (Action)(() => _query.Name = x.NameFr))).ToList();
        });
    }

    private void OpenRegistered() =>
        ShowList(null, _ => [("Oui", () => _query.Registered = true), ("Non", () => _query.Registered = false)]);

    private void OpenTypes(bool first) =>
        ShowList(null, _ => TypeLabels.Select((label, i) => (label, (Action)(() => { if (first) _query.Type1 = i + 1; else _query.Type2 = i + 1; }))).ToList());

    private static readonly (string Key, string Label)[] FormKinds =
        [("mega", "Méga-évolution"), ("gmax", "Gigamax"), ("regional", "Forme régionale"), ("other", "Autres formes")];

    private void OpenColors()
    {
        _swatch = (DexTable.Current?.ColorNames ?? []).ToDictionary(x => x.Value, x => Color.FromArgb(DexTable.ColorHex.GetValueOrDefault(x.Key, "#999999")));
        ShowList(null, _ => (DexTable.Current?.ColorNames ?? []).OrderBy(x => x.Key).Select(x => (x.Value, (Action)(() => _query.Color = x.Key))).ToList());
        _swatch = null;
    }

    private void OpenShapes()
    {
        _icons = (DexTable.Current?.ShapeNames ?? []).Where(x => ShapeFiles.ContainsKey(x.Key)).ToDictionary(x => x.Value, x => "shape_" + ShapeFiles[x.Key]);
        ShowList(null, _ => (DexTable.Current?.ShapeNames ?? []).OrderBy(x => x.Key).Select(x => (x.Value, (Action)(() => _query.Shape = x.Key))).ToList());
        _icons = null;
    }

    private void OpenFormKinds() =>
        ShowList(null, _ => FormKinds.Select(x => (x.Label, (Action)(() => _query.FormKind = x.Key))).ToList());

    private void OpenAbilities()
    {
        var entry = new Entry { Placeholder = "Rechercher un talent", FontFamily = ShinyUi.FontName, TextColor = Ink, Margin = new Thickness(10, 4) };
        ShowList(entry, text => Enumerable.Range(1, French.abilitylist.Length - 1)
            .Where(i => French.abilitylist[i].Length > 0 && French.abilitylist[i].Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(i => French.abilitylist[i], StringComparer.CurrentCultureIgnoreCase)
            .Select(i => (French.abilitylist[i], (Action)(() => _query.Ability = i))).ToList());
    }

    // ── Trier ────────────────────────────────────────────────────────────────

    private void BuildSort()
    {
        _content.Add(Title("Trier"));

        _content.Add(Section("Génération"));
        var gens = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, JustifyContent = Microsoft.Maui.Layouts.FlexJustify.Start };
        foreach (var (gen, file) in GenFiles)
        {
            var g = gen;
            var image = new Image
            {
                Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync($"rotomphone/pokedex/{file}.png").GetAwaiter().GetResult()),
                WidthRequest = 150, HeightRequest = 50, Aspect = Aspect.AspectFit, Margin = new Thickness(2),
                Opacity = _query.Generations.Count == 0 || _query.Generations.Contains(g) ? 1 : 0.4,
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (!_query.Generations.Remove(g)) _query.Generations.Add(g);
                Changed();
            };
            image.GestureRecognizers.Add(tap);
            gens.Add(image);
        }
        _content.Add(gens);

        _content.Add(Section("Type"));
        var types = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, JustifyContent = Microsoft.Maui.Layouts.FlexJustify.Start };
        for (var t = 0; t < 18; t++)
        {
            var type = t + 1;
            var image = new Image
            {
                Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync($"rotomphone/pokedex/type_pill_{TypeFiles[type - 1]}.png").GetAwaiter().GetResult()),
                HeightRequest = 34, Aspect = Aspect.AspectFit, Opacity = _query.Types.Count == 0 || _query.Types.Contains(type) ? 1 : 0.35,
                Margin = new Thickness(3),
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) =>
            {
                if (!_query.Types.Remove(type)) _query.Types.Add(type);
                Changed();
            };
            image.GestureRecognizers.Add(tap);
            types.Add(image);
        }
        _content.Add(types);

        var showForms = Toggle("Afficher les formes (Méga, Gigamax, régionales)", _query.ShowForms, () =>
        {
            if (DexTable.Current is null)
            {
                _ = DexTable.LoadAsync();
                _ = Application.Current?.Windows.FirstOrDefault()?.Page?.DisplayAlertAsync("Formes", "La liste des formes n'est pas encore chargée" + (DexTable.LastError is { } why ? $" ({why})" : "") + ". Vérifie la connexion puis réessaie.", "OK");
                return;
            }
            _query.ShowForms = !_query.ShowForms;
            Changed();
        });
        _content.Add(showForms);
        _content.Add(Section("Trier par"));
        var sorts = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var (sort, label) in Sorts)
        {
            var s = sort;
            sorts.Add(Toggle(label, _query.Sort == s, () => { _query.Sort = s; Changed(); }));
        }
        _content.Add(sorts);

        var order = Pill(_query.Descending ? "⇅  Décroissant" : "⇅  Croissant", "#FFFFFF", Ink);
        order.Clicked += (_, _) => { _query.Descending = !_query.Descending; Changed(); };
        var reset = Pill("Tout effacer", "#FFFFFF", Ink);
        reset.Clicked += (_, _) =>
        {
            _query.Generations.Clear();
            _query.Types.Clear();
            _query.Sort = DexSort.Number;
            _query.Descending = false;
            Changed();
        };
        var done = Pill("Fermer", "#EA4A67", Colors.White);
        done.Clicked += (_, _) => IsVisible = false;
        _content.Add(order);
        var buttons = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        buttons.Add(reset, 0);
        buttons.Add(done, 1);
        _content.Add(buttons);
    }

    private static View Toggle(string text, bool on, Action tapped)
    {
        var pill = new Border
        {
            BackgroundColor = on ? Red : Pink, StrokeThickness = 0, HeightRequest = 36, Padding = new Thickness(14, 0), Margin = new Thickness(3),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 18 },
            Content = new Label { Text = text, FontFamily = ShinyUi.FontName, FontSize = 13, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => tapped();
        pill.GestureRecognizers.Add(tap);
        return pill;
    }
}
