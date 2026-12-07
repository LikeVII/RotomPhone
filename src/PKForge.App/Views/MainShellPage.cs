using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
using Plugin.Maui.Rive;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The new main screen of Rotom Phone: three screens side by side (Pokédex, Accueil, Pokémon) that you swipe between,
/// a tab indicator at the top, and one Rotom button at the bottom that opens a circular menu.
/// Positions come from the Figma frame "01 Accueil" (1080 x 2400 design units), scaled to the phone width
/// and anchored to the bottom. For now only the shell is real; the three screens are placeholders.
/// </summary>
public sealed class MainShellPage : ContentPage
{
    private const float DesignW = 1080f, DesignH = 2400f;
    private const int Pokedex = 0, Home = 1, Pokemon = 2;

    // Centres of the three tab names in the design (x, in design units).
    private static readonly float[] TabCentres = [126.5f, 532.5f, 941f];
    private static readonly string[] TabNames = ["Pokédex", "Accueil", "Pokémon"];
    private static readonly Color TabRed = Color.FromArgb("#D9291C");

    private sealed record MenuButton(string Asset, string Label, float X, float Y, bool Dim, Func<Task> Action);

    private static readonly string[] AssetNames =
    [
        "menu_close_button", "rotom_menu_body", "menu_home_compteur", "menu_home_shiny", "menu_home_equipe",
        "menu_home_camera", "menu_home_carte", "menu_home_pokewalker", "menu_home_parametres",
        "shell_tabbar_background", "menu_pokemon_recherche", "menu_pokemon_boites", "menu_pokemon_ajouter",
        "menu_pokedex_rechercher", "menu_pokedex_trier", "menu_pokedex_autres", "menu_pokedex_par_jeu",
    ];

    private readonly Grid _host = new() { IsClippedToBounds = true, SafeAreaEdges = SafeAreaEdges.None };
    private readonly Grid _strip = new() { HorizontalOptions = LayoutOptions.Start, SafeAreaEdges = SafeAreaEdges.None };
    private readonly AbsoluteLayout _tabLayer = new() { SafeAreaEdges = SafeAreaEdges.None };
    private readonly Grid _bar = new() { SafeAreaEdges = SafeAreaEdges.None };
    private readonly Label[] _tabLabels = new Label[3];
    private readonly BoxView _underline = new() { Color = TabRed };
    private readonly SKCanvasView _barBack = new();
    private readonly HomeTopView _homeTop;
    private readonly HomeSceneView _scene;
    private readonly IBankService _bank;
    private readonly ISpriteService _sprites;
    private readonly Grid _homePane;
    private Grid? _rootGrid;
    private RiveAnimationView? _rive;
    private IDispatcherTimer? _timer;
    private double _panTotal;
    private readonly SKCanvasView _button;
    private readonly SKCanvasView _menu;
    private readonly MenuButton[] _homeButtons;
    private readonly MenuButton[] _pokemonButtons;
    private readonly MenuButton[] _pokedexButtons;
    private readonly PokedexView _dex;
    private readonly Grid _pokedexPane;
    private PokedexPanel? _dexSearch, _dexSort;
    private readonly PokemonBoxesView _boxes;
    private readonly Grid _pokemonPane;
    private PokemonSearchPanel? _search;

    private double _width;
    private int _index = Home;
    private bool _menuOpen;
    private bool _busy;
    private float _progress;
    private double _lastPosition = -1;

