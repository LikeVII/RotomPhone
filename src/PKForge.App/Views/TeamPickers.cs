using System.Globalization;
using System.Text;
using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// Choosing a Pokémon for a team: the new Pokédex page with every form shown, one tap picks.
/// A button at the bottom opens the boxes instead (the Pokémon is only read, never taken out).
/// </summary>
public sealed class TeamDexPickPage : ContentPage
{
    private readonly IBankService _bank;
    private readonly ISpriteService _sprites;
    private readonly Action<DexCard?, BankEntry?> _picked;
    private readonly PokedexView _dex;
    private readonly Grid _root;
    private PokedexPanel? _search;
    private bool _closeOnAppear;

    public TeamDexPickPage(IBankService bank, ISpriteService sprites, Action<DexCard?, BankEntry?> picked, DexQuery? query = null)
    {
        _bank = bank;
        _sprites = sprites;
        _picked = picked;
        BackgroundColor = Color.FromArgb("#E5435F");
        SafeAreaEdges = SafeAreaEdges.None;
        NavigationPage.SetHasNavigationBar(this, false);

        _dex = new PokedexView(bank, query)
        {
            PickCard = card => _ = ChosenAsync(card),
        };
        _dex.Query.ShowForms = true;
        _dex.Rebuild();

        var bar = new HorizontalStackLayout { Spacing = 12, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.End, Margin = new Thickness(0, 0, 0, 28) };
        bar.Add(BarButton("Retour", () => _ = Navigation.PopAsync()));
        bar.Add(BarButton("Rechercher", () => OpenPanel(DexPanelMode.Search)));
        bar.Add(BarButton("Trier", () => OpenPanel(DexPanelMode.Sort)));
        bar.Add(BarButton("Mes boîtes", () => _ = OpenBoxesAsync()));
        _root = new Grid { SafeAreaEdges = SafeAreaEdges.None, Children = { _dex, bar } };
        Content = _root;
    }

    private static Button BarButton(string text, Action tapped)
    {
        var button = new Button { Text = text, TextColor = Colors.White, FontSize = 16, BackgroundColor = Color.FromArgb("#CC1E1E2E"), CornerRadius = 22, Padding = new Thickness(18, 0), HeightRequest = 44 };
        button.Clicked += (_, _) => tapped();
        return button;
    }

    private async Task ChosenAsync(DexCard card)
    {
        var choice = await DisplayActionSheetAsync(card.Name, "Annuler", null, "Ajouter à l'équipe", "Voir la page Pokédex");
        if (choice == "Voir la page Pokédex")
        {
            var list = DexCatalog.All;
            var index = Math.Clamp(card.Line.Number - 1, 0, list.Count - 1);
            await Navigation.PushAsync(new PokedexEntryPage(list, index, card.Slug));
        }
        else if (choice == "Ajouter à l'équipe")
        {
            _picked(card, null);
            await Navigation.PopAsync();
        }
    }

    private PokedexPanel? _sort;

    private void OpenPanel(DexPanelMode mode)
    {
        ref var panel = ref (mode == DexPanelMode.Search ? ref _search : ref _sort);
        if (panel is null)
        {
            panel = new PokedexPanel(_dex.Query, mode, _dex.Rebuild);
            _root.Add(panel);
        }
        panel.Open();
    }

    private async Task OpenBoxesAsync()
    {
        var page = new TeamPickPage(_bank, _sprites, entry =>
        {
            _picked(null, entry);
            _closeOnAppear = true;
        }, true);
        await Navigation.PushAsync(page);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_closeOnAppear) { _closeOnAppear = false; _ = Navigation.PopAsync(); return; }
        _dex.Refresh();
    }

    protected override void OnDisappearing()
    {
        _dex.Pause();
        base.OnDisappearing();
    }
}

