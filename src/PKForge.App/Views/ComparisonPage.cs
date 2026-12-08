using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using PKForge.App.Services;

namespace PKForge.App.Views;

/// <summary>"Comparaison": every Pokémon lined up by real height next to a person, scrolled sideways; the one in the middle is named.</summary>
public sealed class ComparisonPage : ContentPage
{
    public ComparisonPage(int species)
    {
        NavigationPage.SetHasNavigationBar(this, false);
        SafeAreaEdges = SafeAreaEdges.None; // go all the way under the status bar
        BackgroundColor = Color.FromArgb("#E5435F");
        Content = new ComparisonView(species) { Close = () => _ = Navigation.PopAsync() };
    }
}

public sealed class ComparisonView : SKCanvasView
{
    private const float DesignW = 1080f, Baseline = 1860f, ManMetres = 1.4f, ManPixels = 355f, BarX = 162f, BarW = 756f, ThumbW = 173f;
    private const float PixelsPerMetre = ManPixels / ManMetres; // the 1.40 m man of the design is 355 px tall, so 1 m = 253.6 px for everyone
    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear);
    private static readonly SemaphoreSlim Cutting = new(2);

    /// <summary>The species found in the collection, set by the main screen.</summary>
    public static Func<HashSet<int>>? Owned { get; set; }

    private readonly record struct Slot(int Species, string Name, double Height, float X, float Pitch);

    private sealed record Art(SKImage Image, float Aspect);

    private readonly List<Slot> _slots = [];
    private float _worldWidth = 1f;
    private float _offset;
    private float _velocity;
    private bool _byHeight = true, _ascending = true;
    private readonly Dictionary<string, SKImage> _images = [];
    private readonly HashSet<string> _loading = [];
    private readonly Dictionary<int, Art> _art = [];
    private readonly HashSet<int> _artLoading = [];
    private readonly List<(SKRect Rect, Action Tap)> _hits = [];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private IDispatcherTimer? _timer;
    private long _lastTick;
    private SKPoint _press, _finger;
    private bool _down, _moved, _bar;
    private readonly int _reference;
    private float _shift;

    public ComparisonView(int species)
    {
        _reference = species;
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
        Build(true);
        DexTable.Loaded += OnLoaded;
    }

    public Action? Close { get; set; }

    private float K => CanvasSize.Width > 0 ? CanvasSize.Width / DesignW : 1f;

    private float MaxOffset => Math.Max(0f, _worldWidth - DesignW);

    private void OnLoaded() => MainThread.BeginInvokeOnMainThread(() =>
    {
        Build(true);
        InvalidateSurface();
    });

    protected override void OnHandlerChanging(HandlerChangingEventArgs args)
    {
        base.OnHandlerChanging(args);
        if (args.NewHandler is null)
        {
            DexTable.Loaded -= OnLoaded;
            _timer?.Stop();
        }
    }

    // The Pokémon of the collection (and the chosen one), by height or by number, up or down.
    private void Build(bool centre)
    {
        _slots.Clear();
        var table = DexTable.Current;
        if (table is null)
        {
            _ = DexTable.LoadAsync();
            return;
        }
        var owned = new HashSet<int>();
        try { owned = Owned?.Invoke() ?? []; }
        catch (Exception error) { AppLog.Warn("dex", $"Could not read the collection: {error.Message}"); }
        owned.Add(_reference);
        var items = owned.Where(n => n >= 1 && n <= DexCatalog.All.Count && table.Height.ContainsKey(n))
            .Select(n => (Line: DexCatalog.All[n - 1], Height: table.Height[n]));
        var ordered = _byHeight
            ? (_ascending ? items.OrderBy(x => x.Height).ThenBy(x => x.Line.Number) : items.OrderByDescending(x => x.Height).ThenByDescending(x => x.Line.Number))
            : (_ascending ? items.OrderBy(x => x.Line.Number) : items.OrderByDescending(x => x.Line.Number));
        var x = 300f;
        foreach (var (line, height) in ordered)
        {
            var pitch = Math.Clamp((float)height * PixelsPerMetre * 0.8f, 150f, 900f);
            _slots.Add(new Slot(line.Number, line.NameFr, height, x, pitch));
            x += pitch;
        }
        _worldWidth = x + 300f;
        if (centre)
        {
            var at = _slots.FindIndex(s => s.Species == _reference);
            _offset = at >= 0 ? Math.Clamp(_slots[at].X + _slots[at].Pitch / 2f - DesignW / 2f, 0f, MaxOffset) : 0f;
        }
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

    // The HOME render, cut to the Pokémon itself so that its height on screen is its real height.
    private Art? Artwork(int species)
    {
        if (_art.TryGetValue(species, out var art)) return art;
        if (!_artLoading.Add(species)) return null;
        _ = Task.Run(async () =>
        {
            Art? loaded = null;
            await Cutting.WaitAsync().ConfigureAwait(false);
            try
            {
                if (await DexArt.GetAsync(species, home: true) is { } path)
                {
                    using var bitmap = SKBitmap.Decode(path);
                    if (bitmap is not null)
                    {
                        var (minX, minY, maxX, maxY) = OpaqueBox(bitmap);
                        if (maxX >= minX && maxY >= minY)
                        {
                            using var full = SKImage.FromBitmap(bitmap);
                            var box = new SKRectI(minX, minY, maxX + 1, maxY + 1);
                            var cut = full.Subset(box);
                            if (cut is not null) loaded = new Art(cut, (float)box.Width / box.Height);
                        }
                    }
                }
            }
            catch (Exception error)
            {
                AppLog.Warn("dex", $"Artwork {species} failed: {error.Message}");
            }
            finally
            {
                Cutting.Release();
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _artLoading.Remove(species);
                if (loaded is null) return;
                if (_art.Count > 60) _art.Clear();
                _art[species] = loaded;
                InvalidateSurface();
            });
        });
        return null;
    }

    // The box around the visible pixels. The transparency bytes are read straight from memory: a call per pixel was far too slow and froze the app.
    private static (int MinX, int MinY, int MaxX, int MaxY) OpaqueBox(SKBitmap bitmap)
    {
        int minX = bitmap.Width, minY = bitmap.Height, maxX = -1, maxY = -1;
        if (bitmap.BytesPerPixel != 4) return (minX, minY, maxX, maxY);
        var pixels = bitmap.GetPixelSpan();
        var stride = bitmap.RowBytes;
        for (var y = 0; y < bitmap.Height; y++)
        {
            var row = y * stride;
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (pixels[row + x * 4 + 3] <= 24) continue;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }
        return (minX, minY, maxX, maxY);
    }

    private static void DrawArt(SKCanvas canvas, Art art, float centreX, double heightMetres, SKPaint? paint)
    {
        var h = (float)heightMetres * PixelsPerMetre;
        var w = h * art.Aspect;
        var rect = new SKRect(centreX - w / 2f, Baseline - h, centreX + w / 2f, Baseline);
        if (paint is null) canvas.DrawImage(art.Image, rect, Smooth);
        else canvas.DrawImage(art.Image, rect, Smooth, paint);
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var k = e.Info.Width / DesignW;
        var viewH = e.Info.Height / k;
        canvas.Clear(SKColor.Parse("#E5435F"));
        _hits.Clear();
        if (Img("rotomphone/pokedex/pokedex_pattern_background.webp") is { } back)
        {
            var h = back.Height * (e.Info.Width / (float)back.Width);
            for (var y = 0f; y < e.Info.Height; y += h)
                canvas.DrawImage(back, new SKRect(0, y, e.Info.Width, y + h), Smooth);
        }
        canvas.Save();
        canvas.Scale(k);
        _shift = (viewH - 2400f) / 2f;
        canvas.Translate(0f, _shift);

        using var font = new SKFont(RotomFont.Face, 40f) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var pill = new SKPaint { Color = SKColor.Parse("#E9B5B5"), IsAntialias = true };
        using var box = new SKPaint { Color = SKColor.Parse("#2B3A42").WithAlpha(170), IsAntialias = true };
        using var ghost = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(SKColor.Parse("#3A1F2A").WithAlpha(190), SKBlendMode.SrcIn) };
        font.Size = 52f;
        canvas.DrawText("Comparaison", 560f, 150f, SKTextAlign.Center, font, white);

        // Sorting: by height or by number, going up or down.
        var byRect = new SKRect(90f, 205f, 520f, 275f);
        var dirRect = new SKRect(560f, 205f, 990f, 275f);
        canvas.DrawRoundRect(byRect, 35f, 35f, pill);
        canvas.DrawRoundRect(dirRect, 35f, 35f, pill);
        font.Size = 34f;
        canvas.DrawText(_byHeight ? "Trier par : Taille" : "Trier par : N° Pokédex", byRect.MidX, 252f, SKTextAlign.Center, font, white);
        canvas.DrawText(_ascending ? "Croissant" : "Décroissant", dirRect.MidX, 252f, SKTextAlign.Center, font, white);
        _hits.Add((byRect, () => { _byHeight = !_byHeight; Build(true); InvalidateSurface(); }));
        _hits.Add((dirRect, () => { _ascending = !_ascending; Build(true); InvalidateSurface(); }));

        if (DexTable.Current is null)
        {
            font.Size = 36f;
            canvas.DrawText("Chargement…", 540f, 1000f, SKTextAlign.Center, font, white);
        }

        var centre = _offset + DesignW / 2f;

        // The chosen Pokémon stays in the middle as a dark shape, to compare the others with.
        var table = DexTable.Current;
        if (table is not null && table.Height.TryGetValue(_reference, out var referenceHeight) && Artwork(_reference) is { } referenceArt)
            DrawArt(canvas, referenceArt, DesignW / 2f, referenceHeight, ghost);

        // The Pokémon of the collection, the nearest to the middle being named.
        Slot? nearest = null;
        var best = float.MaxValue;
        foreach (var slot in _slots)
        {
            var mid = slot.X + slot.Pitch / 2f;
            var distance = Math.Abs(mid - centre);
            if (distance < best) { best = distance; nearest = slot; }
            var screenX = mid - _offset;
            if (screenX < -500f || screenX > DesignW + 500f) continue;
            if (Artwork(slot.Species) is { } art) DrawArt(canvas, art, screenX, slot.Height, null);
        }

        // The person, always on the left: 1.40 m.
        if (Img("rotomphone/pokedex/icon_man_140.png") is { } man)
            canvas.DrawImage(man, new SKRect(89f, Baseline - ManPixels, 89f + 133f, Baseline), Smooth);
        font.Size = 36f;
        canvas.DrawText($"{ManMetres:0.00}m".Replace('.', ','), 155f, Baseline - ManPixels - 22f, SKTextAlign.Center, font, white);

        if (nearest is { } pick)
        {
            var label = new SKRect(433f, 1053f, 647f, 1200f);
            canvas.DrawRoundRect(label, 22f, 22f, box);
            font.Size = 40f;
            while (font.Size > 22f && font.MeasureText(pick.Name) > 190f) font.Size -= 1f;
            canvas.DrawText(pick.Name, 540f, 1115f, SKTextAlign.Center, font, white);
            font.Size = 40f;
            canvas.DrawText($"{pick.Height:0.0} m".Replace('.', ','), 540f, 1170f, SKTextAlign.Center, font, white);
        }
        if (Img("rotomphone/pokedex/icon_height_marker.png") is { } marker)
            canvas.DrawImage(marker, new SKRect(514f, 1896f, 566f, 1969f), Smooth);

        // The scrollbar: drag it to go quickly through the list.
        using var track = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var thumb = new SKPaint { Color = SKColor.Parse("#EA4A67"), IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(BarX, 2057f, BarX + BarW, 2069f), 6f, 6f, track);
        var t = MaxOffset > 0f ? Math.Clamp(_offset / MaxOffset, 0f, 1f) : 0f;
        var thumbX = BarX + t * (BarW - ThumbW);
        canvas.DrawRoundRect(new SKRect(thumbX, 2057f, thumbX + ThumbW, 2069f), 6f, 6f, thumb);

        var exit = new SKRect(469f, 2191f, 609f, 2348f);
        if (Img("rotomphone/shell/menu_close_button.png") is { } close) canvas.DrawImage(close, exit, Smooth);
        _hits.Add((exit, () => Close?.Invoke()));
        canvas.Restore();
    }

    private bool InBar(float x, float y) => x >= BarX - 30f && x <= BarX + BarW + 30f && y >= 1990f && y <= 2130f;

    private void SetFromBar(float x)
    {
        var t = Math.Clamp((x - BarX - ThumbW / 2f) / (BarW - ThumbW), 0f, 1f);
        _offset = t * MaxOffset;
        InvalidateSurface();
    }

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        var dp = Width > 0 ? (float)(CanvasSize.Width / Width) : 1f;
        var x = e.Location.X / K;
        var y = e.Location.Y / K - _shift;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _timer?.Stop();
                _down = true;
                _moved = false;
                _press = _finger = e.Location;
                _velocity = 0f;
                _bar = InBar(x, y);
                if (_bar) SetFromBar(x);
                break;

            case SKTouchAction.Moved:
            {
                if (!_down) break;
                if (_bar)
                {
                    SetFromBar(x);
                    break;
                }
                var delta = (e.Location.X - _finger.X) / K;
                _finger = e.Location;
                if (!_moved && Math.Abs(e.Location.X - _press.X) / dp > 10f) _moved = true;
                if (_moved)
                {
                    _offset = Math.Clamp(_offset - delta, 0f, MaxOffset);
                    _velocity = 0.6f * _velocity + 0.4f * -delta;
                    InvalidateSurface();
                }
                break;
            }

            case SKTouchAction.Released:
            case SKTouchAction.Cancelled:
            {
                if (!_down) break;
                _down = false;
                if (_bar) break;
                if (_moved)
                {
                    if (e.ActionType == SKTouchAction.Released) StartFling();
                }
                else if (e.ActionType == SKTouchAction.Released)
                {
                    for (var i = _hits.Count - 1; i >= 0; i--)
                    {
                        if (!_hits[i].Rect.Contains(x, y)) continue;
                        _hits[i].Tap();
                        break;
                    }
                }
                break;
            }
        }
    }

    private void StartFling()
    {
        if (Math.Abs(_velocity) < 2f) return;
        _timer ??= Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(16);
        _lastTick = _clock.ElapsedMilliseconds;
        _timer.Tick -= OnFling;
        _timer.Tick += OnFling;
        _timer.Start();
    }

    private void OnFling(object? sender, EventArgs args)
    {
        var now = _clock.ElapsedMilliseconds;
        var steps = Math.Max(1f, (now - _lastTick) / 16f);
        _lastTick = now;
        _offset = Math.Clamp(_offset + _velocity * steps, 0f, MaxOffset);
        _velocity *= (float)Math.Pow(0.94, steps);
        if (Math.Abs(_velocity) < 0.5f || _offset <= 0f || _offset >= MaxOffset) _timer?.Stop();
        InvalidateSurface();
    }
}