    public MainShellPage(IBankService bank, TrainerProfileStore profiles, ISpriteService sprites)
    {
        _bank = bank;
        ComparisonView.Owned = () => [.. _bank.GetAll().Select(e => e.Info.Species)];
        _sprites = sprites;
        BackgroundColor = Color.FromArgb("#9ADDDA");
        SafeAreaEdges = SafeAreaEdges.None; // the screens go all the way to the top of the phone
        NavigationPage.SetHasNavigationBar(this, false);

        _homeButtons =
        [
            new("menu_home_compteur", "Compteur", 104f, 1919f, false, () => OpenShinyAsync(0)),
            new("menu_home_shiny", "Shiny", 329f, 1776f, false, () => OpenShinyAsync(1)),
            new("menu_home_equipe", "Équipe", 609f, 1776f, false, () => SoonAsync("Équipe")),
            new("menu_home_camera", "Caméra", 832f, 1919f, false, () => Navigation.PushAsync(new CameraPage(KnownMoves))),
            new("menu_home_pokewalker", "Pokéwalker", 469f, 1461f, false, () => SoonAsync("Pokéwalker")),
            new("menu_home_parametres", "Paramètres", 789f, 1531f, false, OpenSettingsAsync),
            new("menu_home_carte", "Cartes", 149f, 1531f, false, () => SoonAsync("Cartes")),
        ];

        _boxes = new PokemonBoxesView(bank, sprites)
        {
            OpenSummary = entry => _ = OpenSummaryAsync(entry),
            DragBegan = BeginPan,
            DragMoved = MovePan,
            DragEnded = total => EndPan(total),
        };
        _pokemonButtons =
        [
            new("menu_pokemon_recherche", "Recherche", 172f, 1870f, false, OpenSearchAsync),
            new("menu_pokemon_boites", "Boîtes", 469f, 1762f, false, () => { _boxes.ShowOverview(); return Task.CompletedTask; }),
            new("menu_pokemon_ajouter", "Ajouter", 766f, 1870f, false, () => { _boxes.AddBox(); return Task.CompletedTask; }),
        ];

        _pokedexButtons =
        [
            new("menu_pokedex_rechercher", "Rechercher", 104f, 1919f, false, () => OpenDexPanel(DexPanelMode.Search)),
            new("menu_pokedex_trier", "Trier", 329f, 1776f, false, () => OpenDexPanel(DexPanelMode.Sort)),
            new("menu_pokedex_autres", "Autres Dex", 609f, 1776f, false, () => Navigation.PushAsync(new OtherDexPage(KnownEverything))),
            new("menu_pokedex_par_jeu", "Pokédex par jeu", 832f, 1919f, false, () => Navigation.PushAsync(new GameDexMenuPage(_bank, KnownMoves, OwnedByGame))),
        ];

        // The three screens, side by side in one strip.
        for (var i = 0; i < 3; i++) _strip.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        _dex = new PokedexView(bank)
        {
            OpenEntry = (list, index, slug) => _ = Navigation.PushAsync(new PokedexEntryPage(list, index, slug, KnownMoves)),
            DragBegan = BeginPan,
            DragMoved = MovePan,
            DragEnded = total => EndPan(total),
        };
        _pokedexPane = new Grid { SafeAreaEdges = SafeAreaEdges.None, BackgroundColor = Color.FromArgb("#E5435F"), Children = { _dex } };
        AddPane(Pokedex, _pokedexPane);
        _homeTop = new HomeTopView(bank, profiles) { VerticalOptions = LayoutOptions.Start };
        var homePane = (Grid)BuildPane("#9ADDDA", "Accueil", "", "Ancien accueil (temporaire)", () => OpenAsync<RotomHomePage>());
        _scene = new HomeSceneView(bank, sprites)
        {
            OpenProfile = () => _ = OpenPageAsync<RotomProfilePage>(),
            OpenSummary = entry => _ = OpenSummaryAsync(entry),
            MouthChanged = open => _homeTop.MouthOpen = open,
            DragBegan = BeginPan,
            DragMoved = MovePan,
            DragEnded = total => EndPan(total),
        };
        homePane.Insert(0, _scene);
        homePane.Add(_homeTop);
        _homePane = homePane;
        AddPane(Home, homePane);
        _pokemonPane = new Grid { SafeAreaEdges = SafeAreaEdges.None, BackgroundColor = Color.FromArgb("#8FD0B5"), Children = { _boxes } };
        AddPane(Pokemon, _pokemonPane);
        _host.Add(_strip);
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += OnPan;
        _host.GestureRecognizers.Add(pan);
        _host.SizeChanged += (_, _) => Relayout(_host.Width);

        // The tab bar at the top.
        _barBack.PaintSurface += OnPaintBar;
        _bar.VerticalOptions = LayoutOptions.Start;
        _bar.Add(_barBack);
        _bar.Add(_tabLayer);
        for (var i = 0; i < 3; i++)
        {
            var index = i;
            var label = new Label
            {
                Text = TabNames[i],
                FontFamily = ShinyUi.FontName,
                TextColor = Colors.White,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => { if (!_menuOpen) GoTo(index); };
            label.GestureRecognizers.Add(tap);
            _tabLabels[i] = label;
            _tabLayer.Add(label);
        }
        _tabLayer.Add(_underline);

        // The Rotom button (always there, above the three screens) and the menu it opens.
        _button = new SKCanvasView
        {
            EnableTouchEvents = true,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
        };
        _button.PaintSurface += OnPaintButton;
        _button.Touch += OnButtonTouch;
        _menu = new SKCanvasView { EnableTouchEvents = true, IsVisible = false };
        _menu.PaintSurface += OnPaintMenu;
        _menu.Touch += OnMenuTouch;

        var root = new Grid { SafeAreaEdges = SafeAreaEdges.None };
        _rootGrid = root;
        root.Add(_host);
        root.Add(_bar);
        root.Add(_button);
        root.Add(_menu);
        Content = root;

        _ = RotomAssets.WarmAsync(AssetNames.Select(AssetPath).Concat(HomeTopView.AssetNames).Concat(HomeSceneView.AssetNames).Concat(PokemonBoxesView.AssetNames).Concat(PokedexView.AssetNames)).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(Redraw));
        _ = RotomFont.WarmAsync().ContinueWith(_ => MainThread.BeginInvokeOnMainThread(Redraw));
    }