/// <summary>Type a few letters, the closest names show up (moves, abilities, items, natures); tap one to choose it.</summary>
public sealed class TeamSearchPage : ContentPage
{
    private readonly IReadOnlyList<(int Id, string Name)> _items;
    private readonly IReadOnlyList<(int Id, string Name)> _suggested;
    private readonly Action<int> _picked;
    private readonly VerticalStackLayout _results = new() { Spacing = 0 };

    public TeamSearchPage(string title, IReadOnlyList<(int Id, string Name)> items, IReadOnlyList<(int Id, string Name)> suggested, Action<int> picked)
    {
        _items = items;
        _suggested = suggested;
        _picked = picked;
        BackgroundColor = Color.FromArgb("#1B8FB0");
        SafeAreaEdges = SafeAreaEdges.Default;
        NavigationPage.SetHasNavigationBar(this, false);

        var entry = new Entry { Placeholder = $"{title}…", PlaceholderColor = Color.FromArgb("#B8E6F2"), TextColor = Colors.White, FontSize = 20, BackgroundColor = Color.FromArgb("#33FFFFFF"), HeightRequest = 52, Margin = new Thickness(16, 16, 16, 8) };
        entry.TextChanged += (_, e) => Fill(e.NewTextValue ?? "");
        var back = new Button { Text = "Annuler", TextColor = Colors.White, BackgroundColor = Color.FromArgb("#33000000"), HeightRequest = 48, Margin = new Thickness(16, 8, 16, 16), CornerRadius = 24 };
        back.Clicked += (_, _) => _ = Navigation.PopAsync();
        var grid = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) } };
        grid.Add(entry, 0, 0);
        grid.Add(new ScrollView { Content = _results }, 0, 1);
        grid.Add(back, 0, 2);
        Content = grid;
        Fill("");
        Loaded += (_, _) => entry.Focus();
    }

    private static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    private List<(int Id, string Name)> _current = [];
    private int _count;
    private const int PageSize = 80;

    private void Fill(string text)
    {
        var query = Fold(text.Trim());
        if (query.Length == 0)
        {
            // Everything, the suggestions (the Pokémon's own abilities) first.
            var suggestedIds = _suggested.Select(x => x.Id).ToHashSet();
            _current = _suggested.Concat(_items.Where(i => !suggestedIds.Contains(i.Id))).ToList();
        }
        else
        {
            _current = _items
                .Select(i => (Item: i, Folded: Fold(i.Name)))
                .Where(x => x.Folded.Contains(query, StringComparison.Ordinal))
                .OrderBy(x => x.Folded.StartsWith(query, StringComparison.Ordinal) ? 0 : 1)
                .ThenBy(x => x.Folded.Length)
                .Select(x => x.Item)
                .ToList();
        }
        _count = 0;
        _results.Clear();
        More();
    }

    private void More()
    {
        if (_results.Count > 0 && _results[^1] is Label last && last.ClassId == "more") _results.Remove(last);
        foreach (var (id, name) in _current.Skip(_count).Take(PageSize))
        {
            var label = new Label { Text = name, TextColor = Colors.White, FontSize = 20, Padding = new Thickness(24, 14) };
            var tap = new TapGestureRecognizer();
            var chosen = id;
            tap.Tapped += (_, _) =>
            {
                _picked(chosen);
                _ = Navigation.PopAsync();
            };
            label.GestureRecognizers.Add(tap);
            _results.Add(label);
        }
        _count = Math.Min(_current.Count, _count + PageSize);
        if (_current.Count == 0) _results.Add(new Label { Text = "Aucun résultat", TextColor = Colors.White, Padding = new Thickness(24, 14) });
        else if (_count < _current.Count)
        {
            var more = new Label { Text = $"Voir plus ({_current.Count - _count})…", ClassId = "more", TextColor = Color.FromArgb("#A6FFFF"), FontSize = 20, Padding = new Thickness(24, 18), HorizontalTextAlignment = TextAlignment.Center };
            var tapMore = new TapGestureRecognizer();
            tapMore.Tapped += (_, _) => More();
            more.GestureRecognizers.Add(tapMore);
            _results.Add(more);
        }
    }
}
