using System.Globalization;
using System.Text;
using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The Pokémon screen: all the boxes of the Bank in one tall column that scrolls freely (with a fling), over a still background.
/// Each box is its model picture, its name written with the letter pictures, and 30 slots with the Pokémon.
/// Tap = summary, long press on a Pokémon = pick it up and drop it in another slot (or box), long press on the name = rename / change the model.
/// Drawn in design units of the 1080-wide frame, scaled to the canvas width.
/// </summary>
public sealed class PokemonBoxesView : SKCanvasView
{
    // Geometry of the Figma frame (design units).
    private const float DesignW = 1080f, DesignH = 2400f;
    private const float FrameW = 1037f, FrameH = 989f, FrameLeft = 21f, FirstTop = 142f, Pitch = 1039f;
    private const float PngMargin = 10f;
    private const float GridTop = 104f, CellW = 174f, CellH = 177f, CellSize = 167f, IconSize = 174f;
    private const float NameCentreY = 46f, NameMaxWidth = 520f;
    private const float BottomRoom = 460f; // space under the last box, for the Rotom button
    private const int Columns = 6, Rows = 5, ThumbLimit = 220, BoxImageLimit = 5;
    private const int HoldMs = 450;

    private const string Folder = "rotomphone/pokemon/";

    public static readonly string[] AssetNames = BuildAssetNames();

    private static string[] BuildAssetNames()
    {
        var names = new List<string> { Folder + "pokemon_background.webp" };
        for (var c = 'a'; c <= 'z'; c++) names.Add($"{Folder}glyph_lower_{c}.png");
        for (var c = 'A'; c <= 'Z'; c++) names.Add($"{Folder}glyph_upper_{c}.png");
        for (var d = 0; d <= 9; d++) names.Add($"{Folder}glyph_digit_{d}.png");
        names.AddRange([Folder + "glyph_lower_egrave.png", Folder + "glyph_lower_eacute.png", Folder + "glyph_lower_icirc.png", Folder + "glyph_upper_Eacute.png"]);
        return [.. names];
    }

    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private static readonly SKSamplingOptions Crisp = new(SKFilterMode.Nearest, SKMipmapMode.None);

    private sealed class Thumb
    {
        public SKImage Image = null!;
        public bool Home;
        public LinkedListNode<Guid>? Node;
    }

    private readonly IBankService _bank;
    private readonly ISpriteService _sprites;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    private readonly Dictionary<(int Box, int Slot), BankEntry> _cells = [];
    private int _boxCount = 1;

    private readonly Dictionary<Guid, Thumb> _thumbs = [];
    private readonly LinkedList<Guid> _thumbOrder = new();
    private readonly HashSet<Guid> _homeRequested = [];
    private readonly HashSet<Guid> _spriteRequested = [];

    private readonly Dictionary<int, SKImage> _boxImages = [];
    private readonly LinkedList<int> _boxOrder = new();
    private readonly HashSet<int> _boxLoading = [];
    private SKImage? _background;
    private bool _backgroundRequested;

    private float _scroll; // design units from the top of the column
    private float _velocity; // design units per millisecond
    private long _lastTick;
    private IDispatcherTimer? _timer;

    // Touch state.
    private SKPoint _press;
    private SKPoint _finger;
    private bool _down, _moved, _scrolling, _dragging;
    private (int Box, int Slot)? _pressCell;
    private int _pressName = -1;
    private IDispatcherTimer? _hold;
    private bool _holdFired;
    private readonly List<(long T, float Y)> _samples = [];

    // The Pokémon in hand.
    private BankEntry? _carried;
    private (int Box, int Slot) _carriedFrom;
    private (int Box, int Slot)? _hover;

    public PokemonBoxesView(IBankService bank, ISpriteService sprites)
    {
        _bank = bank;
        _sprites = sprites;
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
    }

    /// <summary>Opens the summary of a Pokémon.</summary>
    public Action<BankEntry>? OpenSummary { get; set; }

    /// <summary>Horizontal drags go to the shell, which swipes between the three screens.</summary>
    public Action? DragBegan { get; set; }

    public Action<double>? DragMoved { get; set; }

    public Action<double>? DragEnded { get; set; }

    private float K => CanvasSize.Width > 0 ? CanvasSize.Width / DesignW : 1f;

    private float PixelsPerDp => Width > 0 ? (float)(CanvasSize.Width / Width) : 1f;