    private static string AssetPath(string name) => $"rotomphone/shell/{name}.png";

    // ── Layout ───────────────────────────────────────────────────────────────

    private void AddPane(int column, View pane)
    {
        Grid.SetColumn(pane, column);
        _strip.Add(pane);
    }

    /// <summary>The glass strip behind the tab names: the picture shell_tabbar_background.png when it exists, otherwise a plain blue band.</summary>
    private void OnPaintBar(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var w = (float)e.Info.Width;
        var h = (float)e.Info.Height;
        var image = RotomAssets.Get(AssetPath("shell_tabbar_background"));
        if (image is null)
        {
            using var fill = new SKPaint { Color = SKColor.Parse("#D98CC8E6"), IsAntialias = true };
            var radius = 28f * (h / (float)Math.Max(1, _bar.Height));
            canvas.DrawRoundRect(new SKRect(0f, -radius, w, h), radius, radius, fill);
            return;
        }
        canvas.DrawImage(image, new SKRect(0f, 0f, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
    }

    private static View BuildPane(string colour, string title, string note, string? buttonText, Func<Task>? action)
    {
        var stack = new VerticalStackLayout { Spacing = 14, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center };
        stack.Add(ShinyUi.Txt(title, 30, bold: true, align: TextAlignment.Center));
        if (note.Length > 0) stack.Add(ShinyUi.Txt(note, 16, align: TextAlignment.Center));
        if (buttonText is not null && action is not null)
        {
            var button = ShinyUi.Wide(buttonText);
            button.Padding = new Thickness(18, 0);
            button.Clicked += async (_, _) =>
            {
                try { await action(); }
                catch (Exception error) { AppLog.Warn("shell", $"Opening a page failed: {error.Message}"); }
            };
            stack.Add(button);
        }
        if (title == "Accueil") { stack.VerticalOptions = LayoutOptions.End; stack.HorizontalOptions = LayoutOptions.Start; stack.Margin = new Thickness(12, 0, 0, 16); stack.Children.RemoveAt(0); }
        return new Grid { SafeAreaEdges = SafeAreaEdges.None, BackgroundColor = Color.FromArgb(colour), Children = { stack } };
    }

    private void Relayout(double width)
    {
        if (width <= 0 || Math.Abs(width - _width) < 0.5) return;
        _width = width;
        var k = width / DesignW;
        _strip.WidthRequest = width * 3;
        foreach (var child in _strip.Children)
            if (child is VisualElement pane) pane.WidthRequest = width;

        // The glass strip is 2160 x 226 pixels: 1080 x 113 design units, starting at the very top of the screen.
        const double inset = 0;
        _bar.HeightRequest = DesignBar(k);
        _bar.Padding = 0;
        _tabLayer.Margin = new Thickness(0, inset, 0, 0);
        for (var i = 0; i < 3; i++)
        {
            _tabLabels[i].FontSize = 34 * k;
            AbsoluteLayout.SetLayoutBounds(_tabLabels[i], new Rect(TabCentres[i] * k - 110 * k, 0, 220 * k, 70 * k));
        }
        _underline.HeightRequest = Math.Max(2, 4 * k);
        _underline.WidthRequest = 192 * k;

        _homeTop.HeightRequest = HomeTopView.DesignHeight * k;
        _homeTop.Margin = new Thickness(0, inset, 0, 0);
        _button.WidthRequest = 300 * k;
        _button.HeightRequest = 360 * k;

        _lastPosition = -1;
        SetOffset(-_index * _width);
        Redraw();
    }

    private static double DesignBar(double k) => 113 * k;

    private void UpdateTabs(double position)
    {
        if (Math.Abs(position - _lastPosition) < 0.001) return;
        _lastPosition = position;
        var k = _width / DesignW;
        var low = Math.Clamp((int)Math.Floor(position), 0, 1);
        var t = position - low;
        var centre = TabCentres[low] + (TabCentres[low + 1] - TabCentres[low]) * t;
        AbsoluteLayout.SetLayoutBounds(_underline, new Rect((centre - 96) * k, 68 * k, 192 * k, Math.Max(2, 4 * k)));
        var near = (int)Math.Round(Math.Clamp(position, 0, 2));
        for (var i = 0; i < 3; i++) _tabLabels[i].TextColor = i == near ? TabRed : Colors.White;
    }

    // ── Swiping between the three screens ────────────────────────────────────

    private void SetOffset(double x)
    {
        _strip.TranslationX = x;
        UpdateTabs(_width > 0 ? -x / _width : _index);
    }

    private void OnPan(object? sender, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Started:
                BeginPan();
                break;
            case GestureStatus.Running:
                MovePan(e.TotalX);
                break;
            case GestureStatus.Completed:
                EndPan(_panTotal);
                break;
            case GestureStatus.Canceled:
                EndPan(0);
                break;
        }
    }

    private void BeginPan()
    {
        if (_menuOpen || _width <= 0) return;
        this.AbortAnimation("shellPager");
    }

    private void MovePan(double total)
    {
        if (_menuOpen || _width <= 0) return;
        // The finishing event reports no distance on Android, so the last running value is kept.
        _panTotal = total;
        var raw = -_index * _width + total;
        // Past the first or last screen the strip resists (those swipes wrap around).
        if (raw > 0) raw *= 0.3;
        else if (raw < -2 * _width) raw = -2 * _width + (raw + 2 * _width) * 0.3;
        SetOffset(raw);
    }

    private void EndPan(double total)
    {
        _panTotal = 0;
        if (_menuOpen || _width <= 0) return;
        var target = _index;
        if (total < -_width * 0.2) target++;
        else if (total > _width * 0.2) target--;
        if (target < 0) _ = WrapToAsync(Pokemon);
        else if (target > 2) _ = WrapToAsync(Pokedex);
        else GoTo(target);
    }

    /// <summary>Pokédex and Pokémon are neighbours: swiping past one lands on the other, with a quick fade.</summary>
    private async Task WrapToAsync(int index)
    {
        await _strip.FadeToAsync(0, 90, Easing.CubicIn);
        _index = index;
        if (index == Pokemon) _boxes.Refresh();
        if (index == Pokedex) _dex.Refresh();
        this.AbortAnimation("shellPager");
        SetOffset(-index * _width);
        await _strip.FadeToAsync(1, 130, Easing.CubicOut);
    }

    private void GoTo(int index)
    {
        _index = index;
        if (index == Pokemon) _boxes.Refresh();
        if (index == Pokedex) _dex.Refresh();
        this.AbortAnimation("shellPager");
        var from = _strip.TranslationX;
        var to = -index * _width;
        if (Math.Abs(from - to) < 0.5) { SetOffset(to); return; }
        new Animation(v => SetOffset(v), from, to, Easing.CubicOut).Commit(this, "shellPager", 16, 220);
    }

    // ── The Rotom button and the circular menu ───────────────────────────────

    private MenuButton[] CurrentButtons => _index switch { Home => _homeButtons, Pokemon => _pokemonButtons, Pokedex => _pokedexButtons, _ => Array.Empty<MenuButton>() };

    private void Redraw()
    {
        _button.InvalidateSurface();
        _menu.InvalidateSurface();
    }

    private static void DrawPicture(SKCanvas canvas, string name, SKRect dest, float alpha)
    {
        var image = RotomAssets.Get(AssetPath(name));
        if (image is null || alpha <= 0.001f) return;
        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(Math.Clamp(alpha, 0f, 1f) * 255)) };
        canvas.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
    }

    /// <summary>The closed Rotom: a small canvas at the bottom centre (design x 390..690, y 2040..2400).</summary>
    private void OnPaintButton(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var k = e.Info.Width / 300f;
        DrawPicture(canvas, "rotom_menu_body", new SKRect(85f * k, 15f * k, 215f * k, 332f * k), 1f);
    }

    private void OnButtonTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        if (e.ActionType == SKTouchAction.Released) _ = OpenMenuAsync();
    }

    private void OnPaintMenu(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var p = _progress;
        if (p <= 0.001f) return;
        var info = e.Info;
        var k = info.Width / DesignW;
        var top = info.Height - DesignH * k;
        var slide = (1f - p) * 700f;
        var fade = Math.Clamp(p * 1.4f, 0f, 1f);

        canvas.Save();
        canvas.Translate(0, top);
        canvas.Scale(k);

        // The Rotom of the closed state fades out as the menu comes in.
        DrawPicture(canvas, "rotom_menu_body", new SKRect(475f, 2055f, 605f, 2372f), 1f - p);

        canvas.Save();
        canvas.Translate(0, slide);

        // The white disc that fades in from the top (from menu_panel.svg).
        using (var disc = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(fade * 255)) })
        {
            using var shader = SKShader.CreateLinearGradient(
                new SKPoint(540f, 1206f), new SKPoint(540f, 2396f),
                new SKColor[] { SKColors.White.WithAlpha(0), SKColors.White.WithAlpha(153), SKColors.White },
                new float[] { 0.142841f, 0.291158f, 1f }, SKShaderTileMode.Clamp);
            disc.Shader = shader;
            canvas.DrawCircle(540f, 2109f, 903f, disc);
        }

        // The two red rings (from menu_rings.svg).
        using (var ring = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5f,
            Color = SKColor.Parse("#FF5437").WithAlpha((byte)(fade * 255)),
        })
        {
            canvas.DrawCircle(539f, 2294f, 462.5f, ring);
            if (_index == Home) canvas.DrawCircle(538.5f, 2282.5f, 747f, ring);
        }

        // The buttons, each with its name above it.
        using var font = new SKFont(RotomFont.Face, 40f) { Edging = SKFontEdging.Antialias };
        using var shadow = new SKPaint
        {
            Color = SKColor.Parse("#1B3A5C").WithAlpha((byte)(fade * 150)), IsAntialias = true,
            Style = SKPaintStyle.Stroke, StrokeWidth = 7f, StrokeJoin = SKStrokeJoin.Round,
        };
        using var text = new SKPaint { Color = SKColors.White.WithAlpha((byte)(fade * 255)), IsAntialias = true };
        foreach (var b in CurrentButtons)
        {
            var alpha = fade * (b.Dim ? 0.45f : 1f);
            DrawPicture(canvas, b.Asset, new SKRect(b.X, b.Y, b.X + 140f, b.Y + 140f), alpha);
            var x = b.X + 70f;
            var y = b.Y - 16f;
            canvas.DrawText(b.Label, x, y, SKTextAlign.Center, font, shadow);
            canvas.DrawText(b.Label, x, y, SKTextAlign.Center, font, text);
        }
        canvas.Restore();

        // The close button stays at the bottom.
        DrawPicture(canvas, "menu_close_button", new SKRect(469f, 2142f, 609f, 2299f), p);
        canvas.Restore();
    }

    private void OnMenuTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        if (e.ActionType != SKTouchAction.Released || !_menuOpen || _busy) return;
        var size = _menu.CanvasSize;
        var k = size.Width / DesignW;
        var x = e.Location.X / k;
        var y = (e.Location.Y - (size.Height - DesignH * k)) / k;
        if (_progress >= 0.95f)
        {
            foreach (var b in CurrentButtons)
            {
                if (x >= b.X - 12 && x <= b.X + 152 && y >= b.Y - 60 && y <= b.Y + 152)
                {
                    _ = RunAsync(b);
                    return;
                }
            }
        }
        _ = CloseMenuAsync();
    }

    private Task AnimateMenuAsync(float to, uint length, Easing easing)
    {
        this.AbortAnimation("shellMenu");
        var done = new TaskCompletionSource();
        new Animation(v => { _progress = (float)v; _menu.InvalidateSurface(); }, _progress, to, easing)
            .Commit(this, "shellMenu", 16, length, finished: (_, _) => done.TrySetResult());
        return done.Task;
    }

    private async Task OpenMenuAsync()
    {
        if (_menuOpen || _busy) return;
        _menuOpen = true;
        _menu.IsVisible = true;
        _button.IsVisible = false;
        _menu.InvalidateSurface();
        await AnimateMenuAsync(1f, 260, Easing.CubicOut);
    }

    private async Task CloseMenuAsync()
    {
        if (!_menuOpen) return;
        _menuOpen = false;
        await AnimateMenuAsync(0f, 220, Easing.CubicIn);
        _menu.IsVisible = false;
        _button.IsVisible = true;
        _button.InvalidateSurface();
    }

    private async Task RunAsync(MenuButton button)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            await CloseMenuAsync();
            await button.Action();
        }
        catch (Exception error)
        {
            AppLog.Warn("shell", $"Menu action failed: {error.Message}");
        }
        finally
        {
            _busy = false;
        }
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _homeTop.Refresh();
        _scene.Refresh();
        _boxes.Refresh();
        _dex.Refresh();
        AttachRive();
        _timer ??= Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(100);
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        _timer.Start();
    }

    protected override void OnDisappearing()
    {
        _timer?.Stop();
        _scene.Pause();
        _boxes.Pause();
        _dex.Pause();
        DetachRive();
        base.OnDisappearing();
    }

    /// <summary>
    /// The animated background lives only while this page is on screen. Android destroys the page's views while
    /// another page covers it, and a Rive view brought back from that state crashes the app, so it is built fresh each time.
    /// </summary>
    private void AttachRive()
    {
        if (_rive is not null) return;
        try
        {
            var rive = new RiveAnimationView
            {
                ResourceName = "home_background",
                AutoPlay = true,
                Fit = RiveFitMode.Cover,
                RiveAlignment = RiveAlignmentMode.Center,
                InputTransparent = true,
            };
            _homePane.Insert(0, rive);
            _rive = rive;
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), ApplyBackgroundSpeed);
        }
        catch (Exception error)
        {
            AppLog.Warn("shell", $"Rive background unavailable: {error.Message}");
        }
    }

    private void DetachRive()
    {
        var rive = _rive;
        _rive = null;
        if (rive is null) return;
        try { _homePane.Remove(rive); }
        catch (Exception error) { AppLog.Warn("shell", $"Rive background removal failed: {error.Message}"); }
    }

    private void ApplyBackgroundSpeed()
    {
#if ANDROID
        try
        {
            // The plugin does not expose playback speed, so it is reached through Java reflection:
            // view.getController().setSpeed(speed). Any failure just leaves the normal speed.
            if (_rive?.Handler?.PlatformView is Java.Lang.Object native)
            {
                var controller = native.Class.GetMethod("getController", Array.Empty<Java.Lang.Class>())?.Invoke(native);
                controller?.Class.GetMethod("setSpeed", Java.Lang.Float.Type!)?.Invoke(controller, Java.Lang.Float.ValueOf(0.6f));
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("shell", $"Could not slow the background: {error.Message}");
        }
#endif
    }

    // Only the screen in view is animated.
    private void OnTick(object? sender, EventArgs e)
    {
        _scene.SetVisible(_index == Home && !_menuOpen);
        if (_index == Home && !_menuOpen) _homeTop.Tick();
    }

    protected override bool OnBackButtonPressed()
    {
        if (!_menuOpen) return base.OnBackButtonPressed();
        _ = CloseMenuAsync();
        return true;
    }

    // ── What the buttons do ──────────────────────────────────────────────────

    private static IServiceProvider Provider =>
        IPlatformApplication.Current?.Services ?? throw new InvalidOperationException("MAUI services are unavailable.");

    private async Task OpenAsync<TPage>() where TPage : Page
    {
        await Navigation.PushAsync(Provider.GetRequiredService<TPage>());
    }

    private async Task OpenPageAsync<TPage>() where TPage : Page
    {
        try { await Navigation.PushAsync(Provider.GetRequiredService<TPage>()); }
        catch (Exception error) { AppLog.Warn("shell", $"Opening a page failed: {error.Message}"); }
    }

    // From the summary: show the boxes with the Pokémon that have a move, a talent or a category highlighted.
    private void FindInBoxes(SummarySearch request)
    {
        HashSet<Guid> found = [];
        try
        {
            if (request.Kind == "category") found = SummaryNotes.Shared.EntriesWith(request.Category);
            else
            {
                foreach (var entry in _bank.GetAll())
                {
                    var pk = PKForge.Engine.EntityBytes.Parse(entry, _bank.GetData(entry.Id));
                    if (pk is null) continue;
                    var full = ((uint)pk.SID16 << 16) | pk.TID16;
                    var has = request.Kind switch
                    {
                        "move" => pk.Move1 == request.Id || pk.Move2 == request.Id || pk.Move3 == request.Id || pk.Move4 == request.Id,
                        "tid" => pk.TID16 == request.Id || full % 1000000 == request.Id,
                        "sid" => pk.SID16 == request.Id || full / 1000000 == request.Id,
                        _ => pk.Ability == request.Id,
                    };
                    if (has) found.Add(entry.Id);
                }
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("shell", $"Searching the boxes failed: {error.Message}");
        }
        _boxes.SetMatches(found);
        GoTo(Pokemon);
    }

    private async Task OpenSummaryAsync(BankEntry entry)
    {
        if (_rootGrid is null) return;
        try
        {
            var engine = Provider.GetRequiredService<ISaveEngine>();
            var summaries = Provider.GetRequiredService<IMonSummaryService>();
            // The Pokémon in the order of the boxes, so a swipe goes to the next one.
            var all = _bank.GetAll().OrderBy(e => e.Box).ThenBy(e => e.Slot).ToList();
            var index = Math.Max(0, all.FindIndex(e => e.Id == entry.Id));
            await Navigation.PushAsync(new PokemonSummaryPage(all, index, e => SummaryLoaders.FromBank(_bank, engine, summaries, e, false), _sprites, FindInBoxes));
        }
        catch (Exception error)
        {
            AppLog.Warn("shell", $"Opening the summary failed: {error.Message}");
        }
    }

    private async Task OpenShinyAsync(int tab)
    {
        var page = Provider.GetRequiredService<ShinyHuntPage>();
        page.ShowTab(tab);
        await Navigation.PushAsync(page);
    }

    private async Task OpenSettingsAsync()
    {
        var page = Provider.GetRequiredService<HomePage>();
        page.StartAction = HomeStartAction.Settings;
        await Navigation.PushAsync(page);
    }

    private Task OpenSearchAsync()
    {
        if (_search is null)
        {
            _search = new PokemonSearchPanel(_bank, Provider.GetRequiredService<IGameDataService>(), found => _boxes.SetMatches(found));
            _pokemonPane.Add(_search);
        }
        _search.Open();
        return Task.CompletedTask;
    }

    /// <summary>The moves currently known by the Pokémon of a species in the collection (a move is "registered" when one of them has it).</summary>
    private HashSet<int> KnownMoves(int species)
    {
        var moves = new HashSet<int>();
        try
        {
            foreach (var entry in _bank.GetAll().Where(e => e.Info.Species == species))
            {
                var pk = PKForge.Engine.EntityBytes.Parse(entry, _bank.GetData(entry.Id));
                if (pk is null) continue;
                foreach (var move in new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 })
                    if (move > 0) moves.Add(move);
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Could not read the moves of the collection: {error.Message}");
        }
        return moves;
    }

    // The game each Pokémon of the collection comes from, as PokeAPI version names (PKHeX origin game numbers).
    private static readonly Dictionary<int, string> OriginGames = new()
    {
        [1] = "sapphire", [2] = "ruby", [3] = "emerald", [4] = "firered", [5] = "leafgreen", [7] = "heartgold", [8] = "soulsilver",
        [10] = "diamond", [11] = "pearl", [12] = "platinum", [20] = "white", [21] = "black", [22] = "white-2", [23] = "black-2",
        [24] = "x", [25] = "y", [26] = "alpha-sapphire", [27] = "omega-ruby", [30] = "sun", [31] = "moon", [32] = "ultra-sun", [33] = "ultra-moon",
        [35] = "red", [36] = "red", [37] = "blue", [38] = "yellow", [39] = "gold", [40] = "silver", [41] = "crystal",
        [42] = "lets-go-pikachu", [43] = "lets-go-eevee", [44] = "sword", [45] = "shield", [47] = "legends-arceus",
        [48] = "brilliant-diamond", [49] = "shining-pearl", [50] = "scarlet", [51] = "violet", [52] = "legends-za",
    };

    /// <summary>For each game, the species found in the collection that come from it (a Bulbasaur from Red does not fill Sword's Pokédex).</summary>
    private Dictionary<string, HashSet<int>> OwnedByGame()
    {
        var result = new Dictionary<string, HashSet<int>>();
        try
        {
            foreach (var entry in _bank.GetAll())
            {
                var pk = PKForge.Engine.EntityBytes.Parse(entry, _bank.GetData(entry.Id));
                if (pk is null) continue;
                // Game Boy Pokémon have no usable origin game number: the first two generations count for all their games.
                var games = OriginGames.TryGetValue((int)pk.Version, out var game) ? [game]
                    : entry.Info.Generation == 1 ? new[] { "red", "blue", "yellow" }
                    : entry.Info.Generation == 2 ? ["gold", "silver", "crystal"]
                    : Array.Empty<string>();
                foreach (var name in games)
                {
                    if (!result.TryGetValue(name, out var set)) result[name] = set = [];
                    set.Add(entry.Info.Species);
                }
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Could not read the origin games: {error.Message}");
        }
        return result;
    }

    /// <summary>Every move and ability found on a Pokémon of the collection.</summary>
    private (HashSet<int> Moves, HashSet<int> Abilities) KnownEverything()
    {
        var moves = new HashSet<int>();
        var abilities = new HashSet<int>();
        try
        {
            foreach (var entry in _bank.GetAll())
            {
                var pk = PKForge.Engine.EntityBytes.Parse(entry, _bank.GetData(entry.Id));
                if (pk is null) continue;
                foreach (var move in new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 })
                    if (move > 0) moves.Add(move);
                if (pk.Ability > 0) abilities.Add(pk.Ability);
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Could not read the collection: {error.Message}");
        }
        return (moves, abilities);
    }

    private Task OpenDexPanel(DexPanelMode mode)
    {
        ref var panel = ref (mode == DexPanelMode.Search ? ref _dexSearch : ref _dexSort);
        if (panel is null)
        {
            panel = new PokedexPanel(_dex.Query, mode, _dex.Rebuild);
            _pokedexPane.Add(panel);
        }
        panel.Open();
        return Task.CompletedTask;
    }

    private Task SoonAsync(string name) =>
        DisplayAlertAsync("Bientôt", $"« {name} » n'existe pas encore.", "OK");
}
