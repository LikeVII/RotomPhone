using Microsoft.Maui.Controls.Shapes;
using PKForge.App.Services;

namespace PKForge.App.Views;

/// <summary>
/// The shinies that were caught, drawn as in the design: big cards one under the other (or small squares after a pinch),
/// and the individual sheet of one shiny with its note. The bottom bar changes with the screen.
/// </summary>
public sealed class ShinyCollectionView : ContentView
{
    private readonly ShinyHuntPage _page;
    private readonly Grid _host = new() { SafeAreaEdges = SafeAreaEdges.None };
    private readonly BoxView _spacer = new() { Color = Colors.Transparent, HeightRequest = 90 };
    private readonly DesignCanvas _barList;
    private readonly DesignCanvas _barDetail;
    private readonly Border _searchBox;
    private readonly Entry _search;
    private readonly Label _hint;
    private readonly List<Grid> _rows = [];
    private VerticalStackLayout? _stack;
    private ShinyCatch? _detail;
    private int _sort;
    private int _hintToken;
    private bool _small;
    private double _pinch = 1;
    private double _k = 0.33;

    private static readonly string[] SortNames = ["Plus récents d'abord", "Favoris d'abord", "Temps de chasse", "Nombre de rencontres", "N° du Pokédex"];

    private static readonly string[] Days = ["Dim.", "Lun.", "Mar.", "Mer.", "Jeu.", "Ven.", "Sam."];
    private static readonly string[] Months = ["Janv.", "Févr.", "Mars", "Avr.", "Mai", "Juin", "Juil.", "Août", "Sept.", "Oct.", "Nov.", "Déc."];

    /// <summary>"Sam. 31 Oct. 2026 23:48:56".</summary>
    internal static string LongDate(DateTime utc)
    {
        var d = utc.ToLocalTime();
        return $"{Days[(int)d.DayOfWeek]} {d.Day} {Months[d.Month - 1]} {d.Year} {d.Hour:00}:{d.Minute:00}:{d.Second:00}";
    }