    private float ViewHeight => K > 0 ? CanvasSize.Height / K : DesignH;

    private float MaxScroll => Math.Max(0f, FirstTop + _boxCount * Pitch + BottomRoom - ViewHeight);

    /// <summary>Reads the Bank again (a box may have been added, a Pokémon changed). Called when the screen comes into view.</summary>
    public void Refresh()
    {
        try
        {
            ReloadCells();
        }
        catch (Exception error)
        {
            AppLog.Warn("boxes", $"Could not read the Bank: {error.Message}");
        }
        _scroll = Math.Clamp(_scroll, 0f, MaxScroll);
        InvalidateSurface();
    }

    /// <summary>Adds a box (random model) and scrolls to it.</summary>
    public void AddBox()
    {
        try
        {
            _bank.AddBox();
            ReloadCells();
            var index = _boxCount - 1;
            BoxStyles.RandomModel(index);
            BoxStyles.SetName(index, $"Boîte {index + 1}");
            _scroll = MaxScroll;
        }
        catch (Exception error)
        {
            AppLog.Warn("boxes", $"Could not add a box: {error.Message}");
        }
        InvalidateSurface();
    }

    public void Pause()
    {
        _timer?.Stop();
        _velocity = 0f;
        CancelHold();
    }

    private void ReloadCells()
    {
        _cells.Clear();
        foreach (var e in _bank.GetAll()) _cells[(e.Box, e.Slot)] = e;
        _boxCount = Math.Max(1, _bank.BoxCount);
    }

    // ── Pictures ─────────────────────────────────────────────────────────────

    private SKImage? BoxImage(int model)
    {
        if (_boxImages.TryGetValue(model, out var image))
        {
            _boxOrder.Remove(model);
            _boxOrder.AddFirst(model);
            return image;
        }
        if (!_boxLoading.Add(model)) return null;
        _ = Task.Run(async () =>
        {
            SKImage? loaded = null;
            try
            {
                await using var stream = await FileSystem.OpenAppPackageFileAsync($"{Folder}box_{model:000}.webp");
                using var bitmap = SKBitmap.Decode(stream);
                if (bitmap is not null) loaded = SKImage.FromBitmap(bitmap);
            }
            catch (Exception error)
            {
                AppLog.Warn("boxes", $"Box model {model} is missing: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _boxLoading.Remove(model);
                if (loaded is not null)
                {
                    _boxImages[model] = loaded;
                    _boxOrder.AddFirst(model);
                    while (_boxOrder.Count > BoxImageLimit && _boxOrder.Last is { } last)
                    {
                        _boxOrder.RemoveLast();
                        if (_boxImages.Remove(last.Value, out var old)) old.Dispose();
                    }
                }
                InvalidateSurface();
            });
        });
        return null;
    }

    private SKImage? BackgroundPicture()
    {
        if (_background is not null) return _background;
        if (_backgroundRequested) return null;
        _backgroundRequested = true;
        _ = Task.Run(async () =>
        {
            SKImage? loaded = null;
            try
            {
                await using var stream = await FileSystem.OpenAppPackageFileAsync(Folder + "pokemon_background.webp");
                using var bitmap = SKBitmap.Decode(stream);
                if (bitmap is not null) loaded = SKImage.FromBitmap(bitmap);
            }
            catch (Exception error)
            {
                AppLog.Warn("boxes", $"Background missing: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _background = loaded;
                InvalidateSurface();
            });
        });
        return null;
    }

