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
        BackgroundColor = Color.FromArgb("#E5435F");
        Content = new ComparisonView(species) { Close = () => _ = Navigation.PopAsync() };
    }
}

public sealed class ComparisonView : SKCanvasView
{
    private const float DesignW = 1080f, PixelsPerMetre = 300f, Baseline = 1860f, PersonMetres = 1.4f, Gap = 6f;
    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private static readonly SKColor Red = SKColor.Parse("#EA4A67");

    private readonly record struct Slot(int Species, string Name, double Height, float X, float Size);

    private readonly List<Slot> _slots = [];
    private float _worldWidth = 1f;
    private float _offset;
    private float _velocity;
    private readonly Dictionary<string, SKImage> _images = [];
    private readonly HashSet<string> _loading = [];
    private readonly Dictionary<int, SKImage> _art = [];
    private readonly HashSet<int> _artLoading = [];
    private SKRect _exit;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private IDispatcherTimer? _timer;
    private long _lastTick;
    private SKPoint _press, _finger;
    private bool _down, _moved;
    private readonly int _start;
    private bool _placed;

    public ComparisonView(int species)
    {
        _start = species;
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
        Build();
        DexTable.Loaded += OnLoaded;
    }

    public Action? Close { get; set; }

    private float K => CanvasSize.Width > 0 ? CanvasSize.Width / DesignW : 1f;