    public ShinyCollectionView(ShinyHuntPage page)
    {
        _page = page;
        SafeAreaEdges = SafeAreaEdges.None;

        var title = new DesignCanvas(1080, 219);
        title.Text("Collection Shiny", 0, 78, 1080, 110, 62, bold: true);
        var star = title.Text("✦", 322, 78, 90, 110, 62);
        star.TextColor = Color.FromArgb("#ff3b5c");

        var column = new VerticalStackLayout { SafeAreaEdges = SafeAreaEdges.None, Children = { title, _host, _spacer } };
        var scroll = new ScrollView { SafeAreaEdges = SafeAreaEdges.None, Content = column };

        _barList = NewBar();
        _barList.Place(ShinyArt.Of("shiny_icon_plus.png"), 128, 57, 53, 53);
        _barList.Place(ShinyArt.Of("shiny_icon_sort.png"), 341, 57, 55, 53);
        _barList.Place(ShinyArt.Of("shiny_icon_dex.png"), 676, 42, 62, 70);
        _barList.Place(ShinyArt.Of("shiny_icon_search.png"), 888, 45, 67, 65);
        _barList.Tap(95, 25, 120, 120, () => _page.ShowCreate(null));
        _barList.Tap(305, 25, 125, 120, () =>
        {
            _sort = (_sort + 1) % SortNames.Length;
            Rebuild();
            ShowHint("Tri : " + SortNames[_sort]);
        });
        _barList.Tap(640, 25, 125, 120, () => _page.OpenDex());
        _barList.Tap(860, 25, 125, 120, ToggleSearch);
        _barList.Tap(470, 0, 140, 157, async () => await _page.Navigation.PopAsync());

        _barDetail = NewBar();
        _barDetail.Place(ShinyArt.Of("shiny_icon_edit.png"), 236, 48, 62, 64);
        var trash = _barDetail.Text("🗑", 727, 45, 110, 70, 58);
        trash.TextColor = Colors.White;
        _barDetail.Tap(205, 25, 125, 120, async () =>
        {
            if (_detail is not null) await EditAsync(_detail);
        });
        _barDetail.Tap(700, 25, 150, 120, async () =>
        {
            if (_detail is not { } item) return;
            if (!await _page.ConfirmAsync("Supprimer ?", $"{item.Name} sera retiré de ta collection.", "Supprimer")) return;
            _page.Store.Remove(item);
            _detail = null;
            Rebuild();
        });
        _barDetail.Tap(470, 0, 140, 157, () =>
        {
            _detail = null;
            Rebuild();
        });

        _search = new Entry
        {
            Placeholder = "Nom du Pokémon…",
            FontFamily = ShinyUi.FontName,
            TextColor = Colors.White,
            PlaceholderColor = ShinyUi.Muted,
            BackgroundColor = Colors.Transparent,
        };
        _search.TextChanged += (_, _) => Rebuild();
        _searchBox = new Border
        {
            Stroke = Colors.White,
            StrokeThickness = 2,
            BackgroundColor = Color.FromArgb("#D0101830"),
            StrokeShape = new RoundRectangle { CornerRadius = 22 },
            Padding = new Thickness(14, 0),
            HeightRequest = 46,
            Margin = new Thickness(24, 70, 24, 0),
            VerticalOptions = LayoutOptions.Start,
            IsVisible = false,
            Content = _search,
        };
        _hint = new Label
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

        var root = new Grid { SafeAreaEdges = SafeAreaEdges.None };
        root.Add(new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("shiny/shiny_counter_background.webp").GetAwaiter().GetResult()), Aspect = Aspect.AspectFill, InputTransparent = true });
        root.Add(scroll);
        root.Add(_barList);
        root.Add(_barDetail);
        root.Add(_searchBox);
        root.Add(_hint);
        root.SizeChanged += (_, _) =>
        {
            if (root.Width <= 0) return;
            _k = root.Width / 1080;
            _host.Padding = new Thickness(13 * _k, 0);
            _spacer.HeightRequest = 260 * _k;
            if (_stack is not null) _stack.Spacing = 17 * _k;
            foreach (var row in _rows) row.ColumnSpacing = 14 * _k;
        };
        var pinch = new PinchGestureRecognizer();
        pinch.PinchUpdated += (_, e) =>
        {
            if (e.Status == GestureStatus.Running) _pinch = e.Scale;
            else if (e.Status is GestureStatus.Completed or GestureStatus.Canceled)
            {
                if (_detail is null && _pinch < 0.85 && !_small) { _small = true; Rebuild(); }
                else if (_detail is null && _pinch > 1.15 && _small) { _small = false; Rebuild(); }
                _pinch = 1;
            }
        };
        root.GestureRecognizers.Add(pinch);
        Content = root;
    }

    private static DesignCanvas NewBar()
    {
        var bar = new DesignCanvas(1080, 213) { VerticalOptions = LayoutOptions.End, InputTransparent = true, CascadeInputTransparent = false };
        bar.Place(ShinyArt.Of("shiny_counter_bar.webp"), 61, 0, 958, 157);
        return bar;
    }

    private void ShowHint(string text)
    {
        _hint.Text = text;
        _hint.IsVisible = true;
        var token = ++_hintToken;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(1600), () => { if (token == _hintToken) _hint.IsVisible = false; });
    }

    private void ToggleSearch()
    {
        _searchBox.IsVisible = !_searchBox.IsVisible;
        if (_searchBox.IsVisible) _search.Focus();
        else
        {
            _search.Unfocus();
            _search.Text = "";
        }
    }

    /// <summary>Opens the individual sheet of a caught shiny (the view is rebuilt when the tab is shown).</summary>
    public void ShowDetail(ShinyCatch caught) => _detail = caught;

    public void Rebuild()
    {
        if (_detail is not null && !_page.Store.Catches.Contains(_detail)) _detail = null;
        _barList.IsVisible = _detail is null;
        _barDetail.IsVisible = _detail is not null;
        if (_detail is not null) _searchBox.IsVisible = false;
        _host.Children.Clear();
        _rows.Clear();
        _stack = new VerticalStackLayout { Spacing = 17 * _k };
        _host.Add(_stack);

        if (_detail is { } caught)
        {
            _stack.Add(BigCard(caught, true));
            return;
        }

        var query = _search.Text?.Trim() ?? "";
        IEnumerable<ShinyCatch> items = _page.Store.Catches;
        if (query.Length > 0)
            items = items.Where(c => c.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                                     || ShinyUi.SpeciesName(_page.Data, c.Species).Contains(query, StringComparison.CurrentCultureIgnoreCase));
        items = _sort switch
        {
            1 => items.OrderByDescending(c => c.Favorite).ThenByDescending(c => c.CaughtUtc),
            2 => items.OrderByDescending(c => c.TotalMs),
            3 => items.OrderByDescending(c => c.Encounters),
            4 => items.OrderBy(c => c.Species).ThenByDescending(c => c.CaughtUtc),
            _ => items.OrderByDescending(c => c.CaughtUtc),
        };
        var list = items.ToList();
        if (list.Count == 0)
        {
            _stack.Add(new Label
            {
                Text = _page.Store.Catches.Count == 0
                    ? "Ta collection est vide. Quand tu attrapes un chromatique, touche l'étincelle de sa chasse."
                    : "Aucun chromatique ne correspond à la recherche.",
                FontFamily = ShinyUi.FontName,
                FontSize = 19,
                TextColor = Colors.White,
                HorizontalTextAlignment = TextAlignment.Center,
                Margin = new Thickness(30, 60),
            });
            return;
        }
        if (!_small)
        {
            foreach (var item in list) _stack.Add(BigCard(item, false));
            return;
        }
        for (var i = 0; i < list.Count; i += 3)
        {
            var row = new Grid
            {
                ColumnSpacing = 14 * _k,
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
            };
            for (var c = 0; c < 3 && i + c < list.Count; c++)
            {
                var cell = SmallCard(list[i + c]);
                Grid.SetColumn(cell, c);
                row.Add(cell);
            }
            _rows.Add(row);
            _stack.Add(row);
        }
    }

    // ── Cards ────────────────────────────────────────────────────────────────

    private Label Star(DesignCanvas card, ShinyCatch item, double x, double y, double size)
    {
        var star = card.Text(item.Favorite ? "★" : "☆", x, y, size, size, size * 0.7);
        star.TextColor = item.Favorite ? Color.FromArgb("#ffd54a") : Color.FromArgb("#d8dcf0");
        card.Tap(x - 10, y - 10, size + 20, size + 20, () =>
        {
            item.Favorite = !item.Favorite;
            _page.Store.Save();
            Rebuild();
        });
        return star;
    }

    private DesignCanvas BigCard(ShinyCatch item, bool memo)
    {
        var height = memo ? 1447.0 : 914.0;
        var card = new DesignCanvas(1054, height);
        card.Place(ShinyArt.Of(memo ? "shiny_collection_memo.webp" : "shiny_collection_card.webp"), 0, 0, 1054, height);
        var game = ShinyOdds.Game(item.GameId);
        var method = game is null ? null : ShinyOdds.Method(game, item.MethodId);

        var mon = new SpriteImage { InputTransparent = true };
        mon.ShowShiny(_page.Sprites, item.Species);
        card.Place(mon, 180, 100, 700, 470);
        var ball = new SpriteImage { InputTransparent = true };
        ball.ShowBall(_page.Sprites, item.Ball);
        card.Place(ball, 71, 45, 56, 56);
        card.Text(item.Name, 147, 36, 640, 80, 58, align: TextAlignment.Start);

        card.Text("Temps de chasse", 56, 544, 420, 36, 26, align: TextAlignment.Start);
        card.Text(ShinyUi.Duration(item.TotalMs), 56, 572, 520, 76, 58, align: TextAlignment.Start);
        card.Text("Nombre de rencontre", 560, 544, 436, 36, 26, align: TextAlignment.End);
        card.Text(item.Encounters.ToString(), 500, 572, 496, 80, 66, align: TextAlignment.End);

        card.Text(ShinyUi.SpeciesName(_page.Data, item.Species), 480, 659, 516, 56, 40, align: TextAlignment.End);
        card.Text(game?.Name ?? "?", 480, 720, 516, 56, 40, align: TextAlignment.End);
        card.Text(method?.Name ?? "?", 480, 781, 516, 56, 40, align: TextAlignment.End);
        card.Text(LongDate(item.CaughtUtc), 480, 841, 516, 56, 38, align: TextAlignment.End);

        if (memo)
        {
            var note = item.Description.Trim();
            var label = ShinyUi.Txt(note.Length > 0 ? note : "Touche le crayon pour ajouter une note.", 38, note.Length > 0 ? Colors.White : ShinyUi.Muted);
            label.LineBreakMode = LineBreakMode.WordWrap;
            label.VerticalTextAlignment = TextAlignment.Start;
            card.Place(label, 60, 960, 934, 420, 38);
        }
        else
        {
            card.Tap(0, 0, 1054, 914, () =>
            {
                _detail = item;
                Rebuild();
            });
        }
        Star(card, item, 900, 24, 100);
        return card;
    }

    private DesignCanvas SmallCard(ShinyCatch item)
    {
        var card = new DesignCanvas(991, 1314);
        card.Place(ShinyArt.Of("shiny_collection_small.webp"), 0, 0, 991, 1314);
        var mon = new SpriteImage { InputTransparent = true };
        mon.ShowShiny(_page.Sprites, item.Species);
        card.Place(mon, 80, 90, 830, 830);
        var ball = new SpriteImage { InputTransparent = true };
        ball.ShowBall(_page.Sprites, item.Ball);
        card.Place(ball, 75, 1040, 120, 120);
        card.Text(item.Name, 210, 1020, 720, 160, 112, align: TextAlignment.Start);
        card.Tap(0, 0, 991, 1314, () =>
        {
            _detail = item;
            Rebuild();
        });
        Star(card, item, 770, 30, 170);
        return card;
    }

    // ── Editing ──────────────────────────────────────────────────────────────

    private async Task EditAsync(ShinyCatch item)
    {
        var choice = await _page.ChooseAsync("Modifier", "Surnom", "Rencontres", "Temps total", "Poké Ball", "Note");
        switch (choice)
        {
            case "Surnom":
                var name = await _page.AskAsync("Surnom", "Comment s'appelle ce chromatique ?", item.Name, false);
                if (!string.IsNullOrWhiteSpace(name)) item.Name = name.Trim();
                break;
            case "Rencontres":
                var count = await _page.AskAsync("Rencontres", "Nombre de rencontres.", item.Encounters.ToString(), true);
                if (int.TryParse(count, out var encounters) && encounters >= 0) item.Encounters = encounters;
                break;
            case "Temps total":
                var time = await _page.AskAsync("Temps total", "Durée de la chasse (h:mm:ss).", ShinyUi.Clock(item.TotalMs), false);
                if (ShinyUi.ParseDuration(time) is { } milliseconds) item.TotalMs = milliseconds;
                break;
            case "Poké Ball":
                if (await BallPicker.ChooseAsync(_page, item.Ball) is { } ball) item.Ball = ball;
                break;
            case "Note":
                var text = await _page.AskAsync("Note", "Un petit mot sur cette capture.", item.Description, false);
                if (text is not null) item.Description = text.Trim();
                break;
            default:
                return;
        }
        _page.Store.Save();
        Rebuild();
    }
}