    private SKImage? ThumbFor(BankEntry entry, ref int budget)
    {
        var look = entry.Info.Look;
        if (_thumbs.TryGetValue(entry.Id, out var cached) && (cached.Home || _sprites.HomeUnavailable(look)))
        {
            TouchThumb(cached, entry.Id);
            return cached.Image;
        }

        var home = _sprites.GetHome(look);
        if (home is not null)
        {
            if (budget <= 0) return cached?.Image;
            budget--;
            return Store(entry.Id, MakeThumb(home, false), true);
        }

        if (_sprites.HomeUnavailable(look))
        {
            var pixel = _sprites.GetSprite(look);
            if (pixel is not null)
            {
                if (budget <= 0) return cached?.Image;
                budget--;
                return Store(entry.Id, MakeThumb(pixel, true), false);
            }
            if (_spriteRequested.Add(entry.Id)) _sprites.Warm(look, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
            return cached?.Image;
        }

        if (_homeRequested.Add(entry.Id)) _sprites.WarmHome(look, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
        return cached?.Image;
    }

    private SKImage? Store(Guid id, SKImage? image, bool home)
    {
        if (image is null) return null;
        if (_thumbs.Remove(id, out var old))
        {
            if (old.Node is not null) _thumbOrder.Remove(old.Node);
        }
        var thumb = new Thumb { Image = image, Home = home };
        thumb.Node = _thumbOrder.AddFirst(id);
        _thumbs[id] = thumb;
        while (_thumbOrder.Count > ThumbLimit && _thumbOrder.Last is { } last)
        {
            _thumbOrder.RemoveLast();
            _thumbs.Remove(last.Value, out _);
        }
        return image;
    }

    private void TouchThumb(Thumb thumb, Guid id)
    {
        if (thumb.Node is null || thumb.Node == _thumbOrder.First) return;
        _thumbOrder.Remove(thumb.Node);
        thumb.Node = _thumbOrder.AddFirst(id);
    }

    private static SKImage? MakeThumb(SKBitmap source, bool pixelArt)
    {
        const int s = 174;
        using var surface = SKSurface.Create(new SKImageInfo(s, s, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null) return null;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var room = pixelArt ? 150f : s;
        var scale = Math.Min(room / source.Width, room / source.Height);
        var w = source.Width * scale;
        var h = source.Height * scale;
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, new SKRect((s - w) / 2f, (s - h) / 2f, (s + w) / 2f, (s + h) / 2f), pixelArt ? Crisp : Smooth);
        return surface.Snapshot();
    }

    // ── Names written with the letter pictures ───────────────────────────────

    private static string? GlyphFile(char c)
    {
        if (c is >= 'a' and <= 'z') return $"{Folder}glyph_lower_{c}.png";
        if (c is >= 'A' and <= 'Z') return $"{Folder}glyph_upper_{c}.png";
        if (c is >= '0' and <= '9') return $"{Folder}glyph_digit_{c}.png";
        switch (c)
        {
            case 'è': return Folder + "glyph_lower_egrave.png";
            case 'é': return Folder + "glyph_lower_eacute.png";
            case 'î': return Folder + "glyph_lower_icirc.png";
            case 'É': return Folder + "glyph_upper_Eacute.png";
        }
        // Other accented letters: the plain letter stands in.
        var plain = c.ToString().Normalize(NormalizationForm.FormD);
        return plain.Length > 0 && plain[0] != c && plain[0] < 128 ? GlyphFile(plain[0]) : null;
    }

    /// <summary>Distance from the top of a letter picture to the baseline (ascender line to baseline, 38 units).</summary>
    private const float Baseline = 38f;

    private static bool HasDescender(char c) => c is 'g' or 'j' or 'p' or 'q' or 'y';

    private static void DrawName(SKCanvas canvas, string name, float centreX, float centreY)
    {
        const float gap = 1f, space = 14f;
        var items = new List<(SKImage? Image, char Char, float Width)>();
        foreach (var ch in name)
        {
            if (ch == ' ') { items.Add((null, ' ', space)); continue; }
            var file = GlyphFile(ch);
            var image = file is null ? null : RotomAssets.Get(file);
            if (image is not null) items.Add((image, ch, image.Width));
            else items.Add((null, ch, ch is '-' or '\'' or '.' or ',' ? 12f : 24f));
        }
        if (items.Count == 0) return;
        var total = items.Sum(i => i.Width) + gap * (items.Count - 1);
        var scale = total > NameMaxWidth ? NameMaxWidth / total : 1f;
        var x = centreX - total * scale / 2f;
        var top = centreY - Baseline * scale / 2f;
        using var font = new SKFont(RotomFont.Face, 34f * scale) { Edging = SKFontEdging.Antialias, Subpixel = true };
        using var text = new SKPaint { Color = SKColors.White, IsAntialias = true };
        foreach (var (image, ch, width) in items)
        {
            if (image is not null)
            {
                var bottom = top + (HasDescender(ch) ? Baseline + 10f : Baseline) * scale;
                canvas.DrawImage(image, new SKRect(x, bottom - image.Height * scale, x + image.Width * scale, bottom), Smooth);
            }
            else if (ch != ' ')
            {
                canvas.DrawText(ch.ToString(), x, top + Baseline * scale, SKTextAlign.Left, font, text);
            }
            x += (width + gap) * scale;
        }
    }

    // ── Painting ─────────────────────────────────────────────────────────────

    private static float BoxTop(int box) => FirstTop + box * Pitch;

    private SKRect CellRect(int box, int slot)
    {
        var col = slot % Columns;
        var row = slot / Columns;
        var x = FrameLeft + col * CellW;
        var y = BoxTop(box) + GridTop + row * CellH;
        return new SKRect(x, y, x + CellSize, y + CellSize);
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColor.Parse("#8FD0B5"));
        var k = e.Info.Width / DesignW;
        var viewH = e.Info.Height / k;

        // The still background: it covers the screen and does not move.
        if (BackgroundPicture() is { } back)
        {
            var scale = Math.Max(e.Info.Width / (float)back.Width, e.Info.Height / (float)back.Height);
            var w = back.Width * scale;
            var h = back.Height * scale;
            canvas.DrawImage(back, new SKRect((e.Info.Width - w) / 2f, (e.Info.Height - h) / 2f, (e.Info.Width + w) / 2f, (e.Info.Height + h) / 2f), Smooth);
        }

        canvas.Save();
        canvas.Scale(k);
        canvas.Translate(0f, -_scroll);

        var first = Math.Max(0, (int)MathF.Floor((_scroll - FirstTop) / Pitch));
        var last = Math.Min(_boxCount - 1, (int)MathF.Floor((_scroll + viewH - FirstTop) / Pitch));
        var budget = 8;
        var badges = new List<SKRect>();
        for (var box = first; box <= last; box++)
        {
            var top = BoxTop(box);
            var picture = BoxImage(BoxStyles.ModelOf(box));
            if (picture is not null)
                canvas.DrawImage(picture, new SKRect(FrameLeft - PngMargin, top - PngMargin, FrameLeft - PngMargin + picture.Width, top - PngMargin + picture.Height), Smooth);
            else
            {
                using var soft = new SKPaint { Color = SKColors.White.WithAlpha(110), IsAntialias = true };
                canvas.DrawRoundRect(new SKRect(FrameLeft, top, FrameLeft + FrameW, top + FrameH), 36f, 36f, soft);
            }

            DrawName(canvas, BoxStyles.NameOf(box), FrameLeft + FrameW / 2f, top + NameCentreY);

            for (var slot = 0; slot < Columns * Rows; slot++)
            {
                if (!_cells.TryGetValue((box, slot), out var entry)) continue;
                if (_carried is not null && _carried.Id == entry.Id) continue;
                var cell = CellRect(box, slot);
                var icon = ThumbFor(entry, ref budget);
                if (icon is not null)
                    canvas.DrawImage(icon, new SKRect(cell.Left - 3f, cell.Top - 3f, cell.Left - 3f + IconSize, cell.Top - 3f + IconSize), Smooth);
                if (entry.Info.HeldItem is > 0)
                    badges.Add(new SKRect(cell.Left * k, (cell.Top - _scroll) * k, cell.Right * k, (cell.Bottom - _scroll) * k));
            }
        }

        // Where the carried Pokémon would land.
        if (_carried is not null && _hover is { } over && over.Box >= 0 && over.Box < _boxCount)
        {
            using var frame = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 7f };
            using var glow = new SKPaint { Color = SKColor.Parse("#FF5437").WithAlpha(70), IsAntialias = true };
            var r = CellRect(over.Box, over.Slot);
            canvas.DrawRoundRect(r, 22f, 22f, glow);
            canvas.DrawRoundRect(r, 22f, 22f, frame);
        }

        canvas.Restore();

        foreach (var rect in badges) BoxGridRenderer.DrawHeldItemBadge(canvas, rect);

        if (_carried is not null)
        {
            var icon = _thumbs.TryGetValue(_carried.Id, out var t) ? t.Image : null;
            if (icon is not null)
            {
                var size = IconSize * k * 1.15f;
                var dest = new SKRect(_finger.X - size / 2f, _finger.Y - size * 0.62f, _finger.X + size / 2f, _finger.Y + size * 0.38f);
                using var shadow = new SKPaint { Color = SKColors.Black.WithAlpha(60), IsAntialias = true };
                canvas.DrawOval(new SKRect(dest.Left + size * 0.2f, dest.Bottom - size * 0.12f, dest.Right - size * 0.2f, dest.Bottom + size * 0.04f), shadow);
                canvas.DrawImage(icon, dest, Smooth);
            }
        }

        if (budget <= 0) MainThread.BeginInvokeOnMainThread(InvalidateSurface);
    }

