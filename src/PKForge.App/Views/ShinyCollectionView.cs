using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The shinies that were caught, drawn as in the design: big cards one under the other (or small squares after a pinch),
/// and the individual sheet of one shiny, where every piece of information is changed by touching it.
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
    private readonly AbsoluteLayout _morph = new() { SafeAreaEdges = SafeAreaEdges.None };
    private List<MorphItem> _items = [];
    private int _prebuildToken;
    private double _t;
    private ScrollView _scrollView = null!;
    private double _focusX, _focusY;
    private int _anchor = -1;
    private double _anchorFrac;
    private bool _pinching;

    /// <summary>One caught shiny of the list, drawn as a big card and as a small square; the two morph into each other.</summary>
    private sealed class MorphItem(ShinyCatch item)
    {
        public ShinyCatch Item { get; } = item;
        public DesignCanvas? Big { get; set; }
        public DesignCanvas? Small { get; set; }
    }
    private VerticalStackLayout? _stack;
    private Editor? _note;
    private ShinyCatch? _detail;
    private int _sort;
    private int _hintToken;
    private bool _small;
    private bool _animating;
    private double _k = 0.33;
    private double _builtFor;

    private static readonly string[] SortNames = ["Plus récents d'abord", "Favoris d'abord", "Temps de chasse", "Nombre de rencontres", "N° du Pokédex"];

    private static readonly string[] Days = ["Dim.", "Lun.", "Mar.", "Mer.", "Jeu.", "Ven.", "Sam."];
    private static readonly string[] Months = ["Janv.", "Févr.", "Mars", "Avr.", "Mai", "Juin", "Juil.", "Août", "Sept.", "Oct.", "Nov.", "Déc."];
    private static readonly string[] DateFormats = ["dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "dd/MM/yyyy"];

    /// <summary>"Sam. 31 Oct. 2026 23:48:56".</summary>
    internal static string LongDate(DateTime utc)
    {
        var d = utc.ToLocalTime();
        return $"{Days[(int)d.DayOfWeek]} {d.Day} {Months[d.Month - 1]} {d.Year} {d.Hour:00}:{d.Minute:00}:{d.Second:00}";
    }

    /// <summary>A font size (in design units) that lets the text fit in the box.</summary>
    private static double Fit(string text, double boxWidth, double max) => Math.Min(max, boxWidth / (Math.Max(5, text.Length) * 0.5));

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
        _scrollView = scroll;

        _barList = NewBar();
        _barList.Place(ShinyArt.Of("shiny_icon_plus.png"), 128, 57, 53, 53);
        _barList.Place(ShinyArt.Of("shiny_icon_sort.png"), 341, 57, 55, 53);
        _barList.Place(ShinyArt.Of("shiny_icon_dex.png"), 676, 42, 62, 70);
        _barList.Place(ShinyArt.Of("shiny_icon_search.png"), 888, 45, 67, 65);
        _barList.Tap(95, 25, 120, 120, AddByHand);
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
        var trash = _barDetail.Text("🗑", 868, 45, 110, 70, 58);
        trash.TextColor = Colors.White;
        _barDetail.Tap(840, 25, 150, 120, async () =>
        {
            if (_detail is not { } item) return;
            if (!await _page.ConfirmAsync("Supprimer ?", $"{item.Name} sera retiré de ta collection.", "Supprimer")) return;
            _page.Store.Remove(item);
            _detail = null;
            Rebuild();
        });
        _barDetail.Tap(470, 0, 140, 157, LeaveDetail);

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
            if (Math.Abs(_k - _builtFor) > 0.01 && _detail is null && !_animating && !_pinching) Rebuild();
        };
        Loaded += (_, _) =>
        {
            PinchBus.Began += OnPinchBegan;
            PinchBus.Changed += OnPinchChanged;
            PinchBus.Ended += OnPinch;
        };
        Unloaded += (_, _) =>
        {
            PinchBus.Began -= OnPinchBegan;
            PinchBus.Changed -= OnPinchChanged;
            PinchBus.Ended -= OnPinch;
        };
        Content = root;
    }

    private static DesignCanvas NewBar()
    {
        var bar = new DesignCanvas(1080, 213) { VerticalOptions = LayoutOptions.End, InputTransparent = true, CascadeInputTransparent = false };
        bar.Place(ShinyArt.Of("shiny_counter_bar.webp"), 61, 0, 958, 157);
        return bar;
    }

    // ── Big cards ⇄ small squares ────────────────────────────────────────────

    private double BigW => 1054 * _k;
    private double BigH => 914 * _k;
    private double Gap => 17 * _k;
    private double ColGap => 14 * _k;
    private double CellW => (BigW - 2 * ColGap) / 3;
    private double CellH => CellW * 430 / 322;

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private DesignCanvas EnsureBig(MorphItem it)
    {
        if (it.Big is not null) return it.Big;
        var view = BigCard(it.Item, false);
        AbsoluteLayout.SetLayoutBounds((BindableObject)view, new Rect(0, 0, BigW, BigH));
        _morph.Add(view);
        it.Big = view;
        return view;
    }

    private DesignCanvas EnsureSmall(MorphItem it)
    {
        if (it.Small is not null) return it.Small;
        var view = SmallCard(it.Item);
        AbsoluteLayout.SetLayoutBounds((BindableObject)view, new Rect(0, 0, CellW, CellH));
        _morph.Add(view);
        it.Small = view;
        return view;
    }

    /// <summary>Lays every card out for a point of the transition (0 = big cards, 1 = small squares).</summary>
    private void ApplyMorph(double t)
    {
        _t = t;
        var count = _items.Count;
        var bigStep = BigH + Gap;
        var smallStep = CellH + Gap;
        var rows = (count + 2) / 3;
        _morph.HeightRequest = Math.Max(1, Lerp(count * bigStep, rows * smallStep, t) - Gap);
        _morph.WidthRequest = BigW;
        if (_anchor >= 0 && _anchor < count)
        {
            // The card under the fingers stays under the fingers while the layout changes.
            var centerY = Lerp(_anchor * bigStep + BigH / 2, _anchor / 3 * smallStep + CellH / 2, t);
            var itemH = Lerp(BigH, CellH, t);
            var target = Math.Max(0, centerY + _anchorFrac * itemH + 219 * _k - _focusY);
            _ = _scrollView.ScrollToAsync(0, target, false);
        }
        for (var i = 0; i < count; i++)
        {
            var bigCenterX = BigW / 2;
            var bigCenterY = i * bigStep + BigH / 2;
            var smallCenterX = i % 3 * (CellW + ColGap) + CellW / 2;
            var smallCenterY = i / 3 * smallStep + CellH / 2;
            var x = Lerp(bigCenterX, smallCenterX, t);
            var y = Lerp(bigCenterY, smallCenterY, t);
            if (_items[i].Big is { } big)
            {
                big.Scale = Lerp(1, CellW / BigW, t);
                big.TranslationX = x - BigW / 2;
                big.TranslationY = y - BigH / 2;
                big.Opacity = Math.Clamp(1 - t * 2.2, 0, 1);
            }
            if (_items[i].Small is { } small)
            {
                small.Scale = Lerp(2.4, 1, t);
                small.TranslationX = x - CellW / 2;
                small.TranslationY = y - CellH / 2;
                small.Opacity = Math.Clamp((t - 0.35) * 2.2, 0, 1);
            }
        }
    }

    /// <summary>At rest only the cards of the current layout are shown and touchable.</summary>
    private void SetRest(bool small)
    {
        foreach (var it in _items)
        {
            if (it.Big is { } big)
            {
                big.IsVisible = !small;
                big.InputTransparent = small;
            }
            if (it.Small is { } square)
            {
                square.IsVisible = small;
                square.InputTransparent = !small;
            }
        }
        ApplyMorph(small ? 1 : 0);
    }

    /// <summary>Builds the other layout a little at a time, so the first pinch finds it ready.</summary>
    private void PrebuildOther()
    {
        var token = ++_prebuildToken;
        var index = 0;
        void Step()
        {
            if (token != _prebuildToken) return;
            for (var n = 0; n < 6 && index < _items.Count; n++, index++)
            {
                var it = _items[index];
                if (_small) { if (it.Big is null) EnsureBig(it).IsVisible = false; }
                else if (it.Small is null) EnsureSmall(it).IsVisible = false;
            }
            if (index < _items.Count) Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(30), Step);
            else ApplyMorph(_t);
        }
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(500), Step);
    }

    /// <summary>The cards follow the fingers: the big ones shrink into squares, or the squares grow into big cards.</summary>
    private void OnPinchBegan(float xPixels, float yPixels)
    {
        var density = DeviceDisplay.Current.MainDisplayInfo.Density;
        _focusX = xPixels / density;
        _focusY = yPixels / density;
    }

    /// <summary>Finds the card under the fingers when the pinch starts.</summary>
    private void FindAnchor()
    {
        _anchor = -1;
        _anchorFrac = 0;
        if (_items.Count == 0) return;
        var y = _focusY + _scrollView.ScrollY - 219 * _k;
        var x = _focusX - 13 * _k;
        int index;
        double center, height;
        if (_small)
        {
            var col = (int)Math.Clamp(Math.Floor(x / (CellW + ColGap)), 0, 2);
            var row = (int)Math.Max(0, Math.Floor(y / (CellH + Gap)));
            index = row * 3 + col;
            height = CellH;
            center = row * (CellH + Gap) + CellH / 2;
        }
        else
        {
            index = (int)Math.Max(0, Math.Floor(y / (BigH + Gap)));
            height = BigH;
            center = index * (BigH + Gap) + BigH / 2;
        }
        _anchor = Math.Min(index, _items.Count - 1);
        if (_anchor != index) return;
        _anchorFrac = Math.Clamp((y - center) / height, -0.5, 0.5);
    }

    private void OnPinchChanged(float total)
    {
        if (Parent is null || _detail is not null || _animating || _items.Count == 0) return;
        if (!_pinching)
        {
            _pinching = true;
            FindAnchor();
            _prebuildToken++;
            foreach (var it in _items)
            {
                EnsureBig(it).IsVisible = true;
                EnsureSmall(it).IsVisible = true;
                it.Big!.InputTransparent = true;
                it.Small!.InputTransparent = true;
            }
        }
        var t = _small ? 1 - Math.Clamp((total - 1) / 0.45, 0, 1) : Math.Clamp((1 - total) / 0.45, 0, 1);
        ApplyMorph(t);
    }

    private void OnPinch(float total)
    {
        if (!_pinching) return;
        _pinching = false;
        _animating = true;
        var target = _small ? (_t < 0.65 ? 0.0 : 1.0) : (_t > 0.35 ? 1.0 : 0.0);
        var animation = new Animation(ApplyMorph, _t, target, Easing.CubicOut);
        animation.Commit(this, "morph", 16, 260, Easing.CubicOut, (_, _) =>
        {
            _small = target >= 1;
            _animating = false;
            SetRest(_small);
            _anchor = -1;
            PrebuildOther();
        });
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

    /// <summary>A new sheet to fill in by hand, without a counter: the same menu as a new hunt (game, Pokémon, method).</summary>
    private void AddByHand() => _page.ShowCreateCatch(new ShinyCatch { Species = 0, Ball = 4, CaughtUtc = DateTime.UtcNow }, true, 0);

    private void LeaveDetail()
    {
        _note?.Unfocus();
        if (_detail is { } item)
        {
            // A sheet that was never given a Pokémon is dropped.
            if (item.Species == 0) _page.Store.Remove(item);
            else _page.Store.Save();
        }
        _detail = null;
        Rebuild();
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
        _items = [];
        _prebuildToken++;
        _pinching = false;
        _note = null;
        _stack = new VerticalStackLayout { Spacing = 17 * _k };
        _host.Add(_stack);

        if (_detail is { } caught)
        {
            _stack.Add(BigCard(caught, true));
            return;
        }

        var query = _search.Text?.Trim() ?? "";
        IEnumerable<ShinyCatch> items = _page.Store.Catches.Where(c => c.Species > 0);
        if (query.Length > 0)
            items = items.Where(c => TextFold.Has(c.Name, query) || TextFold.Has(ShinyUi.SpeciesName(_page.Data, c.Species), query));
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
                    ? "Ta collection est vide. Quand tu attrapes un chromatique, touche l'étincelle de sa chasse, ou ajoute-le à la main avec +."
                    : "Aucun chromatique ne correspond à la recherche.",
                FontFamily = ShinyUi.FontName,
                FontSize = 19,
                TextColor = Colors.White,
                HorizontalTextAlignment = TextAlignment.Center,
                Margin = new Thickness(30, 60),
            });
            return;
        }
        _host.Children.Clear();
        _builtFor = _k;
        _morph.Children.Clear();
        _items = [.. list.Select(c => new MorphItem(c))];
        foreach (var it in _items)
        {
            if (_small) EnsureSmall(it);
            else EnsureBig(it);
        }
        _host.Add(_morph);
        SetRest(_small);
        PrebuildOther();
    }

    // ── Cards ────────────────────────────────────────────────────────────────

    private static ImageSource StarSource(bool on) => ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync(on ? "rotomphone/summary/summary_star_on.png" : "rotomphone/summary/summary_star_off.png").GetAwaiter().GetResult());

    /// <summary>The favourite star: only the star changes when it is touched, the rest of the screen stays still.</summary>
    private void AddStar(DesignCanvas card, ShinyCatch item, double x, double y, double w, double h)
    {
        var image = ShinyArt.Raw(item.Favorite ? "rotomphone/summary/summary_star_on.png" : "rotomphone/summary/summary_star_off.png");
        card.Place(image, x, y, w, h);
        card.Tap(x - 8, y - 8, w + 16, h + 16, () =>
        {
            item.Favorite = !item.Favorite;
            image.Source = StarSource(item.Favorite);
            _page.Store.Save();
        });
    }

    private string Shown(ShinyCatch item) => item.Name.Length > 0 ? item.Name : item.Species > 0 ? ShinyUi.SpeciesName(_page.Data, item.Species) : "Surnom";

    /// <summary>A line of the card: a text that is touched to be changed.</summary>
    private void Field(DesignCanvas card, string text, bool placeholder, double x, double y, double w, double h, double max, TextAlignment align, Action? edit)
    {
        var label = card.Text(text, x, y, w, h, Fit(text, w, max), align: align);
        if (placeholder) label.TextColor = ShinyUi.Muted;
        if (edit is not null) card.Tap(x, y, w, h, edit);
    }

    private DesignCanvas BigCard(ShinyCatch item, bool memo)
    {
        var height = memo ? 1447.0 : 914.0;
        var card = new DesignCanvas(1054, height);
        card.Place(ShinyArt.Of(memo ? "shiny_collection_memo.webp" : "shiny_collection_card.webp"), 0, 0, 1054, height);
        var game = ShinyOdds.Game(item.GameId);
        var method = game is null ? null : ShinyOdds.Method(game, item.MethodId);

        if (item.Species > 0)
        {
            var mon = new SpriteImage { InputTransparent = true };
            mon.ShowShiny(_page.Sprites, item.Species);
            card.Place(mon, 289, 116, 477, 442);
        }
        card.Place(ShinyArt.Ball(item.Ball), 73, 51, 65, 65);
        Field(card, Shown(item), item.Name.Length == 0, 66, 39, 340, 89, 53, TextAlignment.Center, memo ? () => _ = EditNameAsync(item) : null);
        if (memo) card.Tap(66, 39, 84, 89, () => _ = EditBallAsync(item));

        var time = ShinyUi.Duration(item.TotalMs);
        var encounters = item.Encounters.ToString();
        card.Text("Temps de chasse", 65, 533, 269, 66, Fit("Temps de chasse", 269, 21), align: TextAlignment.Center);
        card.Text("Nombre de rencontre", 770, 533, 219, 66, Fit("Nombre de rencontre", 219, 21), align: TextAlignment.Center);
        Field(card, time, false, 65, 577, 269, 66, 46, TextAlignment.Center, memo ? () => _ = EditTimeAsync(item) : null);
        Field(card, encounters, false, 770, 577, 219, 66, 46, TextAlignment.Center, memo ? () => _ = EditEncountersAsync(item) : null);

        var species = item.Species > 0 ? ShinyUi.SpeciesName(_page.Data, item.Species) : "Choisir…";
        Field(card, species, item.Species == 0, 575, 653, 414, 66, 34, TextAlignment.End, null);
        Field(card, game?.Name ?? "Choisir…", game is null, 575, 713, 414, 66, 34, TextAlignment.End, memo ? () => _page.ShowCreateCatch(item, false, 0) : null);
        Field(card, method?.Name ?? "Choisir…", method is null, 575, 773, 414, 66, 34, TextAlignment.End, memo ? () => _page.ShowCreateCatch(item, false, 2) : null);
        Field(card, LongDate(item.CaughtUtc), false, 575, 833, 414, 66, 34, TextAlignment.End, memo ? () => _ = EditDateAsync(item) : null);

        if (memo)
        {
            _note = new Editor
            {
                Text = item.Description,
                Placeholder = "Touche ici pour écrire une note…",
                PlaceholderColor = ShinyUi.Muted,
                FontFamily = ShinyUi.FontName,
                TextColor = Colors.White,
                BackgroundColor = Colors.Transparent,
                AutoSize = EditorAutoSizeOption.Disabled,
                MaxLength = 3000,
            };
            var note = _note;
            note.TextChanged += (_, e) => item.Description = e.NewTextValue ?? "";
            note.Unfocused += (_, _) => _page.Store.Save();
#if ANDROID
            // The note scrolls inside its box instead of the page taking the finger.
            note.HandlerChanged += (_, _) =>
            {
                if (note.Handler?.PlatformView is Android.Widget.EditText edit)
                    edit.Touch += (_, e) =>
                    {
                        if (e.Event?.Action is Android.Views.MotionEventActions.Down or Android.Views.MotionEventActions.Move)
                            edit.Parent?.RequestDisallowInterceptTouchEvent(true);
                        e.Handled = false;
                    };
            };
#endif
            card.Place(note, 55, 955, 944, 440, 38);
        }
        else
        {
            card.Tap(0, 0, 1054, 914, () =>
            {
                _detail = item;
                Rebuild();
            });
        }
        AddStar(card, item, 915, 46, 66, 63);
        return card;
    }

    private DesignCanvas SmallCard(ShinyCatch item)
    {
        var card = new DesignCanvas(322, 430);
        card.Place(ShinyArt.Of("shiny_collection_small.webp"), 0, 0, 322, 430);
        var mon = new SpriteImage { InputTransparent = true };
        mon.ShowShiny(_page.Sprites, item.Species);
        card.Place(mon, 47, 59, 234, 217);
        card.Place(ShinyArt.Ball(item.Ball), 20, 345, 58, 58);
        var name = Shown(item);
        card.Text(name, 8, 326, 294, 96, Fit(name, 294, 52), align: TextAlignment.End);
        card.Tap(0, 0, 322, 430, () =>
        {
            _detail = item;
            Rebuild();
        });
        AddStar(card, item, 266, 28, 40, 38);
        return card;
    }

    // ── Editing: every piece of information is changed by touching it ────────

    private async Task EditNameAsync(ShinyCatch item)
    {
        var name = await _page.AskAsync("Surnom", "Comment s'appelle ce chromatique ?", item.Name, false);
        if (name is null) return;
        item.Name = name.Trim();
        Done();
    }

    private async Task EditBallAsync(ShinyCatch item)
    {
        if (await BallPicker.ChooseAsync(_page, item.Ball) is not { } ball) return;
        item.Ball = ball;
        Done();
    }

    private async Task EditEncountersAsync(ShinyCatch item)
    {
        var count = await _page.AskAsync("Rencontres", "Nombre de rencontres.", item.Encounters.ToString(), true);
        if (!int.TryParse(count, out var value) || value < 0) return;
        item.Encounters = value;
        Done();
    }

    private async Task EditTimeAsync(ShinyCatch item)
    {
        var time = await _page.AskAsync("Temps de chasse", "Durée de la chasse (h:mm:ss).", ShinyUi.Clock(item.TotalMs), false);
        if (ShinyUi.ParseDuration(time) is not { } milliseconds) return;
        item.TotalMs = milliseconds;
        Done();
    }

    private async Task EditDateAsync(ShinyCatch item)
    {
        var local = item.CaughtUtc.ToLocalTime();
        var text = await _page.AskAsync("Date de capture", "Jour, mois, année et heure (jj/mm/aaaa hh:mm:ss).", local.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture), false);
        if (text is null) return;
        if (!DateTime.TryParseExact(text.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            await _page.NoticeAsync("Date", "Je n'ai pas compris cette date. Écris-la comme 31/10/2026 23:48:56.");
            return;
        }
        item.CaughtUtc = DateTime.SpecifyKind(parsed, DateTimeKind.Local).ToUniversalTime();
        Done();
    }

    private void Done()
    {
        _page.Store.Save();
        Rebuild();
    }
}