/// <summary>A cell of the ShinyDex: the Pokémon on a white tile when its shiny was caught, a black silhouette otherwise.</summary>
internal sealed class DexCell : Border
{
    private readonly ShinyHuntPage _page;
    private readonly Func<int, bool> _owned;
    private readonly SpriteImage _image = new() { InputTransparent = true };
    private readonly Label _number = ShinyUi.Txt("", 11, align: TextAlignment.Center);
    private readonly Label _name = ShinyUi.Txt("", 11, align: TextAlignment.Center);

    public DexCell(ShinyHuntPage page, Func<int, bool> owned, Action<int, bool> open)
    {
        _page = page;
        _owned = owned;
        StrokeThickness = 2;
        Stroke = Color.FromArgb("#d8dcf0");
        BackgroundColor = Color.FromArgb("#1b2a63");
        StrokeShape = new RoundRectangle { CornerRadius = 12 };
        Padding = 0;
        _number.LineBreakMode = LineBreakMode.NoWrap;
        _name.LineBreakMode = LineBreakMode.TailTruncation;
        var white = new Border
        {
            BackgroundColor = Colors.White,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(10, 10, 0, 0) },
            Padding = new Thickness(4),
            Content = _image,
        };
        var grid = new Grid { RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) }, RowSpacing = 0 };
        grid.Add(white);
        var strip = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(2, 2, 2, 3), Children = { _number, _name } };
        Grid.SetRow(strip, 1);
        grid.Add(strip);
        Content = grid;
        SizeChanged += (_, _) => { if (Width > 0) HeightRequest = Width * 1.34; };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (BindingContext is SpeciesRow row) open(row.Id, _owned(row.Id));
        };
        GestureRecognizers.Add(tap);
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        if (BindingContext is not SpeciesRow row) return;
        var owned = _owned(row.Id);
        _number.Text = $"N° {row.Id:0000}";
        _name.Text = row.Name;
        if (owned) _image.ShowShiny(_page.Sprites, row.Id);
        else _image.ShowSilhouette(_page.Sprites, row.Id);
    }
}

