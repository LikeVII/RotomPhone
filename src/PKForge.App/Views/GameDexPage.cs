using PKForge.Domain;
using PKForge.App.Services;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>"Pokédex par jeu": the list of games; tapping one opens its regional Pokédex.</summary>
public sealed class GameDexMenuPage : ContentPage
{
    public GameDexMenuPage(IBankService bank, Func<int, HashSet<int>>? knownMoves, Func<Dictionary<string, HashSet<int>>>? ownedByGame = null)
    {
        NavigationPage.SetHasNavigationBar(this, false);
        SafeAreaEdges = SafeAreaEdges.None; // go all the way under the status bar
        BackgroundColor = Color.FromArgb("#E5435F");
        var rows = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(20, 0, 20, 170) };
        var status = new Label { Text = "Chargement…", FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Colors.White, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(0, 24) };
        var title = new Label { Text = "Pokédex par jeu", FontFamily = ShinyUi.FontName, FontSize = 26, TextColor = Colors.White, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(0, 46, 0, 18) };
        var scroll = new ScrollView { SafeAreaEdges = SafeAreaEdges.None, Content = new VerticalStackLayout { SafeAreaEdges = SafeAreaEdges.None, Children = { title, status, rows } } };
        var root = new Grid { SafeAreaEdges = SafeAreaEdges.None };
        root.Add(new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("rotomphone/pokedex/pokedex_pattern_background.webp").GetAwaiter().GetResult()), Aspect = Aspect.AspectFill });
        root.Add(scroll);
        var exit = new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("rotomphone/shell/menu_close_button.png").GetAwaiter().GetResult()), HeightRequest = 78, VerticalOptions = LayoutOptions.End, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 0, 18) };
        var back = new TapGestureRecognizer();
        back.Tapped += (_, _) => _ = Navigation.PopAsync();
        exit.GestureRecognizers.Add(back);
        root.Add(exit);
        Content = root;

        _ = Task.Run(async () =>
        {
            var groups = await DexRegions.MenuAsync();
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (groups is null)
                {
                    status.Text = "Indisponible hors connexion. La liste sera enregistrée dès que le téléphone sera en ligne.";
                    return;
                }
                status.Text = "";
                foreach (var group in groups)
                {
                    var stamps = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
                    foreach (var version in group.Versions.Where(DexGames.Stamps.ContainsKey).Take(3))
                    {
                        var file = DexGames.Stamps[version];
                        stamps.Add(new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync($"rotomphone/pokedex/stamp_{file}.png").GetAwaiter().GetResult()), WidthRequest = 34, HeightRequest = 34 });
                    }
                    var grid = new Grid { ColumnSpacing = 8, Padding = new Thickness(18, 0, 60, 0), ColumnDefinitions = { new ColumnDefinition(116), new ColumnDefinition(GridLength.Star) } };
                    grid.Add(stamps, 0);
                    grid.Add(new Label { Text = group.Name, FontFamily = ShinyUi.FontName, FontSize = 15, TextColor = Color.FromArgb("#2B3A42"), HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation }, 1);
                    var row = new Border
                    {
                        BackgroundColor = Colors.White, StrokeThickness = 0, HeightRequest = 58,
                        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 29 },
                        Content = grid,
                    };
                    var tap = new TapGestureRecognizer();
                    var chosen = group;
                    tap.Tapped += async (_, _) =>
                    {
                        if (chosen.Dexes.Count == 0)
                        {
                            await DisplayAlertAsync(chosen.Name, "Cette liste n'est pas disponible dans les données ouvertes pour l'instant.", "OK");
                            return;
                        }
                        await Navigation.PushAsync(new GameDexPage(bank, chosen, knownMoves, ownedByGame));
                    };
                    row.GestureRecognizers.Add(tap);
                    rows.Add(row);
                }
            });
        });
    }
}

/// <summary>The regional Pokédex of one game: the Pokémon of the dex in a grid (silhouettes for those not in your collection), one shown large above.</summary>
public sealed class GameDexPage : ContentPage
{
    public GameDexPage(IBankService bank, GameGroup group, Func<int, HashSet<int>>? knownMoves, Func<Dictionary<string, HashSet<int>>>? ownedByGame = null)
    {
        NavigationPage.SetHasNavigationBar(this, false);
        SafeAreaEdges = SafeAreaEdges.None; // go all the way under the status bar
        BackgroundColor = Color.FromArgb("#E5435F");
        var view = new GameDexView(group, ownedByGame)
        {
            Close = () => _ = Navigation.PopAsync(),
            OpenPokemon = (list, index) => _ = Navigation.PushAsync(new PokedexEntryPage(list, index, null, knownMoves, group.Versions.FirstOrDefault())),
        };
        Content = view;
    }
}