    // ── Touch ────────────────────────────────────────────────────────────────

    private (int Box, int Slot)? CellAt(SKPoint pixel, bool nearest = false)
    {
        var k = K;
        var x = pixel.X / k;
        var y = pixel.Y / k + _scroll;
        var box = (int)MathF.Floor((y - FirstTop) / Pitch);
        if (box < 0 || box >= _boxCount) return null;
        var fx = x - FrameLeft;
        var fy = y - BoxTop(box) - GridTop;
        var col = (int)MathF.Floor(fx / CellW);
        var row = (int)MathF.Floor(fy / CellH);
        if (nearest)
        {
            col = Math.Clamp(col, 0, Columns - 1);
            row = Math.Clamp(row, 0, Rows - 1);
        }
        if (col < 0 || col >= Columns || row < 0 || row >= Rows) return null;
        return (box, row * Columns + col);
    }

    private int NameAt(SKPoint pixel)
    {
        var k = K;
        var x = pixel.X / k;
        var y = pixel.Y / k + _scroll;
        var box = (int)MathF.Floor((y - FirstTop) / Pitch);
        if (box < 0 || box >= _boxCount) return -1;
        var fx = x - FrameLeft;
        var fy = y - BoxTop(box);
        return fx is > 200f and < 840f && fy is > 14f and < 92f ? box : -1;
    }

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        var dp = PixelsPerDp;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _down = true;
                _moved = false;
                _scrolling = false;
                _dragging = false;
                _holdFired = false;
                _press = e.Location;
                _finger = e.Location;
                _velocity = 0f;
                _samples.Clear();
                _samples.Add((_clock.ElapsedMilliseconds, e.Location.Y));
                _pressCell = CellAt(e.Location);
                _pressName = NameAt(e.Location);
                if ((_pressCell is { } pc && _cells.ContainsKey(pc)) || _pressName >= 0) StartHold();
                break;