/// <summary>Every Pokémon of the Pokédex, in colour when a shiny of it is in the collection, black otherwise.</summary>
public sealed class ShinyDexView : ContentView
{
    private readonly ShinyHuntPage _page;
    private readonly Label _summary;
    private readonly CollectionView _grid;
    private readonly Border _searchBox;
    private readonly Entry _search;
    private readonly Label _hint;
    private HashSet<int> _owned = [];
    private bool _alphabetical;
    private int _hintToken;

    public ShinyDexView(ShinyHuntPage page)
    {
        _page = page;
        SafeAreaEdges = SafeAreaEdges.None;

        var title = new DesignCanvas(1080, 230);
        title.Place(ShinyArt.Of("shiny_icon_dex.png"), 330, 72, 58, 66);
        title.Text("Shiny Dex", 0, 66, 1080, 80, 58, bold: true);
        _summary = title.Text("", 0, 148, 1080, 50, 32);

        _grid = new CollectionView
        {
            SelectionMode = SelectionMode.None,
            SafeAreaEdges = SafeAreaEdges.None,
            ItemsLayout = new GridItemsLayout(4, ItemsLayoutOrientation.Vertical) { VerticalItemSpacing = 8, HorizontalItemSpacing = 8 },
            ItemTemplate = new DataTemplate(() => new DexCell(_page, id => _owned.Contains(id), OpenCell)),
            Header = title,
            Footer = new BoxView { Color = Colors.Transparent, HeightRequest = 100 },
            Margin = new Thickness(10, 0),
        };

        var bar = new DesignCanvas(1080, 213) { VerticalOptions = LayoutOptions.End, InputTransparent = true, CascadeInputTransparent = false };
        bar.Place(ShinyArt.Of("shiny_counter_bar.webp"), 61, 0, 958, 157);
        bar.Place(ShinyArt.Of("shiny_icon_sort.png"), 240, 57, 55, 53);
        bar.Place(ShinyArt.Of("shiny_icon_search.png"), 748, 45, 67, 65);
        bar.Tap(205, 25, 125, 120, () =>
        {
            _alphabetical = !_alphabetical;
            Rebuild();
            ShowHint(_alphabetical ? "Tri : par nom" : "Tri : par numéro");
        });
        bar.Tap(715, 25, 135, 120, ToggleSearch);
        bar.Tap(470, 0, 140, 157, () => _page.BackFromDex());

        _search = new Entry
        {
            Placeholder = "Nom du Pokémon…",
            FontFamily = ShinyUi.FontName,
            TextColor = Colors.White,
            PlaceholderColor = ShinyUi.Muted,
            BackgroundColor = Colors.Transparent,
        };
        _search.TextChanged += (_, _) => Rebuild();
        _searchBox = new Border
        {
            Stroke = Colors.White,
            StrokeThickness = 2,
            BackgroundColor = Color.FromArgb("#D0101830"),
            StrokeShape = new RoundRectangle { CornerRadius = 22 },
            Padding = new Thickness(14, 0),
            HeightRequest = 46,
            Margin = new Thickness(24, 70, 24, 0),
            VerticalOptions = LayoutOptions.Start,
            IsVisible = false,
            Content = _search,
        };
        _hint = new Label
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

        var root = new Grid { SafeAreaEdges = SafeAreaEdges.None };
        root.Add(new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("shiny/shiny_counter_background.webp").GetAwaiter().GetResult()), Aspect = Aspect.AspectFill, InputTransparent = true });
        root.Add(_grid);
        root.Add(bar);
        root.Add(_searchBox);
        root.Add(_hint);
        Content = root;
    }

    private void ShowHint(string text)
    {
        _hint.Text = text;
        _hint.IsVisible = true;
        var token = ++_hintToken;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(1600), () => { if (token == _hintToken) _hint.IsVisible = false; });
    }

    private void ToggleSearch()
    {
        _searchBox.IsVisible = !_searchBox.IsVisible;
        if (_searchBox.IsVisible) _search.Focus();
        else
        {
            _search.Unfocus();
            _search.Text = "";
        }
    }

    /// <summary>A Pokémon not caught in shiny opens its normal Pokédex page, a caught one opens its shiny sheet.</summary>
    private async void OpenCell(int species, bool owned)
    {
        if (owned)
        {
            var caught = _page.Store.Catches.Where(c => c.Species == species).OrderByDescending(c => c.CaughtUtc).FirstOrDefault();
            if (caught is not null) _page.OpenCatch(caught);
            return;
        }
        await _page.Navigation.PushAsync(new PokedexEntryPage(DexCatalog.All, Math.Max(0, species - 1)));
    }

    public void Rebuild()
    {
        _owned = [.. _page.Store.Catches.Select(c => c.Species)];
        _summary.Text = $"{_owned.Count} / {CryCatalog.LastSpecies}";
        var rows = Enumerable.Range(1, CryCatalog.LastSpecies).Select(id => new SpeciesRow(id, ShinyUi.SpeciesName(_page.Data, id)));
        var query = _search.Text?.Trim() ?? "";
        if (query.Length > 0) rows = rows.Where(r => r.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        if (_alphabetical) rows = rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);
        _grid.ItemsSource = rows.ToList();
    }
}