public sealed class GameDexView : SKCanvasView
{
    private const float DesignW = 1080f, Left = 34f, CellW = 137f, Pitch = 146f, RowPitch = 149f, GridTop = 892f, Inset = 40f;
    private const int Columns = 7;
    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private static readonly SKColor Ink = SKColor.Parse("#2B3A42");
    private static readonly SKColor Red = SKColor.Parse("#EA4A67");

    private readonly GameGroup _group;
    private int _dex;
    private List<DexLine> _lines = [];
    private HashSet<int> _registered = [];
    private int _selected;
    private readonly Dictionary<string, SKImage> _images = [];
    private readonly HashSet<string> _loading = [];
    private readonly Dictionary<int, SKImage> _art = [];
    private readonly HashSet<int> _artLoading = [];
    private readonly List<int> _artOrder = [];
    private readonly List<(SKRect Rect, Action Tap)> _hits = [];
    private readonly List<(SKRect Rect, Action Tap)> _fixed = [];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly List<(long T, float Y)> _samples = [];
    private IDispatcherTimer? _timer;
    private float _scroll, _velocity, _contentH = 2400f;
    private long _lastTick;
    private SKPoint _press, _finger;
    private bool _down, _moved, _scrolling, _barDrag;

    private readonly Func<Dictionary<string, HashSet<int>>>? _ownedByGame;

    public GameDexView(GameGroup group, Func<Dictionary<string, HashSet<int>>>? ownedByGame)
    {
        _group = group;
        _ownedByGame = ownedByGame;
        // A Pokémon only counts in a game's Pokédex when it comes from that game.
        _ = Task.Run(() =>
        {
            var found = new HashSet<int>();
            try
            {
                var byGame = _ownedByGame?.Invoke() ?? [];
                foreach (var version in _group.Versions)
                    if (byGame.TryGetValue(version, out var species)) found.UnionWith(species);
            }
            catch (Exception error)
            {
                AppLog.Warn("dex", $"Could not read the collection: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _registered = found;
                InvalidateSurface();
            });
        });
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
        SetDex(0);
    }

    public Action? Close { get; set; }

    public Action<IReadOnlyList<DexLine>, int>? OpenPokemon { get; set; }

    private float K => CanvasSize.Width > 0 ? CanvasSize.Width / DesignW : 1f;

    private float ViewH => CanvasSize.Height / K;

    private float MaxScroll => Math.Max(0f, _contentH + Inset - ViewH);

    private void SetDex(int index)
    {
        _dex = index;
        _lines = _group.Dexes[index].Species.Where(s => s >= 1 && s <= DexCatalog.All.Count).Select(s => DexCatalog.All[s - 1]).ToList();
        _selected = 0;
        _scroll = 0f;
        InvalidateSurface();
    }

