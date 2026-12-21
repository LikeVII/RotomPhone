using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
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
    private const float FrameW = 1037f, FrameH = 989f, FrameLeft = 21f, Pitch = 1039f;
    private const float PngMargin = 10f;
    private const float GridTop = 104f, CellW = 174f, CellH = 177f, CellSize = 167f, IconSize = 174f;
    private const float NameCentreY = 46f, NameMaxWidth = 520f;
    private const float BottomRoom = 460f; // space under the last box, for the Rotom button
    private const int Columns = 6, Rows = 5, BoxImageLimit = 5;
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

    private static readonly SKPaint BlackPaint = new() { ColorFilter = SKColorFilter.CreateBlendMode(SKColors.Black, SKBlendMode.SrcIn) };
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

    private sealed class ThumbCache(int size, int limit)
    {
        public readonly int Size = size;
        public readonly int Limit = limit;
        public readonly Dictionary<Guid, Thumb> Map = [];
        public readonly LinkedList<Guid> Order = new();
    }

    private readonly ThumbCache _big = new(174, 220);
    private readonly ThumbCache _tiny = new(56, 900);
    private readonly HashSet<Guid> _homeRequested = [];
    private readonly HashSet<Guid> _spriteRequested = [];

    private readonly Dictionary<int, SKImage> _boxImages = [];
    private readonly LinkedList<int> _boxOrder = new();
    private readonly HashSet<int> _boxLoading = [];
    private SKImage? _background;
    private bool _backgroundRequested;

    private float _scroll; // design units from the top of the column
    private float _ovScroll; // the same, in the overview of all the boxes
    private bool _overview;
    private int _pressThumb = -1;
    private HashSet<Guid>? _matches;
    private readonly Dictionary<int, SKImage> _smallBoxes = [];
    private readonly LinkedList<int> _smallOrder = new();
    private readonly HashSet<int> _smallLoading = [];
    private const float OvTop = 250f, OvPitch = 380f, ThumbW = 326f, ThumbH = 310f, OvLeft = 25.5f, OvStep = 351.5f;
    private float _velocity; // design units per millisecond
    private long _lastTick;
    private IDispatcherTimer? _timer;

    // Touch state.
    private SKPoint _press;
    private SKPoint _finger;
    private bool _down, _moved, _scrolling, _dragging;
    private (int Box, int Slot)? _pressCell;
    private int _pressName = -1;

    // Save mode: the boxes of a game save (read only) with the team in a small box above them.
    private const float PartyBlock = 310f;
    private const int PartyName = 100000;
    private bool _saveMode;

    private float FirstTop => _saveMode ? 142f + PartyBlock : 142f;

    private string BoxName(int box) => _saveMode ? $"Boîte {box + 1}" : BoxStyles.NameOf(box);

    private int BoxModel(int box) => _saveMode ? BoxStyles.Models[(box * 7 + 3) % BoxStyles.Models.Length] : BoxStyles.ModelOf(box);

    /// <summary>Save mode: a Pokémon was tapped (box -1 is the team).</summary>
    public Action<int, int, BankEntry>? SaveCellTapped { get; set; }

    /// <summary>Save mode: the name of a box was tapped (-1 is the team).</summary>
    public Action<int>? SaveBoxTapped { get; set; }

    private readonly HashSet<Guid> _eggs = [];

    /// <summary>The id the view gives to a Pokémon of a save (save mode).</summary>
    public static Guid SaveCellId(int box, int slot) => new(box + 2, (short)slot, 0, new byte[8]);

    private static SKImage? _eggPicture;
    private static bool _eggRequested;

    /// <summary>The app's egg picture (the egg of the PKHeX sprite set, same pixel art as the other Pokémon), loaded once.</summary>
    private SKImage? EggPicture()
    {
        if (_eggPicture is not null) return _eggPicture;
        if (_eggRequested) return null;
        _eggRequested = true;
        _ = Task.Run(async () =>
        {
            SKBitmap? bitmap;
            try { bitmap = await DecodeAsset("sprites/b_egg.png").ConfigureAwait(false); }
            catch (Exception) { return; }
            if (bitmap is null) return;
            using (bitmap)
            {
                var opaque = bitmap.Info.Rect;
                var (minX, minY, maxX, maxY) = (bitmap.Width, bitmap.Height, -1, -1);
                for (var y = 0; y < bitmap.Height; y++)
                    for (var x = 0; x < bitmap.Width; x++)
                        if (bitmap.GetPixel(x, y).Alpha > 8) { minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y); }
                if (maxX >= minX) opaque = new SKRectI(minX, minY, maxX + 1, maxY + 1);
                using var cut = new SKBitmap();
                if (!bitmap.ExtractSubset(cut, opaque)) return;
                _eggPicture = MakeThumb(cut, true, 160);
            }
            MainThread.BeginInvokeOnMainThread(InvalidateSurface);
        });
        return null;
    }

    /// <summary>An egg, drawn as the app's egg (a plain oval only while the picture loads).</summary>
    private void DrawEgg(SKCanvas canvas, SKRect box, bool black)
    {
        if (EggPicture() is { } picture)
        {
            if (black) canvas.DrawImage(picture, box, Smooth, BlackPaint);
            else canvas.DrawImage(picture, box, Smooth);
            return;
        }
        var w = box.Width * 0.5f;
        var h = box.Height * 0.64f;
        var rect = new SKRect(box.MidX - w / 2f, box.MidY - h / 2f + box.Height * 0.04f, box.MidX + w / 2f, box.MidY + h / 2f + box.Height * 0.04f);
        using var fill = new SKPaint { Color = black ? SKColors.Black : SKColor.Parse("#FBF3D6"), IsAntialias = true };
        canvas.DrawOval(rect, fill);
    }

    // The eggs of the Bank: the index keeps no egg flag, so the files are read once, in the background.
    private readonly HashSet<Guid> _eggsScanned = [];

    private void ScanBankEggs()
    {
        var todo = _cells.Values.Where(e => _eggsScanned.Add(e.Id)).ToList();
        if (todo.Count == 0) return;
        _ = Task.Run(() =>
        {
            var found = new List<Guid>();
            foreach (var entry in todo)
            {
                try
                {
                    if (EntityBytes.Parse(_bank.GetData(entry.Id), entry.Info.Format) is { IsEgg: true }) found.Add(entry.Id);
                }
                catch (Exception) { /* unreadable: drawn as its species */ }
            }
            if (found.Count == 0) return;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                foreach (var id in found) _eggs.Add(id);
                InvalidateSurface();
            });
        });
    }

    /// <summary>Shows a game save instead of the Bank: nothing can be moved, only tapped to be cloned.</summary>
    public void SetSave(IReadOnlyList<SlotSummary> slots, int generation, string source)
    {
        _saveMode = true;
        _cells.Clear();
        _eggs.Clear();
        var boxes = 0;
        foreach (var slot in slots)
        {
            if (slot.Box >= 0) boxes = Math.Max(boxes, slot.Box + 1);
            if (slot.Species is not > 0) continue;
            var id = SaveCellId(slot.Box, slot.Slot);
            if (slot.IsEgg) _eggs.Add(id);
            var info = new BankEntryInfo(slot.Species.Value, slot.Form, slot.IsShiny, slot.Nickname ?? "", 0, generation, source, null,
                slot.HeldItem > 0 ? slot.HeldItem : null, slot.Traits);
            _cells[(slot.Box, slot.Slot)] = new BankEntry(id, slot.Box, slot.Slot, info, DateTimeOffset.UtcNow);
        }
        _boxCount = Math.Max(1, boxes);
        _scroll = 0f;
        InvalidateSurface();
    }
    private IDispatcherTimer? _hold;
    private bool _holdFired;
    private readonly List<(long T, float Y)> _samples = [];

    // The Pokémon in hand.
    private BankEntry? _carried;
    private SKImage? _carriedImage;
    private int _carriedBox = -1;
    private int _hoverBox = -1;
    private int _pressCorner = -1;
    private bool _edgePress, _bar;
    private HashSet<int> _matchBoxes = [];
    private bool _picker;
    private int _pickBox = -1;
    private bool Carrying => _carried is not null || _carriedBox >= 0;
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

    private float MaxScroll => Math.Max(0f, _overview
        ? OvTop + (ItemCount + 2) / 3 * OvPitch + BottomRoom - ViewHeight
        : FirstTop + _boxCount * Pitch + BottomRoom - ViewHeight);

    private float Scroll
    {
        get => _overview ? _ovScroll : _scroll;
        set
        {
            if (_overview) _ovScroll = value;
            else _scroll = value;
        }
    }

    /// <summary>The Pokémon that match the search (the others are drawn black); null = no search.</summary>
    public void SetMatches(HashSet<Guid>? matches)
    {
        _matches = matches;
        UpdateMatchBoxes();
        InvalidateSurface();
    }

    private void UpdateMatchBoxes()
    {
        _matchBoxes = _matches is null ? [] : [.. _cells.Where(p => _matches.Contains(p.Value.Id)).Select(p => p.Key.Box)];
    }

    public bool HasSearch => _matches is not null;

    public bool OverviewOpen => _overview;

    /// <summary>The thumbnails of all the boxes, three per row.</summary>
    public void ShowOverview()
    {
        _velocity = 0f;
        _picker = false;
        _overview = true;
        _ovScroll = Math.Clamp(_ovScroll, 0f, MaxScroll);
        InvalidateSurface();
    }

    /// <summary>Shows every model picture so that one can be chosen for a box.</summary>
    public void ShowModelPicker(int box)
    {
        _picker = true;
        _pickBox = box;
        _overview = true;
        _velocity = 0f;
        _ovScroll = Math.Clamp(Array.IndexOf(BoxStyles.Models, BoxStyles.ModelOf(box)) / 3 * OvPitch, 0f, MaxScroll);
        InvalidateSurface();
    }

    private int ItemCount => _picker ? BoxStyles.Models.Length : _boxCount;

    public void HideOverview()
    {
        _velocity = 0f;
        _picker = false;
        _overview = false;
        InvalidateSurface();
    }

    private void GoToBox(int box)
    {
        _overview = false;
        _picker = false;
        _velocity = 0f;
        _scroll = Math.Clamp(box * Pitch, 0f, MaxScroll);
        InvalidateSurface();
    }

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
        _overview = false;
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
        if (_saveMode) return;
        _cells.Clear();
        foreach (var e in _bank.GetAll()) _cells[(e.Box, e.Slot)] = e;
        _boxCount = Math.Max(1, _bank.BoxCount);
        ScanBankEggs();
        UpdateMatchBoxes();
    }

    // ── Pictures ─────────────────────────────────────────────────────────────

    /// <summary>Reads a bundled picture fully into memory, then decodes it (the package stream cannot be decoded directly).</summary>
    private static async Task<SKBitmap?> DecodeAsset(string name)
    {
        await using var stream = await FileSystem.OpenAppPackageFileAsync(name);
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        var bitmap = SKBitmap.Decode(memory.ToArray());
        if (bitmap is null) AppLog.Warn("boxes", $"Could not decode {name}");
        return bitmap;
    }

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
                using var bitmap = await DecodeAsset($"{Folder}box_{model:000}.webp");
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
                using var bitmap = await DecodeAsset(Folder + "pokemon_background.webp");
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

    private SKImage? ThumbFor(ThumbCache cache, BankEntry entry, ref int budget)
    {
        if (_eggs.Contains(entry.Id)) return EggPicture();
        var look = entry.Info.Look;
        if (cache.Map.TryGetValue(entry.Id, out var cached) && (cached.Home || _sprites.HomeUnavailable(look)))
        {
            TouchThumb(cache, cached, entry.Id);
            return cached.Image;
        }

        var home = _sprites.GetHome(look);
        if (home is not null)
        {
            if (budget <= 0) return cached?.Image;
            budget--;
            return Store(cache, entry.Id, MakeThumb(home, false, cache.Size), true);
        }

        if (_sprites.HomeUnavailable(look))
        {
            var pixel = _sprites.GetSprite(look);
            if (pixel is not null)
            {
                if (budget <= 0) return cached?.Image;
                budget--;
                return Store(cache, entry.Id, MakeThumb(pixel, true, cache.Size), false);
            }
            if (_spriteRequested.Add(entry.Id)) _sprites.Warm(look, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
            return cached?.Image;
        }

        if (_homeRequested.Add(entry.Id)) _sprites.WarmHome(look, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
        return cached?.Image;
    }

    private static SKImage? Store(ThumbCache cache, Guid id, SKImage? image, bool home)
    {
        if (image is null) return null;
        if (cache.Map.Remove(id, out var old) && old.Node is not null) cache.Order.Remove(old.Node);
        var thumb = new Thumb { Image = image, Home = home };
        thumb.Node = cache.Order.AddFirst(id);
        cache.Map[id] = thumb;
        while (cache.Order.Count > cache.Limit && cache.Order.Last is { } last)
        {
            cache.Order.RemoveLast();
            cache.Map.Remove(last.Value, out _);
        }
        return image;
    }

    private static void TouchThumb(ThumbCache cache, Thumb thumb, Guid id)
    {
        if (thumb.Node is null || thumb.Node == cache.Order.First) return;
        cache.Order.Remove(thumb.Node);
        thumb.Node = cache.Order.AddFirst(id);
    }

    private static SKImage? MakeThumb(SKBitmap source, bool pixelArt, int s)
    {
        using var surface = SKSurface.Create(new SKImageInfo(s, s, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null) return null;
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var room = pixelArt ? s * 0.86f : s;
        var scale = Math.Min(room / source.Width, room / source.Height);
        var w = source.Width * scale;
        var h = source.Height * scale;
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, new SKRect((s - w) / 2f, (s - h) / 2f, (s + w) / 2f, (s + h) / 2f), pixelArt ? Crisp : Smooth);
        return surface.Snapshot();
    }

    // ── Names written with the letter pictures ───────────────────────────────

    /// <summary>The accented French letters: picture name (made by native/tools/build_french_glyphs.py).</summary>
    private static readonly Dictionary<char, string> FrenchGlyphs = new()
    {
        ['à'] = "lower_agrave", ['â'] = "lower_acirc", ['ä'] = "lower_auml", ['é'] = "lower_eacute", ['è'] = "lower_egrave",
        ['ê'] = "lower_ecirc", ['ë'] = "lower_euml", ['î'] = "lower_icirc", ['ï'] = "lower_iuml", ['ô'] = "lower_ocirc",
        ['ö'] = "lower_ouml", ['ù'] = "lower_ugrave", ['û'] = "lower_ucirc", ['ü'] = "lower_uuml", ['ÿ'] = "lower_yuml",
        ['ç'] = "lower_ccedil", ['œ'] = "lower_oe", ['æ'] = "lower_ae",
        ['À'] = "upper_Agrave", ['Â'] = "upper_Acirc", ['Ä'] = "upper_Auml", ['É'] = "upper_Eacute", ['È'] = "upper_Egrave",
        ['Ê'] = "upper_Ecirc", ['Ë'] = "upper_Euml", ['Î'] = "upper_Icirc", ['Ï'] = "upper_Iuml", ['Ô'] = "upper_Ocirc",
        ['Ö'] = "upper_Ouml", ['Ù'] = "upper_Ugrave", ['Û'] = "upper_Ucirc", ['Ü'] = "upper_Uuml", ['Ÿ'] = "upper_Yuml",
        ['Ç'] = "upper_Ccedil", ['Œ'] = "upper_OE", ['Æ'] = "upper_AE",
    };

    private static string? GlyphFile(char c)
    {
        if (c is >= 'a' and <= 'z') return $"{Folder}glyph_lower_{c}.png";
        if (c is >= 'A' and <= 'Z') return $"{Folder}glyph_upper_{c}.png";
        if (c is >= '0' and <= '9') return $"{Folder}glyph_digit_{c}.png";
        if (FrenchGlyphs.TryGetValue(c, out var stem)) return $"{Folder}glyph_{stem}.png";
        // Other accented letters: the plain letter stands in.
        var plain = c.ToString().Normalize(NormalizationForm.FormD);
        return plain.Length > 0 && plain[0] != c && plain[0] < 128 ? GlyphFile(plain[0]) : null;
    }

    /// <summary>Distance from the top of a letter picture to the baseline (ascender line to baseline, 38 units).</summary>
    private const float Baseline = 38f;

    private static bool HasDescender(char c) => c is 'g' or 'j' or 'p' or 'q' or 'y' or 'ç' or 'Ç' or 'ÿ';

    private static void DrawName(SKCanvas canvas, string name, float centreX, float centreY)
    {
        const float gap = -5f, space = 12f;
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

    private float BoxTop(int box) => FirstTop + box * Pitch;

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

        if (_overview)
        {
            DrawOverview(canvas, k, viewH);
            return;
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
            var picture = BoxImage(BoxModel(box));
            if (picture is not null)
                canvas.DrawImage(picture, new SKRect(FrameLeft - PngMargin, top - PngMargin, FrameLeft - PngMargin + picture.Width, top - PngMargin + picture.Height), Smooth);
            else
            {
                using var soft = new SKPaint { Color = SKColors.White.WithAlpha(110), IsAntialias = true };
                canvas.DrawRoundRect(new SKRect(FrameLeft, top, FrameLeft + FrameW, top + FrameH), 36f, 36f, soft);
            }

            if (_matchBoxes.Contains(box))
            {
                using var mark = new SKPaint { Color = SKColor.Parse("#FFD84A"), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 14f };
                canvas.DrawRoundRect(new SKRect(FrameLeft - 8f, top - 8f, FrameLeft + FrameW + 8f, top + FrameH + 8f), 44f, 44f, mark);
            }

            DrawName(canvas, BoxName(box), FrameLeft + FrameW / 2f, top + NameCentreY);

            for (var slot = 0; slot < Columns * Rows; slot++)
            {
                if (!_cells.TryGetValue((box, slot), out var entry)) continue;
                if (_carried is not null && _carried.Id == entry.Id) continue;
                var cell = CellRect(box, slot);
                var egg = _eggs.Contains(entry.Id);
                var icon = egg ? null : ThumbFor(_big, entry, ref budget);
                var hit = _matches is null || _matches.Contains(entry.Id);
                if (egg) DrawEgg(canvas, new SKRect(cell.Left - 3f, cell.Top - 3f, cell.Left - 3f + IconSize, cell.Top - 3f + IconSize), !hit);
                if (icon is not null)
                {
                    var iconRect = new SKRect(cell.Left - 3f, cell.Top - 3f, cell.Left - 3f + IconSize, cell.Top - 3f + IconSize);
                    if (hit) canvas.DrawImage(icon, iconRect, Smooth);
                    else canvas.DrawImage(icon, iconRect, Smooth, BlackPaint);
                }
                if (hit && entry.Info.HeldItem is > 0 && ItemIcon(entry.Info.HeldItem.Value) is { } itemPicture)
                {
                    var ir = new SKRect(cell.Right - 62f, cell.Bottom - 62f, cell.Right, cell.Bottom);
                    canvas.DrawImage(itemPicture, ir, Smooth);
                }
                else if (hit && entry.Info.HeldItem is > 0)
                    badges.Add(new SKRect(cell.Left * k, (cell.Top - _scroll) * k, cell.Right * k, (cell.Bottom - _scroll) * k));
            }
        }

        if (_saveMode) DrawParty(canvas, ref budget);

        // Where the carried Pokémon would land.
        if (_carried is not null && _hover is { } over && over.Box >= 0 && over.Box < _boxCount)
        {
            using var frame = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 7f };
            using var glow = new SKPaint { Color = SKColor.Parse("#FF5437").WithAlpha(70), IsAntialias = true };
            var r = CellRect(over.Box, over.Slot);
            canvas.DrawRoundRect(r, 22f, 22f, glow);
            canvas.DrawRoundRect(r, 22f, 22f, frame);
        }

        // The box in hand: where it will land, and its name following the finger.
        if (_carriedBox >= 0 && _hoverBox >= 0)
        {
            using var line = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 12f };
            var t = BoxTop(_hoverBox);
            canvas.DrawRoundRect(new SKRect(FrameLeft - 6f, t - 6f, FrameLeft + FrameW + 6f, t + FrameH + 6f), 42f, 42f, line);
            using var dim = new SKPaint { Color = SKColors.Black.WithAlpha(60), IsAntialias = true };
            var o = BoxTop(_carriedBox);
            canvas.DrawRoundRect(new SKRect(FrameLeft, o, FrameLeft + FrameW, o + FrameH), 36f, 36f, dim);
        }

        canvas.Restore();

        foreach (var rect in badges) BoxGridRenderer.DrawHeldItemBadge(canvas, rect);

        if (_carried is not null)
        {
            var icon = _carriedImage;
            if (icon is not null)
            {
                var size = IconSize * k * 1.15f;
                var dest = new SKRect(_finger.X - size / 2f, _finger.Y - size * 0.62f, _finger.X + size / 2f, _finger.Y + size * 0.38f);
                using var shadow = new SKPaint { Color = SKColors.Black.WithAlpha(60), IsAntialias = true };
                canvas.DrawOval(new SKRect(dest.Left + size * 0.2f, dest.Bottom - size * 0.12f, dest.Right - size * 0.2f, dest.Bottom + size * 0.04f), shadow);
                canvas.DrawImage(icon, dest, Smooth);
            }
        }

        DrawScrollbar(canvas, e.Info);
        if (_carriedBox >= 0)
        {
            using var f = new SKFont(RotomFont.Face, 40f * k) { Edging = SKFontEdging.Antialias };
            using var pill = new SKPaint { Color = SKColor.Parse("#1B3A5C").WithAlpha(190), IsAntialias = true };
            using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
            var label = BoxStyles.NameOf(_carriedBox);
            var w = f.MeasureText(label) + 60f * k;
            canvas.DrawRoundRect(new SKRect(_finger.X - w / 2f, _finger.Y - 130f * k, _finger.X + w / 2f, _finger.Y - 50f * k), 40f * k, 40f * k, pill);
            canvas.DrawText(label, _finger.X, _finger.Y - 78f * k, SKTextAlign.Center, f, white);
        }

        if (budget <= 0) MainThread.BeginInvokeOnMainThread(InvalidateSurface);
    }

    private void DrawScrollbar(SKCanvas canvas, SKImageInfo info)
    {
        if (!_bar) return;
        var k = info.Width / DesignW;
        var frac = MaxScroll <= 0f ? 0f : Scroll / MaxScroll;
        var h = 150f * k;
        var top = 20f * k + frac * (info.Height - 40f * k - h);
        using var track = new SKPaint { Color = SKColors.White.WithAlpha(90), IsAntialias = true };
        using var thumb = new SKPaint { Color = SKColor.Parse("#FF5437"), IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(info.Width - 30f * k, 10f * k, info.Width - 12f * k, info.Height - 10f * k), 9f * k, 9f * k, track);
        canvas.DrawRoundRect(new SKRect(info.Width - 36f * k, top, info.Width - 6f * k, top + h), 15f * k, 15f * k, thumb);
    }

    // ── Held item pictures ───────────────────────────────────────────────────

    private readonly Dictionary<int, SKImage?> _items = [];
    private readonly HashSet<int> _itemLoading = [];

    private SKImage? ItemIcon(int id)
    {
        if (_items.TryGetValue(id, out var image)) return image;
        if (!_itemLoading.Add(id)) return null;
        var data = IPlatformApplication.Current?.Services.GetService<IGameDataService>();
        var name = data is not null && id < data.ItemNames.Count ? data.ItemNames[id] : "";
        _ = Task.Run(async () =>
        {
            SKImage? loaded = null;
            try
            {
                if (name.Length > 0 && await ItemArt.GetAsync(name) is { } path && File.Exists(path))
                {
                    using var bitmap = SKBitmap.Decode(path);
                    if (bitmap is not null) loaded = SKImage.FromBitmap(bitmap);
                }
            }
            catch (Exception error)
            {
                AppLog.Warn("boxes", $"Item picture failed: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _items[id] = loaded;
                if (loaded is not null) InvalidateSurface();
            });
        });
        return null;
    }

    // ── The overview of all the boxes ────────────────────────────────────────

    private SKImage? SmallBox(int model)
    {
        if (_smallBoxes.TryGetValue(model, out var image))
        {
            _smallOrder.Remove(model);
            _smallOrder.AddFirst(model);
            return image;
        }
        if (!_smallLoading.Add(model)) return null;
        _ = Task.Run(async () =>
        {
            SKImage? loaded = null;
            try
            {
                using var bitmap = await DecodeAsset($"{Folder}box_{model:000}.webp");
                if (bitmap is not null)
                {
                    var scale = ThumbW / FrameW;
                    var w = (int)MathF.Ceiling(bitmap.Width * scale);
                    var h = (int)MathF.Ceiling(bitmap.Height * scale);
                    using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
                    if (surface is not null)
                    {
                        surface.Canvas.Clear(SKColors.Transparent);
                        using var full = SKImage.FromBitmap(bitmap);
                        surface.Canvas.DrawImage(full, new SKRect(0f, 0f, w, h), Smooth);
                        loaded = surface.Snapshot();
                    }
                }
            }
            catch (Exception error)
            {
                AppLog.Warn("boxes", $"Box model {model} is missing: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _smallLoading.Remove(model);
                if (loaded is not null)
                {
                    _smallBoxes[model] = loaded;
                    _smallOrder.AddFirst(model);
                    while (_smallOrder.Count > 40 && _smallOrder.Last is { } last)
                    {
                        _smallOrder.RemoveLast();
                        if (_smallBoxes.Remove(last.Value, out var old)) old.Dispose();
                    }
                }
                InvalidateSurface();
            });
        });
        return null;
    }

    private static SKRect ThumbRect(int box)
    {
        var x = OvLeft + box % 3 * OvStep;
        var y = OvTop + box / 3 * OvPitch;
        return new SKRect(x, y, x + ThumbW, y + ThumbH);
    }

    private void DrawOverview(SKCanvas canvas, float k, float viewH)
    {
        canvas.Save();
        canvas.Scale(k);
        canvas.Translate(0f, -_ovScroll);
        var scale = ThumbW / FrameW;
        var firstRow = Math.Max(0, (int)MathF.Floor((_ovScroll - OvTop) / OvPitch));
        var lastRow = (int)MathF.Floor((_ovScroll + viewH - OvTop) / OvPitch);
        var budget = 24;
        using var font = new SKFont(RotomFont.Face, 28f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        using var shadow = new SKPaint { Color = SKColor.Parse("#1B3A5C").WithAlpha(150), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 6f, StrokeJoin = SKStrokeJoin.Round };
        using var text = new SKPaint { Color = SKColors.White, IsAntialias = true };
        for (var row = firstRow; row <= lastRow; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                var box = row * 3 + col;
                if (box >= ItemCount) break;
                var r = ThumbRect(box);
                var picture = SmallBox(_picker ? BoxStyles.Models[box] : BoxModel(box));
                if (picture is not null)
                    canvas.DrawImage(picture, new SKRect(r.Left - PngMargin * scale, r.Top - PngMargin * scale, r.Left - PngMargin * scale + picture.Width, r.Top - PngMargin * scale + picture.Height), Smooth);
                else
                {
                    using var soft = new SKPaint { Color = SKColors.White.WithAlpha(110), IsAntialias = true };
                    canvas.DrawRoundRect(r, 14f, 14f, soft);
                }
                if (!_picker && _matchBoxes.Contains(box))
                {
                    using var mark = new SKPaint { Color = SKColor.Parse("#FFD84A"), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 7f };
                    canvas.DrawRoundRect(SKRect.Inflate(r, 6f, 6f), 14f, 14f, mark);
                }
                for (var slot = 0; slot < Columns * Rows && !_picker; slot++)
                {
                    if (!_cells.TryGetValue((box, slot), out var entry)) continue;
                    var tinyEgg = _eggs.Contains(entry.Id);
                    var icon = tinyEgg ? null : ThumbFor(_tiny, entry, ref budget);
                    if (icon is null && !tinyEgg) continue;
                    var x = r.Left + slot % Columns * CellW * scale;
                    var y = r.Top + (GridTop + slot / Columns * CellH) * scale;
                    var dest = new SKRect(x - 1f, y - 1f, x - 1f + IconSize * scale, y - 1f + IconSize * scale);
                    if (tinyEgg)
                    {
                        DrawEgg(canvas, dest, _matches is not null && !_matches.Contains(entry.Id));
                        continue;
                    }
                    if (_matches is null || _matches.Contains(entry.Id)) canvas.DrawImage(icon!, dest, Smooth);
                    else canvas.DrawImage(icon!, dest, Smooth, BlackPaint);
                }
                if (_picker) continue;
                var label = BoxName(box);
                canvas.DrawText(label, r.MidX, r.Bottom + 38f, SKTextAlign.Center, font, shadow);
                canvas.DrawText(label, r.MidX, r.Bottom + 38f, SKTextAlign.Center, font, text);
            }
        }
        canvas.Restore();

        // The cross that goes back to the boxes.
        canvas.Save();
        canvas.Scale(k);
        using var disc = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var cross = new SKPaint { Color = SKColor.Parse("#FF5437"), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 8f, StrokeCap = SKStrokeCap.Round };
        canvas.DrawCircle(990f, 180f, 42f, disc);
        canvas.DrawLine(974f, 164f, 1006f, 196f, cross);
        canvas.DrawLine(1006f, 164f, 974f, 196f, cross);
        canvas.Restore();

        DrawScrollbar(canvas, new SKImageInfo((int)(DesignW * k), (int)(viewH * k)));
        if (budget <= 0) MainThread.BeginInvokeOnMainThread(InvalidateSurface);
    }

    private int ThumbAt(SKPoint pixel)
    {
        var k = K;
        var x = pixel.X / k;
        var y = pixel.Y / k + _ovScroll;
        for (var box = Math.Max(0, (int)MathF.Floor((y - OvTop) / OvPitch) * 3); box < Math.Min(ItemCount, ((int)MathF.Floor((y - OvTop) / OvPitch) + 1) * 3); box++)
            if (ThumbRect(box).Contains(x, y)) return box;
        return -1;
    }

    private bool OnCross(SKPoint pixel)
    {
        var k = K;
        var dx = pixel.X / k - 990f;
        var dy = pixel.Y / k - 180f;
        return dx * dx + dy * dy < 70f * 70f;
    }

    // ── Touch ────────────────────────────────────────────────────────────────

    private void DrawParty(SKCanvas canvas, ref int budget)
    {
        const float top = 142f;
        using var soft = new SKPaint { Color = SKColors.White.WithAlpha(110), IsAntialias = true };
        canvas.DrawRoundRect(new SKRect(FrameLeft, top, FrameLeft + FrameW, top + PartyBlock - 40f), 36f, 36f, soft);
        DrawName(canvas, "Équipe", FrameLeft + FrameW / 2f, top + 46f);
        for (var slot = 0; slot < 6; slot++)
        {
            if (!_cells.TryGetValue((-1, slot), out var entry)) continue;
            var x = FrameLeft + slot * CellW;
            var partyRect = new SKRect(x - 3f, top + 87f, x - 3f + IconSize, top + 87f + IconSize);
            var partyHit = _matches is null || _matches.Contains(entry.Id);
            if (_eggs.Contains(entry.Id))
            {
                DrawEgg(canvas, partyRect, !partyHit);
                continue;
            }
            var icon = ThumbFor(_big, entry, ref budget);
            if (icon is null) continue;
            if (partyHit) canvas.DrawImage(icon, partyRect, Smooth);
            else canvas.DrawImage(icon, partyRect, Smooth, BlackPaint);
        }
    }

    private (int Box, int Slot)? CellAt(SKPoint pixel, bool nearest = false)
    {
        var k = K;
        var x = pixel.X / k;
        var y = pixel.Y / k + _scroll;
        if (_saveMode && y < FirstTop - 20f)
        {
            var partyCol = (int)MathF.Floor((x - FrameLeft) / CellW);
            return y is > 229f and < 400f && partyCol is >= 0 and < 6 ? (-1, partyCol) : null;
        }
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
        if (_saveMode && y < FirstTop - 20f)
            return x is > 300f and < 780f && y is > 150f and < 225f ? PartyName : -1;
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
                _bar = false;
                if (_overview)
                {
                    _edgePress = e.Location.X / K > 1010f;
                    _pressCell = null;
                    _pressName = -1;
                    _pressCorner = -1;
                    _pressThumb = OnCross(e.Location) ? -2 : ThumbAt(e.Location);
                    break;
                }
                _edgePress = e.Location.X / K > 1010f;
                _pressCell = CellAt(e.Location);
                _pressName = NameAt(e.Location);
                _pressCorner = CornerAt(e.Location);
                if (!_saveMode && ((_pressCell is { } pc && _cells.ContainsKey(pc)) || _pressName >= 0 || _pressCorner >= 0)) StartHold();
                break;

            case SKTouchAction.Moved:
            {
                if (!_down) break;
                var dx = (e.Location.X - _press.X) / dp;
                var dy = (e.Location.Y - _press.Y) / dp;
                var previous = _finger;
                _finger = e.Location;

                if (Carrying)
                {
                    UpdateHover(e.Location);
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
                    else if (_edgePress) _bar = true;
                    else _scrolling = true;
                }

                if (_bar)
                {
                    var frac = Math.Clamp((e.Location.Y - 20f * dp) / Math.Max(1f, CanvasSize.Height - 40f * dp), 0f, 1f);
                    Scroll = frac * MaxScroll;
                    InvalidateSurface();
                }
                else if (_dragging) DragMoved?.Invoke(dx);
                else if (_scrolling)
                {
                    Scroll = Math.Clamp(Scroll - (e.Location.Y - previous.Y) / K, 0f, MaxScroll);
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

        if (_bar)
        {
            _bar = false;
            InvalidateSurface();
            return;
        }

        if (_carriedBox >= 0)
        {
            DropBox(cancelled ? -1 : _hoverBox);
            return;
        }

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

        if (_overview)
        {
            if (!cancelled && !_moved)
            {
                if (_pressThumb == -2) HideOverview();
                else if (_pressThumb >= 0 && _picker)
                {
                    BoxStyles.SetModel(_pickBox, BoxStyles.Models[_pressThumb]);
                    GoToBox(_pickBox);
                }
                else if (_pressThumb >= 0) GoToBox(_pressThumb);
            }
            return;
        }

        if (_saveMode)
        {
            if (!cancelled && !_moved)
            {
                if (_pressCell is { } tapped && _cells.TryGetValue(tapped, out var shown)) SaveCellTapped?.Invoke(tapped.Box, tapped.Slot, shown);
                else if (_pressName >= 0) SaveBoxTapped?.Invoke(_pressName == PartyName ? -1 : _pressName);
            }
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
            _carriedImage = _big.Map.TryGetValue(entry.Id, out var held) ? held.Image : null;
            _carriedFrom = cell;
            _hover = cell;
            Buzz(HapticFeedbackType.LongPress);
            StartTimer();
            InvalidateSurface();
        }
        else if (_pressCorner >= 0)
        {
            _holdFired = true;
            _carriedBox = _pressCorner;
            _hoverBox = _pressCorner;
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
        _carriedImage = null;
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

    private void UpdateHover(SKPoint pixel)
    {
        if (_carriedBox >= 0)
        {
            var y = pixel.Y / K + _scroll;
            _hoverBox = Math.Clamp((int)MathF.Floor((y - FirstTop + 60f) / Pitch), 0, _boxCount - 1);
        }
        else _hover = CellAt(pixel, nearest: true);
    }

    /// <summary>The box whose top-left or top-right corner is under the finger (long press there moves the box), or -1.</summary>
    private int CornerAt(SKPoint pixel)
    {
        var k = K;
        var x = pixel.X / k;
        var y = pixel.Y / k + _scroll;
        var box = (int)MathF.Floor((y - FirstTop) / Pitch);
        if (box < 0 || box >= _boxCount) return -1;
        var fx = x - FrameLeft;
        var fy = y - BoxTop(box);
        return fy is >= 0f and < 100f && (fx < 200f || fx > 840f) ? box : -1;
    }

    private void DropBox(int target)
    {
        var from = _carriedBox;
        _carriedBox = -1;
        _hoverBox = -1;
        if (from >= 0 && target >= 0 && target != from)
        {
            try
            {
                var remap = BankBoxRemap.Move(_boxCount, from, target);
                BoxStyles.Apply(remap, _boxCount);
                _bank.RemapBoxes(remap);
                ReloadCells();
                Buzz(HapticFeedbackType.Click);
            }
            catch (Exception error)
            {
                AppLog.Warn("boxes", $"Could not move the box: {error.Message}");
            }
        }
        InvalidateSurface();
    }

    private async Task DeleteBoxAsync(Page page, int box)
    {
        if (_boxCount <= 1)
        {
            await page.DisplayAlertAsync("Boîte", "La banque garde toujours au moins une boîte.", "OK");
            return;
        }
        var ids = _cells.Where(p => p.Key.Box == box).Select(p => p.Value.Id).ToList();
        if (ids.Count == 0)
        {
            if (!await page.DisplayAlertAsync("Supprimer la boîte", $"Supprimer « {BoxStyles.NameOf(box)} » ?", "Supprimer", "Annuler")) return;
        }
        else
        {
            if (!await page.DisplayAlertAsync("Supprimer la boîte", $"« {BoxStyles.NameOf(box)} » contient {ids.Count} Pokémon. Voulez-vous vraiment la supprimer avec ses Pokémon ?", "Oui", "Non")) return;
            if (!await page.DisplayAlertAsync("Dernière confirmation", $"Les {ids.Count} Pokémon seront supprimés définitivement. Confirmer ?", "Tout supprimer", "Annuler")) return;
        }
        try
        {
            if (ids.Count > 0) _bank.RemoveMany(ids);
            var remap = BankBoxRemap.Remove(_boxCount, box);
            BoxStyles.Apply(remap, _boxCount);
            _bank.RemapBoxes(remap);
            ReloadCells();
            _scroll = Math.Clamp(_scroll, 0f, MaxScroll);
        }
        catch (Exception error)
        {
            AppLog.Warn("boxes", $"Could not delete the box: {error.Message}");
            await page.DisplayAlertAsync("Boîte", "La suppression a échoué.", "OK");
        }
    }

    private async Task EditBoxAsync(int box)
    {
        try
        {
            var page = Window?.Page;
            if (page is null) return;
            const string rename = "Renommer", background = "Choisir le fond", delete = "Supprimer la boîte";
            var choice = await page.DisplayActionSheetAsync(BoxStyles.NameOf(box), "Annuler", null, rename, background, delete);
            switch (choice)
            {
                case rename:
                    var name = await page.DisplayPromptAsync("Nom de la boîte", "Entre le nouveau nom :", "OK", "Annuler", null, 24, null, BoxStyles.NameOf(box));
                    if (name is not null) BoxStyles.SetName(box, name);
                    break;
                case background: ShowModelPicker(box); break;
                case delete: await DeleteBoxAsync(page, box); break;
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

        if (Carrying)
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
                UpdateHover(_finger);
                InvalidateSurface();
            }
            return;
        }

        if (_down && _scrolling) return;

        var next = Scroll + _velocity * dt;
        var clamped = Math.Clamp(next, 0f, MaxScroll);
        if (clamped != next) _velocity = 0f;
        Scroll = clamped;
        _velocity *= MathF.Exp(-dt / 320f);
        if (Math.Abs(_velocity) < 0.02f)
        {
            _velocity = 0f;
            _timer?.Stop();
        }
        InvalidateSurface();
    }
}