/// <summary>The ShinyDex: the Pokédex screen of the home page, with the blue card, the shiny background and the HOME models.</summary>
public sealed class ShinyDexView : ContentView
{
    private readonly ShinyHuntPage _page;
    private readonly PokedexView _dex;
    private readonly Label _summary;
    private readonly Border _searchBox;
    private readonly Entry _search;
    private readonly Label _hint;
    private Image _filterIcon = new();
    private bool _onlyOwned;
    private HashSet<int> _owned = [];
    private int _hintToken;

    public ShinyDexView(ShinyHuntPage page, IBankService bank)
    {
        _page = page;
        SafeAreaEdges = SafeAreaEdges.None;

        _dex = new PokedexView(bank);
        _dex.UseShinyLook(page.Sprites, id => _owned.Contains(id), "shiny/shiny_dex_card.png", "shiny/shiny_counter_background.webp");
        _dex.PickCard = OpenCard;

        var title = new DesignCanvas(1080, 149) { InputTransparent = true, VerticalOptions = LayoutOptions.Start };
        title.Place(ShinyArt.Of("shiny_icon_dex.png"), 330, 40, 58, 66);
        title.Text("Shiny Dex", 0, 36, 1080, 80, 58, bold: true);
        _summary = title.Text("", 0, 100, 1080, 44, 30);

        var bar = new DesignCanvas(1080, 213) { VerticalOptions = LayoutOptions.End, InputTransparent = true, CascadeInputTransparent = false };
        bar.Place(ShinyArt.Of("shiny_counter_bar.webp"), 61, 0, 958, 157);
        bar.Place(ShinyArt.Of("shiny_icon_sort.png"), 128, 57, 55, 53);
        bar.Place(ShinyArt.Of("shiny_icon_search.png"), 341, 45, 67, 65);
        _filterIcon = bar.Place(ShinyArt.Of("shiny_counter_sparkle.png"), 672, 48, 67, 67);
        _filterIcon.Opacity = 0.55;
        bar.Tap(640, 25, 125, 120, () =>
        {
            _onlyOwned = !_onlyOwned;
            _filterIcon.Opacity = _onlyOwned ? 1 : 0.55;
            _dex.Query.Registered = _onlyOwned ? true : null;
            _dex.Rebuild();
            ShowHint(_onlyOwned ? "Seulement mes chromatiques" : "Tous les Pokémon");
        });
        bar.Tap(95, 25, 120, 120, () =>
        {
            var byName = _dex.Query.Sort != DexSort.Name;
            _dex.Query.Sort = byName ? DexSort.Name : DexSort.Number;
            _dex.Rebuild();
            ShowHint(byName ? "Tri : par nom" : "Tri : par numéro");
        });
        bar.Tap(305, 25, 125, 120, ToggleSearch);
        bar.Tap(470, 0, 140, 157, () => _page.BackFromDex());

        _search = new Entry
        {
            Placeholder = "Nom du Pokémon…",
            FontFamily = ShinyUi.FontName,
            TextColor = Colors.White,
            PlaceholderColor = ShinyUi.Muted,
            BackgroundColor = Colors.Transparent,
        };
        _search.TextChanged += (_, _) =>
        {
            _dex.Query.Name = _search.Text?.Trim() ?? "";
            _dex.Rebuild();
        };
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
        root.Add(_dex);
        root.Add(title);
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
    private async void OpenCard(DexCard card)
    {
        var species = card.Line.Number;
        if (_owned.Contains(species))
        {
            var caught = _page.Store.Catches.Where(c => c.Species == species).OrderByDescending(c => c.CaughtUtc).FirstOrDefault();
            if (caught is not null) _page.OpenCatch(caught);
            return;
        }
        await _page.Navigation.PushAsync(new PokedexEntryPage(DexCatalog.All, Math.Max(0, card.Line.Number - 1)));
    }

    public void Rebuild()
    {
        _owned = [.. _page.Store.Catches.Where(c => c.Species > 0).Select(c => c.Species)];
        _summary.Text = $"{_owned.Count} / {CryCatalog.LastSpecies}";
        _dex.Rebuild();
    }
}