    private void OnLoaded() => MainThread.BeginInvokeOnMainThread(() =>
    {
        Build();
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

    private void Build()
    {
        _slots.Clear();
        var table = DexTable.Current;
        if (table is null)
        {
            _ = DexTable.LoadAsync();
            return;
        }
        var line = DexCatalog.All
            .Where(l => table.Height.ContainsKey(l.Number))
            .Select(l => (Line: l, Height: table.Height[l.Number]))
            .OrderBy(x => x.Height).ThenBy(x => x.Line.Number)
            .ToList();
        var x = 330f; // leave room for the person on the left
        foreach (var (l, height) in line)
        {
            var size = Math.Clamp((float)height * PixelsPerMetre * 1.15f, 110f, 1100f);
            _slots.Add(new Slot(l.Number, l.NameFr, height, x, size));
            x += size * 0.62f + Gap;
        }
        _worldWidth = x + 600f;
        if (!_placed)
        {
            var at = _slots.FindIndex(s => s.Species == _start);
            if (at >= 0) _offset = _slots[at].X + _slots[at].Size / 2f - DesignW / 2f;
            _placed = true;
        }
    }

    private float MaxOffset => Math.Max(0f, _worldWidth - DesignW);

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
                        const int s = 384;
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
                if (loaded is null) return;
                if (_art.Count > 40) _art.Clear();
                _art[species] = loaded;
                InvalidateSurface();
            });
        });
        return null;
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var k = e.Info.Width / DesignW;
        var viewH = e.Info.Height / k;
        canvas.Clear(SKColor.Parse("#E5435F"));
        if (Img("rotomphone/pokedex/pokedex_pattern_background.webp") is { } back)
        {
            var h = back.Height * (e.Info.Width / (float)back.Width);
            for (var y = 0f; y < e.Info.Height; y += h)
                canvas.DrawImage(back, new SKRect(0, y, e.Info.Width, y + h), Smooth);
        }
        canvas.Save();
        canvas.Scale(k);
        // Keep the 2400-tall design centred on taller or shorter screens.
        var shift = (viewH - 2400f) / 2f;
        canvas.Translate(0f, shift);

        using var font = new SKFont(RotomFont.Face, 40f) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var person = new SKPaint { Color = SKColors.White.WithAlpha(90), IsAntialias = true };
        using var box = new SKPaint { Color = SKColor.Parse("#2B3A42").WithAlpha(150), IsAntialias = true };
        font.Size = 52f;
        canvas.DrawText("Comparaison", 560f, 150f, SKTextAlign.Center, font, white);

        // The person, drawn at the real height of 1.40 m, before the first Pokémon.
        var personX = 90f - _offset;
        var personH = PersonMetres * PixelsPerMetre * 0.85f;
        DrawPerson(canvas, person, personX + 66f, Baseline, personH);
        font.Size = 36f;
        canvas.DrawText($"{PersonMetres:0.00}m".Replace('.', ','), personX + 66f, Baseline - personH - 24f, SKTextAlign.Center, font, white);

        // The Pokémon, the nearest to the middle being the chosen one.
        var centre = _offset + DesignW / 2f;
        Slot? nearest = null;
        var best = float.MaxValue;
        foreach (var slot in _slots)
        {
            var mid = slot.X + slot.Size / 2f;
            var distance = Math.Abs(mid - centre);
            if (distance < best) { best = distance; nearest = slot; }
            var left = slot.X - _offset;
            if (left > DesignW + 40f || left + slot.Size < -40f) continue;
            if (Artwork(slot.Species) is { } art)
                canvas.DrawImage(art, new SKRect(left, Baseline - slot.Size, left + slot.Size, Baseline), Smooth);
        }
        if (nearest is { } pick)
        {
            var label = new SKRect(433f, 1053f, 647f, 1200f);
            canvas.DrawRoundRect(label, 22f, 22f, box);
            font.Size = 40f;
            while (font.Size > 22f && font.MeasureText(pick.Name) > 190f) font.Size -= 1f;
            canvas.DrawText(pick.Name, 540f, 1115f, SKTextAlign.Center, font, white);
            font.Size = 40f;
            canvas.DrawText($"{pick.Height:0.0} m".Replace('.', ','), 540f, 1170f, SKTextAlign.Center, font, white);
            // The drop marker under the middle.
            using var drop = new SKPaint { Color = Red, IsAntialias = true };
            canvas.DrawCircle(540f, 1935f, 30f, drop);
            canvas.DrawCircle(540f, 1935f, 13f, white);
        }

        // The scrollbar.
        using var track = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var thumb = new SKPaint { Color = Red, IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(162f, 2057f, 918f, 2069f), 6f, 6f, track);
        var thumbW = 173f;
        var t = MaxOffset > 0f ? Math.Clamp(_offset / MaxOffset, 0f, 1f) : 0f;
        var thumbX = 162f + t * (756f - thumbW);
        canvas.DrawRoundRect(new SKRect(thumbX, 2057f, thumbX + thumbW, 2069f), 6f, 6f, thumb);

        _exit = new SKRect(469f, 2191f, 609f, 2348f);
        if (Img("rotomphone/shell/menu_close_button.png") is { } close) canvas.DrawImage(close, _exit, Smooth);
        canvas.Restore();
        _shift = shift;
    }

    private float _shift;

    private static void DrawPerson(SKCanvas canvas, SKPaint paint, float cx, float foot, float height)
    {
        var head = height * 0.075f;
        canvas.DrawCircle(cx, foot - height + head, head, paint);
        var shoulder = foot - height + head * 2.4f;
        var hip = foot - height * 0.46f;
        canvas.DrawRoundRect(new SKRect(cx - height * 0.17f, shoulder, cx + height * 0.17f, hip), height * 0.06f, height * 0.06f, paint);
        canvas.DrawRoundRect(new SKRect(cx - height * 0.15f, hip - 8f, cx - height * 0.02f, foot), height * 0.04f, height * 0.04f, paint);
        canvas.DrawRoundRect(new SKRect(cx + height * 0.02f, hip - 8f, cx + height * 0.15f, foot), height * 0.04f, height * 0.04f, paint);
        canvas.DrawRoundRect(new SKRect(cx - height * 0.25f, shoulder + 6f, cx - height * 0.18f, hip - 30f), height * 0.035f, height * 0.035f, paint);
        canvas.DrawRoundRect(new SKRect(cx + height * 0.18f, shoulder + 6f, cx + height * 0.25f, hip - 30f), height * 0.035f, height * 0.035f, paint);
    }

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        var dp = Width > 0 ? (float)(CanvasSize.Width / Width) : 1f;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _timer?.Stop();
                _down = true;
                _moved = false;
                _press = _finger = e.Location;
                _velocity = 0f;
                break;

            case SKTouchAction.Moved:
            {
                if (!_down) break;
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
                if (_moved)
                {
                    if (e.ActionType == SKTouchAction.Released) StartFling();
                }
                else if (e.ActionType == SKTouchAction.Released)
                {
                    var x = e.Location.X / K;
                    var y = e.Location.Y / K - _shift;
                    if (_exit.Contains(x, y)) Close?.Invoke();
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