            case SKTouchAction.Moved:
            {
                if (!_down) break;
                var dx = (e.Location.X - _press.X) / dp;
                var dy = (e.Location.Y - _press.Y) / dp;
                var previous = _finger;
                _finger = e.Location;

                if (_carried is not null)
                {
                    _hover = CellAt(e.Location, nearest: true);
                    StartTimer();
                    InvalidateSurface();
                    break;
                }

                if (!_moved && (Math.Abs(dx) > 10f || Math.Abs(dy) > 10f))
                {
                    _moved = true;
                    CancelHold();
                    if (Math.Abs(dx) > Math.Abs(dy))
                    {
                        _dragging = true;
                        DragBegan?.Invoke();
                    }
                    else _scrolling = true;
                }

                if (_dragging) DragMoved?.Invoke(dx);
                else if (_scrolling)
                {
                    _scroll = Math.Clamp(_scroll - (e.Location.Y - previous.Y) / K, 0f, MaxScroll);
                    _samples.Add((_clock.ElapsedMilliseconds, e.Location.Y));
                    if (_samples.Count > 12) _samples.RemoveAt(0);
                    InvalidateSurface();
                }
                break;
            }

            case SKTouchAction.Released:
                Release(e.Location, cancelled: false, dp);
                break;

            case SKTouchAction.Cancelled:
                Release(e.Location, cancelled: true, dp);
                break;
        }
    }

    private void Release(SKPoint at, bool cancelled, float dp)
    {
        if (!_down) return;
        _down = false;
        CancelHold();

        if (_carried is not null)
        {
            Drop(cancelled ? null : CellAt(at, nearest: true));
            return;
        }

        if (_dragging)
        {
            _dragging = false;
            DragEnded?.Invoke(cancelled ? 0 : (at.X - _press.X) / dp);
            return;
        }

        if (_scrolling)
        {
            _scrolling = false;
            if (!cancelled) StartFling();
            return;
        }

        if (!cancelled && !_moved && !_holdFired && _pressCell is { } cell && _cells.TryGetValue(cell, out var entry))
        {
            Buzz(HapticFeedbackType.Click);
            OpenSummary?.Invoke(entry);
        }
    }

    // ── Hold: pick up a Pokémon or edit a box ────────────────────────────────

    private void StartHold()
    {
        _hold ??= Dispatcher.CreateTimer();
        _hold.Interval = TimeSpan.FromMilliseconds(HoldMs);
        _hold.IsRepeating = false;
        _hold.Tick -= OnHold;
        _hold.Tick += OnHold;
        _hold.Start();
    }

    private void CancelHold() => _hold?.Stop();

    private void OnHold(object? sender, EventArgs e)
    {
        _hold?.Stop();
        if (!_down || _moved) return;
        if (_pressCell is { } cell && _cells.TryGetValue(cell, out var entry))
        {
            _holdFired = true;
            _carried = entry;
            _carriedFrom = cell;
            _hover = cell;
            Buzz(HapticFeedbackType.LongPress);
            StartTimer();
            InvalidateSurface();
        }
        else if (_pressName >= 0)
        {
            _holdFired = true;
            Buzz(HapticFeedbackType.LongPress);
            var box = _pressName;
            _down = false;
            _ = EditBoxAsync(box);
        }
    }

    private void Drop(( int Box, int Slot)? target)
    {
        var entry = _carried;
        var from = _carriedFrom;
        _carried = null;
        _hover = null;
        if (entry is not null && target is { } to && to != from)
        {
            try
            {
                var placements = new List<(Guid Id, int Box, int Slot)> { (entry.Id, to.Box, to.Slot) };
                if (_cells.TryGetValue(to, out var other)) placements.Add((other.Id, from.Box, from.Slot));
                _bank.Place(placements);
                ReloadCells();
                Buzz(HapticFeedbackType.Click);
            }
            catch (Exception error)
            {
                AppLog.Warn("boxes", $"Could not move the Pokémon: {error.Message}");
            }
        }
        InvalidateSurface();
    }

    private async Task EditBoxAsync(int box)
    {
        try
        {
            var page = Window?.Page;
            if (page is null) return;
            const string rename = "Renommer", next = "Modèle suivant", previous = "Modèle précédent", random = "Modèle au hasard";
            var choice = await page.DisplayActionSheetAsync(BoxStyles.NameOf(box), "Annuler", null, rename, next, previous, random);
            switch (choice)
            {
                case rename:
                    var name = await page.DisplayPromptAsync("Nom de la boîte", "Entre le nouveau nom :", "OK", "Annuler", null, 24, null, BoxStyles.NameOf(box));
                    if (name is not null) BoxStyles.SetName(box, name);
                    break;
                case next: BoxStyles.StepModel(box, 1); break;
                case previous: BoxStyles.StepModel(box, -1); break;
                case random: BoxStyles.RandomModel(box); break;
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("boxes", $"Editing a box failed: {error.Message}");
        }
        InvalidateSurface();
    }

    private static void Buzz(HapticFeedbackType kind)
    {
        try { HapticFeedback.Default.Perform(kind); } catch (Exception) { /* no vibrator */ }
    }

    // ── Fling and edge scrolling while carrying ──────────────────────────────

    private void StartFling()
    {
        float velocity = 0f;
        var now = _clock.ElapsedMilliseconds;
        var recent = _samples.Where(s => now - s.T < 120).ToList();
        if (recent.Count >= 2)
        {
            var span = recent[^1].T - recent[0].T;
            if (span > 0) velocity = -(recent[^1].Y - recent[0].Y) / K / span;
        }
        _velocity = Math.Clamp(velocity, -6f, 6f);
        if (Math.Abs(_velocity) > 0.05f) StartTimer();
        else _velocity = 0f;
    }

    private void StartTimer()
    {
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

        if (_carried is not null)
        {
            // Close to the top or bottom edge, the column scrolls by itself.
            var y = _finger.Y / K;
            var viewH = ViewHeight;
            const float zone = 300f;
            var speed = 0f;
            if (y < 113f + zone) speed = -(113f + zone - y) / zone * 1.6f;
            else if (y > viewH - zone) speed = (y - (viewH - zone)) / zone * 1.6f;
            if (Math.Abs(speed) > 0.01f)
            {
                _scroll = Math.Clamp(_scroll + speed * dt, 0f, MaxScroll);
                _hover = CellAt(_finger, nearest: true);
                InvalidateSurface();
            }
            return;
        }

        if (_down && _scrolling) return;

        var next = _scroll + _velocity * dt;
        var clamped = Math.Clamp(next, 0f, MaxScroll);
        if (clamped != next) _velocity = 0f;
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