    private SKImage? Img(string path)
    {
        if (_images.TryGetValue(path, out var image)) return image;
        if (!_loading.Add(path)) return null;
        _ = Task.Run(async () =>
        {
            SKImage? loaded = null;
            try
            {
                await using var stream = await FileSystem.OpenAppPackageFileAsync(path);
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory);
                using var bitmap = SKBitmap.Decode(memory.ToArray());
                if (bitmap is not null) loaded = SKImage.FromBitmap(bitmap);
            }
            catch (Exception error)
            {
                AppLog.Warn("dex", $"Image {path} missing: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (loaded is not null) _images[path] = loaded;
                InvalidateSurface();
            });
        });
        return null;
    }

    private SKImage? Artwork(int species)
    {
        if (_art.TryGetValue(species, out var image)) return image;
        if (!_artLoading.Add(species)) return null;
        _ = Task.Run(async () =>
        {
            SKImage? loaded = null;
            try
            {
                if (await DexArt.GetAsync(species) is { } path)
                {
                    using var bitmap = SKBitmap.Decode(path);
                    if (bitmap is not null)
                    {
                        const int s = 256;
                        using var surface = SKSurface.Create(new SKImageInfo(s, s, SKColorType.Rgba8888, SKAlphaType.Premul));
                        if (surface is not null)
                        {
                            surface.Canvas.Clear(SKColors.Transparent);
                            var scale = Math.Min((float)s / bitmap.Width, (float)s / bitmap.Height);
                            var w = bitmap.Width * scale;
                            var h = bitmap.Height * scale;
                            using var full = SKImage.FromBitmap(bitmap);
                            surface.Canvas.DrawImage(full, new SKRect((s - w) / 2f, (s - h) / 2f, (s + w) / 2f, (s + h) / 2f), Smooth);
                            loaded = surface.Snapshot();
                        }
                    }
                }
            }
            catch (Exception error)
            {
                AppLog.Warn("dex", $"Artwork {species} failed: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _artLoading.Remove(species);
                if (loaded is not null)
                {
                    if (_art.Count > 160)
                    {
                        // Drop the oldest ones but never the Pokémon on show, so it does not blink.
                        var keep = _lines.Count > 0 ? _lines[Math.Clamp(_selected, 0, _lines.Count - 1)].Number : -1;
                        foreach (var old in _artOrder.Where(n => n != keep).Take(60).ToList())
                        {
                            _art.Remove(old);
                            _artOrder.Remove(old);
                        }
                    }
                    _art[species] = loaded;
                    _artOrder.Add(species);
                    InvalidateSurface();
                }
            });
        });
        return null;
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var k = e.Info.Width / DesignW;
        canvas.Clear(SKColor.Parse("#E5435F"));
        _hits.Clear();
        _fixed.Clear();
        if (Img("rotomphone/pokedex/pokedex_pattern_background.webp") is { } back)
        {
            var h = back.Height * (e.Info.Width / (float)back.Width);
            for (var y = -(_scroll * k % h); y < e.Info.Height; y += h)
                canvas.DrawImage(back, new SKRect(0, y, e.Info.Width, y + h), Smooth);
        }

        canvas.Save();
        canvas.Scale(k);
        canvas.Save();
        canvas.Translate(0f, Inset - _scroll);
        _contentH = DrawPage(canvas, e.Info.Height / k);
        canvas.Restore();

        var exit = new SKRect(469f, ViewH - 157f - 40f, 609f, ViewH - 40f);
        if (Img("rotomphone/shell/menu_close_button.png") is { } close) canvas.DrawImage(close, exit, Smooth);
        _fixed.Add((exit, () => Close?.Invoke()));

        // The scroller: drag it to go through the list faster.
        if (MaxScroll > 0f)
        {
            var top = GridTop + Inset + 10f;
            var bottom = ViewH - 220f;
            using var track = new SKPaint { Color = SKColors.White.WithAlpha(120), IsAntialias = true };
            using var thumb = new SKPaint { Color = SKColors.White, IsAntialias = true };
            canvas.DrawRoundRect(new SKRect(1058f, top, 1070f, bottom), 6f, 6f, track);
            var thumbH = Math.Max(70f, (bottom - top) * ViewH / (MaxScroll + ViewH));
            var thumbY = top + _scroll / MaxScroll * (bottom - top - thumbH);
            canvas.DrawRoundRect(new SKRect(1058f, thumbY, 1070f, thumbY + thumbH), 6f, 6f, thumb);
        }
        canvas.Restore();
    }

    private float DrawPage(SKCanvas canvas, float viewH)
    {
        using var font = new SKFont(RotomFont.Face, 40f) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var ink = new SKPaint { Color = Ink, IsAntialias = true };
        using var red = new SKPaint { Color = Red, IsAntialias = true };
        using var pill = new SKPaint { Color = SKColor.Parse("#E9B5B5"), IsAntialias = true };
        using var glass = new SKPaint { Color = SKColors.White.WithAlpha(110), IsAntialias = true };
        using var cell = new SKPaint { Color = SKColor.Parse("#F7D9DE"), IsAntialias = true };
        using var cellShadow = new SKPaint { Color = SKColor.Parse("#7A1830").WithAlpha(60), IsAntialias = true };
        using var ring = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 6f };
        using var silhouette = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(SKColor.Parse("#7A7A7A"), SKBlendMode.SrcIn) };

        void Text(string text, float x, float baseline, float size, SKPaint paint, SKTextAlign align = SKTextAlign.Center)
        {
            font.Size = size;
            canvas.DrawText(text, x, baseline, align, font, paint);
        }

        var dex = _group.Dexes[_dex];
        var dexTitle = _group.Dexes.Count == 1 ? _group.Name : dex.Name;

        // The top (header and big card) stays in place while the grid scrolls: undo the scroll for it.
        canvas.Save();
        canvas.Translate(0f, _scroll);
        // Header: the stamps of the games, the name of the Pokédex, the switch.
        canvas.DrawRoundRect(new SKRect(30f, 94f, 1050f, 180f), 43f, 43f, pill);
        var stampX = 62f;
        foreach (var version in _group.Versions.Where(DexGames.Stamps.ContainsKey).Take(3))
        {
            if (Img($"rotomphone/pokedex/stamp_{DexGames.Stamps[version]}.png") is { } stamp) canvas.DrawImage(stamp, new SKRect(stampX, 110f, stampX + 56f, 166f), Smooth);
            stampX += 66f;
        }
        font.Size = 38f;
        while (font.Size > 20f && font.MeasureText(dexTitle) > 640f) font.Size -= 1f;
        canvas.DrawText(dexTitle, stampX + 14f, 152f, SKTextAlign.Left, font, white);
        if (_group.Dexes.Count > 1)
        {
            var swap = new SKRect(950f, 108f, 1032f, 166f);
            if (Img("rotomphone/pokedex/icon_swap.png") is { } icon) canvas.DrawImage(icon, new SKRect(960f, 105f, 1030f, 175f), Smooth);
            _fixed.Add((new SKRect(swap.Left, swap.Top + Inset, swap.Right, swap.Bottom + Inset), () => SetDex((_dex + 1) % _group.Dexes.Count)));
        }
        var known = _lines.Count(l => _registered.Contains(l.Number));
        Text($"{known}/{_lines.Count}", 540f, 232f, 34f, ink);

        // The Pokémon on show.
        canvas.DrawRoundRect(new SKRect(20f, 275f, 1060f, 875f), 24f, 24f, glass);
        if (_lines.Count > 0)
        {
            var line = _lines[Math.Clamp(_selected, 0, _lines.Count - 1)];
            var seen = _registered.Contains(line.Number);
            if (Artwork(line.Number) is { } big)
            {
                var rect = new SKRect(300f, 300f, 780f, 780f);
                if (seen) canvas.DrawImage(big, rect, Smooth);
                else canvas.DrawImage(big, rect, Smooth, silhouette);
            }
            var bar = new SKRect(240f, 780f, 840f, 857f);
            canvas.DrawRoundRect(bar, 38f, 38f, new SKPaint { Color = SKColors.White, IsAntialias = true });
            Text($"N° {_selected + 1:0000}", 390f, 832f, 38f, red);
            Text(seen ? line.NameFr : "???", 690f, 832f, 38f, red);
            var index = _selected;
            _fixed.Add((new SKRect(20f, 275f + Inset, 1060f, 875f + Inset), () => OpenPokemon?.Invoke(_lines, index)));
        }

        canvas.Restore();

        // The grid: seven per row, scrolling under the fixed top.
        canvas.Save();
        canvas.ClipRect(new SKRect(0f, GridTop - 8f + _scroll, DesignW, GridTop + _scroll + 4000f));
        for (var i = 0; i < _lines.Count; i++)
        {
            var x = Left + i % Columns * Pitch;
            var y = GridTop + i / Columns * RowPitch;
            var rect = new SKRect(x, y, x + CellW, y + CellW);
            if (y + CellW + Inset < _scroll || y + Inset > _scroll + viewH) { _hits.Add((rect, () => { })); continue; }
            canvas.DrawRoundRect(new SKRect(rect.Left, rect.Top + 4f, rect.Right, rect.Bottom + 4f), 8f, 8f, cellShadow);
            canvas.DrawRoundRect(rect, 8f, 8f, cell);
            var line = _lines[i];
            var seen = _registered.Contains(line.Number);
            if (Artwork(line.Number) is { } art)
            {
                var inner = new SKRect(rect.Left + 10f, rect.Top + 10f, rect.Right - 10f, rect.Bottom - 10f);
                if (seen) canvas.DrawImage(art, inner, Smooth);
                else canvas.DrawImage(art, inner, Smooth, silhouette);
            }
            if (i == _selected) canvas.DrawRoundRect(rect, 8f, 8f, ring);
            var pick = i;
            _hits.Add((rect, () => { _selected = pick; InvalidateSurface(); }));
        }
        canvas.Restore();
        var rows = (_lines.Count + Columns - 1) / Columns;
        return GridTop + rows * RowPitch + 220f;
    }

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        var dp = Width > 0 ? (float)(CanvasSize.Width / Width) : 1f;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _down = true;
                _moved = _scrolling = false;
                _press = _finger = e.Location;
                _barDrag = MaxScroll > 0f && e.Location.X / K > 1030f && e.Location.Y / K > GridTop + Inset && e.Location.Y / K < ViewH - 200f;
                if (_barDrag)
                {
                    _velocity = 0f;
                    DragBar(e.Location.Y / K);
                    break;
                }
                _velocity = 0f;
                _samples.Clear();
                _samples.Add((_clock.ElapsedMilliseconds, e.Location.Y));
                break;

            case SKTouchAction.Moved:
            {
                if (!_down) break;
                if (_barDrag)
                {
                    DragBar(e.Location.Y / K);
                    break;
                }
                var previous = _finger;
                _finger = e.Location;
                if (!_moved && (Math.Abs(e.Location.X - _press.X) / dp > 10f || Math.Abs(e.Location.Y - _press.Y) / dp > 10f))
                {
                    _moved = true;
                    _scrolling = true;
                }
                if (_scrolling)
                {
                    _scroll = Math.Clamp(_scroll - (e.Location.Y - previous.Y) / K, 0f, MaxScroll);
                    _samples.Add((_clock.ElapsedMilliseconds, e.Location.Y));
                    if (_samples.Count > 12) _samples.RemoveAt(0);
                    InvalidateSurface();
                }
                break;
            }

            case SKTouchAction.Released:
            case SKTouchAction.Cancelled:
            {
                if (!_down) break;
                _down = false;
                if (_barDrag)
                {
                    _barDrag = false;
                    break;
                }
                var cancelled = e.ActionType == SKTouchAction.Cancelled;
                if (_scrolling)
                {
                    if (!cancelled) StartFling();
                }
                else if (!cancelled && !_moved)
                {
                    var x = e.Location.X / K;
                    var screenY = e.Location.Y / K;
                    var y = screenY + _scroll - Inset;
                    var done = false;
                    for (var i = _fixed.Count - 1; i >= 0 && !done; i--)
                    {
                        if (!_fixed[i].Rect.Contains(x, screenY)) continue;
                        _fixed[i].Tap();
                        done = true;
                    }
                    for (var i = _hits.Count - 1; i >= 0 && !done; i--)
                    {
                        if (!_hits[i].Rect.Contains(x, y)) continue;
                        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch (Exception) { /* no vibrator */ }
                        _hits[i].Tap();
                        done = true;
                    }
                }
                break;
            }
        }
    }

    private void DragBar(float screenY)
    {
        var top = GridTop + Inset + 10f;
        var bottom = ViewH - 220f;
        _scroll = Math.Clamp((screenY - top) / Math.Max(1f, bottom - top), 0f, 1f) * MaxScroll;
        InvalidateSurface();
    }

    private void StartFling()
    {
        var now = _clock.ElapsedMilliseconds;
        var recent = _samples.Where(s => now - s.T < 120).ToList();
        var velocity = 0f;
        if (recent.Count >= 2)
        {
            var span = recent[^1].T - recent[0].T;
            if (span > 0) velocity = -(recent[^1].Y - recent[0].Y) / K / span;
        }
        _velocity = Math.Clamp(velocity, -7f, 7f);
        if (Math.Abs(_velocity) < 0.05f) { _velocity = 0f; return; }
        _lastTick = _clock.ElapsedMilliseconds;
        _timer ??= Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(16);
        _timer.Tick -= OnTick;
        _timer.Tick += OnTick;
        if (!_timer.IsRunning) _timer.Start();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var now = _clock.ElapsedMilliseconds;
        var dt = Math.Min(50f, now - _lastTick);
        _lastTick = now;
        if (_down && _scrolling) return;
        var target = _scroll + _velocity * dt;
        var clamped = Math.Clamp(target, 0f, MaxScroll);
        if (clamped != target) _velocity = 0f;
        _scroll = clamped;
        _velocity *= MathF.Exp(-dt / 320f);
        if (Math.Abs(_velocity) < 0.02f)
        {
            _velocity = 0f;
            _timer?.Stop();
        }
        InvalidateSurface();
    }
}
