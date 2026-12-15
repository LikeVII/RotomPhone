using System.Globalization;
using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

public enum DexSort { Number, Name, Total, Hp, Attack, Defense, SpAttack, SpDefense, Speed, Height, Weight }

/// <summary>What the Pokédex grid shows: the search, the generation and type filters and the sort.</summary>
public sealed class DexQuery
{
    public string Name { get; set; } = "";
    public bool? Registered { get; set; }
    public bool ShowForms { get; set; }
    public int? Type1 { get; set; }
    public int? Type2 { get; set; }
    public int? Ability { get; set; }
    public int? Color { get; set; }
    public int? Shape { get; set; }
    public string? FormKind { get; set; }
    public HashSet<int> Generations { get; } = [];
    public HashSet<int> Types { get; } = [];
    public DexSort Sort { get; set; } = DexSort.Number;
    public bool Descending { get; set; }

    public int Filters => (Name.Length > 0 ? 1 : 0) + (Registered is null ? 0 : 1) + (Type1 is null ? 0 : 1) + (Type2 is null ? 0 : 1)
        + (Ability is null ? 0 : 1) + (Color is null ? 0 : 1) + (Shape is null ? 0 : 1) + (FormKind is null ? 0 : 1) + (Generations.Count > 0 ? 1 : 0) + (Types.Count > 0 ? 1 : 0);

    /// <summary>The cards to show: one per species, plus one per Mega/Gigamax/regional form when asked, each with its own types, stats and size.</summary>
    public List<DexCard> Apply(IReadOnlyList<DexLine> all, HashSet<int> registered)
    {
        var table = DexTable.Current;
        IEnumerable<DexLine> found = all;
        var name = Name.Trim();
        if (name.Length > 0)
            found = found.Where(e => TextFold.Has(e.NameFr, name) || TextFold.Has(e.NameEn, name));
        if (Registered is { } wanted) found = found.Where(e => registered.Contains(e.Number) == wanted);
        if (Ability is { } ability) found = found.Where(e => e.Abilities.Contains(ability));
        if (table is not null)
        {
            if (Color is { } color) found = found.Where(e => table.Color.GetValueOrDefault(e.Number) == color);
            if (Shape is { } shape) found = found.Where(e => table.Shape.GetValueOrDefault(e.Number) == shape);
        }
        if (Generations.Count > 0) found = found.Where(e => Generations.Contains(e.Generation));

        var cards = new List<DexCard>();
        var lineIndex = 0;
        foreach (var line in found)
        {
            var baseSize = table?.Height.GetValueOrDefault(line.Number) ?? 0;
            var baseWeight = table?.Weight.GetValueOrDefault(line.Number) ?? 0;
            var any = false;
            var mine = new List<DexCard>();
            if (FormKind is null) mine.Add(new DexCard(line, lineIndex, line.Number, "", line.NameFr, line.Type1, line.Type2, line.Stats, baseSize, baseWeight));
            if ((ShowForms || FormKind is not null) && table is not null && table.Forms.TryGetValue(line.Number, out var forms))
            {
                var speciesSlug = table.SpeciesSlug.GetValueOrDefault(line.Number, "");
                foreach (var (id, slug) in forms.OrderBy(f => f.Id))
                {
                    if (FormKind is { } wantedKind && KindOf(slug) != wantedKind) continue;
                    var types = table.PokemonTypes.TryGetValue(id, out var tt) ? tt : (line.Type1, line.Type2);
                    var stats = table.PokemonStats.TryGetValue(id, out var ss) ? ss : line.Stats;
                    var size = table.PokemonSize.TryGetValue(id, out var sz) ? sz : (baseSize, baseWeight);
                    mine.Add(new DexCard(line, lineIndex, id, slug, FormName(line.NameFr, slug, speciesSlug), types.Item1, types.Item2, stats, size.Item1, size.Item2));
                }
            }
            foreach (var card in mine)
            {
                if (Type1 is { } t1 && card.Type1 != t1 - 1) continue;
                if (Type2 is { } t2 && (card.Type2 != t2 - 1 || card.Type1 == card.Type2)) continue;
                if (Types.Count > 0 && !Types.Contains(card.Type1 + 1) && !Types.Contains(card.Type2 + 1)) continue;
                cards.Add(card);
                any = true;
            }
            if (any) lineIndex++;
        }

        Func<DexCard, double> key = Sort switch
        {
            DexSort.Total => c => c.Stats.Sum(),
            DexSort.Hp => c => c.Stats[0],
            DexSort.Attack => c => c.Stats[1],
            DexSort.Defense => c => c.Stats[2],
            DexSort.SpAttack => c => c.Stats[3],
            DexSort.SpDefense => c => c.Stats[4],
            DexSort.Speed => c => c.Stats[5],
            DexSort.Height => c => c.Height,
            DexSort.Weight => c => c.Weight,
            _ => c => c.Line.Number,
        };
        IOrderedEnumerable<DexCard> ordered = Sort == DexSort.Name
            ? (Descending ? cards.OrderByDescending(c => c.Line.NameFr, StringComparer.CurrentCultureIgnoreCase) : cards.OrderBy(c => c.Line.NameFr, StringComparer.CurrentCultureIgnoreCase))
            : (Descending ? cards.OrderByDescending(key) : cards.OrderBy(key));
        var result = ordered.ThenBy(c => c.Line.Number).ThenBy(c => c.PokemonId == c.Line.Number ? 0 : 1).ThenBy(c => c.PokemonId).ToList();
        // The page of a Pokémon moves between the species in this order: number them again.
        var lines = new List<DexLine>();
        var indices = new Dictionary<int, int>();
        for (var i = 0; i < result.Count; i++)
        {
            var species = result[i].Line.Number;
            if (!indices.TryGetValue(species, out var at)) { at = lines.Count; indices[species] = at; lines.Add(result[i].Line); }
            result[i] = result[i] with { LineIndex = at };
        }
        return result;
    }

    private static string KindOf(string slug) =>
        slug.Contains("-mega") || slug.EndsWith("-primal", StringComparison.Ordinal) ? "mega"
        : slug.Contains("-gmax") ? "gmax"
        : "regional";

    public static string FormName(string name, string slug, string speciesSlug)
    {
        var suffix = slug.StartsWith(speciesSlug, StringComparison.Ordinal) ? slug[speciesSlug.Length..].Trim('-') : slug;
        return suffix switch
        {
            "mega" => "Méga-" + name,
            "mega-x" => "Méga-" + name + " X",
            "mega-y" => "Méga-" + name + " Y",
            "primal" => "Primo-" + name,
            "gmax" => name + " Gigamax",
            "alola" => name + " d'Alola",
            "galar" => name + " de Galar",
            "hisui" => name + " de Hisui",
            "paldea" => name + " de Paldea",
            _ => name,
        };
    }
}

/// <summary>One card of the grid: a species or one of its forms.</summary>
public sealed record DexCard(DexLine Line, int LineIndex, int PokemonId, string Slug, string Name, int Type1, int Type2, int[] Stats, double Height, double Weight);

/// <summary>
/// The Pokédex screen: every Pokémon of the national Pokédex as a card (artwork, number, name and a Poké Ball when it is in the collection),
/// four per row, on a still background. Scrolls freely with a fling and a scrollbar on the right edge. The artwork is downloaded the first time
/// it is shown. Drawn in design units of the 1080-wide frame.
/// </summary>
public sealed class PokedexView : SKCanvasView
{
    private const float DesignW = 1080f, CaseW = 245f, CaseH = 327f, ColStep = 260f, RowStep = 346f, Left = 28f, Top = 149f, BottomRoom = 460f;
    private const int Columns = 4, ArtLimit = 110;
    private const string Folder = "rotomphone/pokedex/";

    public static readonly string[] AssetNames =
    [
        Folder + "pokedex_card.png", "rotomphone/balls/ball_poke.png", "rotomphone/shell/menu_pokedex_rechercher.png",
        "rotomphone/shell/menu_pokedex_trier.png", "rotomphone/shell/menu_pokedex_autres.png", "rotomphone/shell/menu_pokedex_par_jeu.png",
    ];

    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.None);

    private readonly IBankService _bank;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly DexQuery _query;
    private List<DexLine> _list = [];
    private List<DexCard> _cards = [];
    private HashSet<int> _registered = [];

    private readonly Dictionary<int, SKImage> _art = [];
    private readonly Dictionary<int, SKImage> _dark = [];
    private readonly LinkedList<int> _artOrder = new();
    private readonly HashSet<int> _artLoading = [];
    private SKImage? _background;
    private bool _backgroundRequested;

    // The ShinyDex is this same screen: another card and background, the HOME models, black until the shiny is caught.
    private string _cardName = Folder + "pokedex_card.png";
    private string _backgroundName = Folder + "pokedex_grid_background.webp";
    private ISpriteService? _home;
    private Func<int, bool>? _ownedOverride;
    private readonly Dictionary<int, int> _homeAttempts = [];

    private float _scroll;
    private float _velocity;
    private long _lastTick;
    private IDispatcherTimer? _timer;
    private SKPoint _press, _finger;
    private bool _down, _moved, _scrolling, _dragging, _edgePress, _bar;
    private int _pressIndex = -1;
    private readonly List<(long T, float Y)> _samples = [];

    public PokedexView(IBankService bank, DexQuery? query = null)
    {
        _bank = bank;
        _query = query ?? new DexQuery();
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
        DexTable.Loaded += () => Rebuild();
        _ = DexTable.LoadAsync();
        Rebuild();
    }

    public DexQuery Query => _query;

    /// <summary>Turns this screen into the ShinyDex: the blue card, the shiny background, HOME models, black when not caught.</summary>
    public void UseShinyLook(ISpriteService sprites, Func<int, bool> owned, string card, string background)
    {
        _home = sprites;
        _ownedOverride = owned;
        _cardName = card;
        _backgroundName = background;
        _background = null;
        _backgroundRequested = false;
        _ = RotomAssets.WarmAsync([card]).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
        InvalidateSurface();
    }

    /// <summary>A card was tapped (the Pokémon page opens from here).</summary>
    public Action<IReadOnlyList<DexLine>, int, string>? OpenEntry { get; set; }

    /// <summary>When set, a tap on a card hands the card to this instead of opening its page (the team builder picks a Pokémon this way).</summary>
    public Action<DexCard>? PickCard { get; set; }

    public Action? DragBegan { get; set; }

    public Action<double>? DragMoved { get; set; }

    public Action<double>? DragEnded { get; set; }

    public int Count => _cards.Count;

    private float K => CanvasSize.Width > 0 ? CanvasSize.Width / DesignW : 1f;

    private float PixelsPerDp => Width > 0 ? (float)(CanvasSize.Width / Width) : 1f;

    private float ViewHeight => CanvasSize.Height / K;

    private float MaxScroll => Math.Max(0f, Top + (_cards.Count + Columns - 1) / Columns * RowStep + BottomRoom - ViewHeight);

    /// <summary>Reads the collection again (the cards of the Pokémon you own get their Poké Ball) and rebuilds the list.</summary>
    public void Refresh()
    {
        try
        {
            _registered = [.. _bank.GetAll().Select(e => e.Info.Species)];
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Could not read the collection: {error.Message}");
        }
        Rebuild();
    }

    /// <summary>Applies the query again (after a change of search, filter or sort).</summary>
    public void Rebuild()
    {
        var registered = _registered;
        if (_ownedOverride is { } ownedOf) registered = [.. DexCatalog.All.Where(e => ownedOf(e.Number)).Select(e => e.Number)];
        var cards = _query.Apply(DexCatalog.All, registered);
        var lines = new List<DexLine>();
        foreach (var card in cards)
            if (card.LineIndex == lines.Count) lines.Add(card.Line);
        _list = lines;
        _cards = cards;
        _scroll = Math.Clamp(_scroll, 0f, MaxScroll);
        InvalidateSurface();
    }

    public void Pause()
    {
        _timer?.Stop();
        _velocity = 0f;
    }

    // ── Pictures ─────────────────────────────────────────────────────────────

    private SKImage? Artwork(int species)
    {
        if (_art.TryGetValue(species, out var image))
        {
            _artOrder.Remove(species);
            _artOrder.AddFirst(species);
            return image;
        }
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
                    _art[species] = loaded;
                    _artOrder.AddFirst(species);
                    while (_artOrder.Count > ArtLimit && _artOrder.Last is { } last)
                    {
                        _artOrder.RemoveLast();
                        if (_art.Remove(last.Value, out var old)) old.Dispose();
                    }
                    InvalidateSurface();
                }
            });
        });
        return null;
    }

    /// <summary>The HOME model of a species, fitted in a square; null while it is fetched and prepared off the UI thread.</summary>
    private bool _repaintQueued;

    /// <summary>Models arrive one by one: repaint at most a dozen times a second instead of once per model.</summary>
    private void RequestRepaint()
    {
        if (_repaintQueued) return;
        _repaintQueued = true;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(90), () =>
        {
            _repaintQueued = false;
            InvalidateSurface();
        });
    }

    private SKImage? HomeModel(int species)
    {
        if (_home is not { } sprites) return null;
        if (_art.TryGetValue(species, out var known))
        {
            _artOrder.Remove(species);
            _artOrder.AddFirst(species);
            return known;
        }
        if (_homeAttempts.GetValueOrDefault(species) >= 4) return null;
        if (!_artLoading.Add(species)) return null;
        var look = new SpriteLook(species, 0, true);
        var attempts = _homeAttempts.GetValueOrDefault(species) + 1;
        _homeAttempts[species] = attempts;

        void Prepare()
        {
            SKImage? fitted = null;
            SKImage? silhouette = null;
            try
            {
                var bitmap = sprites.GetHome(look);
                if (bitmap is null && sprites.HomeUnavailable(look)) bitmap = sprites.GetSprite(look);
                if (bitmap is not null)
                {
                    fitted = Fit(bitmap);
                    if (fitted is not null) silhouette = Silhouette(fitted);
                }
            }
            catch (Exception error)
            {
                AppLog.Warn("dex", $"Model {species} failed: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _artLoading.Remove(species);
                if (fitted is not null)
                {
                    _art[species] = fitted;
                    if (silhouette is not null) _dark[species] = silhouette;
                    _artOrder.AddFirst(species);
                    while (_artOrder.Count > ArtLimit && _artOrder.Last is { } last)
                    {
                        _artOrder.RemoveLast();
                        if (_art.Remove(last.Value, out var old)) old.Dispose();
                        if (_dark.Remove(last.Value, out var oldDark)) oldDark.Dispose();
                    }
                    RequestRepaint();
                }
                else if (attempts < 4) RequestRepaint();
            });
        }

        // Nothing is read or decoded on the UI thread: it only learns afterwards whether the model is ready or must be fetched.
        _ = Task.Run(() =>
        {
            var ready = sprites.GetHome(look) is not null || sprites.HomeUnavailable(look) && sprites.GetSprite(look) is not null;
            if (ready) { Prepare(); return; }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (sprites.HomeUnavailable(look)) sprites.Warm(look, () => _ = Task.Run(Prepare));
                else sprites.WarmHome(look, () => _ = Task.Run(Prepare));
            });
        });
        return null;
    }

    /// <summary>The model in flat dark blue, made once so unowned species cost nothing to draw.</summary>
    private static SKImage? Silhouette(SKImage model)
    {
        using var surface = SKSurface.Create(new SKImageInfo(model.Width, model.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null) return null;
        surface.Canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(10, 12, 24), SKBlendMode.SrcIn) };
        surface.Canvas.DrawImage(model, 0, 0, paint);
        return surface.Snapshot();
    }

    private static SKImage? Fit(SKBitmap bitmap)
    {
        const int s = 256;
        using var surface = SKSurface.Create(new SKImageInfo(s, s, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null) return null;
        surface.Canvas.Clear(SKColors.Transparent);
        var scale = Math.Min((float)s / bitmap.Width, (float)s / bitmap.Height);
        var w = bitmap.Width * scale;
        var h = bitmap.Height * scale;
        using var full = SKImage.FromBitmap(bitmap);
        surface.Canvas.DrawImage(full, new SKRect((s - w) / 2f, (s - h) / 2f, (s + w) / 2f, (s + h) / 2f), Smooth);
        return surface.Snapshot();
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
                await using var stream = await FileSystem.OpenAppPackageFileAsync(_backgroundName);
                using var memory = new MemoryStream();
                await stream.CopyToAsync(memory);
                using var bitmap = SKBitmap.Decode(memory.ToArray());
                if (bitmap is not null) loaded = SKImage.FromBitmap(bitmap);
            }
            catch (Exception error)
            {
                AppLog.Warn("dex", $"Background missing: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _background = loaded;
                InvalidateSurface();
            });
        });
        return null;
    }

    // ── Painting ─────────────────────────────────────────────────────────────

    private static SKRect CardRect(int index)
    {
        var x = Left + index % Columns * ColStep;
        var y = Top + index / Columns * RowStep;
        return new SKRect(x, y, x + CaseW, y + CaseH);
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColor.Parse(_home is null ? "#E5435F" : "#26397f"));
        var k = e.Info.Width / DesignW;
        var viewH = e.Info.Height / k;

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

        var card = RotomAssets.Get(_cardName);
        var ball = RotomAssets.Get("rotomphone/balls/ball_poke.png");
        using var font = new SKFont(RotomFont.Face, 22f) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var ring = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f };
        using var shade = new SKPaint { Color = SKColor.Parse(_home is null ? "#7A1830" : "#141f55").WithAlpha(90), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5f };

        var firstRow = Math.Max(0, (int)MathF.Floor((_scroll - Top) / RowStep));
        var lastRow = (int)MathF.Floor((_scroll + viewH - Top) / RowStep);
        for (var index = firstRow * Columns; index < Math.Min(_cards.Count, (lastRow + 1) * Columns); index++)
        {
            var cardInfo = _cards[index];
            var entry = cardInfo.Line;
            var r = CardRect(index);
            if (card is not null) canvas.DrawImage(card, new SKRect(r.Left - 4f, r.Top - 4f, r.Left - 4f + 253f, r.Top - 4f + 335f), Smooth);

            var owned = _ownedOverride?.Invoke(entry.Number) ?? _registered.Contains(entry.Number);
            var picture = _home is null ? Artwork(cardInfo.PokemonId) : HomeModel(entry.Number);
            if (picture is { } art)
            {
                var artRect = new SKRect(r.Left + 16f, r.Top + 21f, r.Left + 230f, r.Top + 235f);
                if (_home is not null && !owned && _dark.TryGetValue(entry.Number, out var dark)) canvas.DrawImage(dark, artRect, Smooth);
                else canvas.DrawImage(art, artRect, Smooth);
            }

            var cx = r.Left + 62.5f;
            var cy = r.Top + 268.5f;
            if (owned && ball is not null) canvas.DrawImage(ball, new SKRect(cx - 12.5f, cy - 12.5f, cx + 12.5f, cy + 12.5f), Smooth);
            else if (!owned) canvas.DrawCircle(cx, cy, 10f, ring);

            font.Size = 22f;
            canvas.DrawText($"N° {entry.Number:0000}", r.Left + 82f, cy + 7f, SKTextAlign.Left, font, shade);
            canvas.DrawText($"N° {entry.Number:0000}", r.Left + 82f, cy + 7f, SKTextAlign.Left, font, white);
            font.Size = 26f;
            while (font.Size > 14f && font.MeasureText(cardInfo.Name) > 210f) font.Size -= 1f;
            canvas.DrawText(cardInfo.Name, r.MidX, r.Top + 306f, SKTextAlign.Center, font, shade);
            canvas.DrawText(cardInfo.Name, r.MidX, r.Top + 306f, SKTextAlign.Center, font, white);
        }

        canvas.Restore();

        if (_cards.Count == 0)
        {
            font.Size = 28f * k;
            canvas.DrawText("Aucun Pokémon", e.Info.Width / 2f, e.Info.Height * 0.35f, SKTextAlign.Center, font, white);
        }

        DrawScrollbar(canvas, e.Info);
    }

    private void DrawScrollbar(SKCanvas canvas, SKImageInfo info)
    {
        if (!_bar || MaxScroll <= 0f) return;
        var k = info.Width / DesignW;
        var track = info.Height - 360f * k;
        var h = 150f * k;
        var y = 140f * k + (track - h) * (_scroll / MaxScroll);
        using var thumb = new SKPaint { Color = SKColors.White.WithAlpha(230), IsAntialias = true };
        using var edge = new SKPaint { Color = SKColor.Parse(_home is null ? "#EA4A67" : "#4a63c8"), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f * k };
        var rect = new SKRect(info.Width - 26f * k, y, info.Width - 8f * k, y + h);
        canvas.DrawRoundRect(rect, 9f * k, 9f * k, thumb);
        canvas.DrawRoundRect(rect, 9f * k, 9f * k, edge);

        // The number of the Pokémon at the top of the screen follows the thumb.
        var first = Math.Clamp((int)((_scroll - Top + 200f) / RowStep) * Columns, 0, Math.Max(0, _cards.Count - 1));
        if (_cards.Count == 0) return;
        using var font = new SKFont(RotomFont.Face, 34f * k) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
        var label = $"N° {_cards[first].Line.Number:0000}";
        var w = font.MeasureText(label) + 40f * k;
        var box = new SKRect(info.Width - 26f * k - 14f * k - w, y + h / 2f - 34f * k, info.Width - 40f * k, y + h / 2f + 34f * k);
        using var back = new SKPaint { Color = SKColor.Parse(_home is null ? "#EA4A67" : "#4a63c8"), IsAntialias = true };
        canvas.DrawRoundRect(box, 30f * k, 30f * k, back);
        using var text = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawText(label, box.MidX, box.MidY + 11f * k, SKTextAlign.Center, font, text);
    }

    // ── Touch ────────────────────────────────────────────────────────────────

    private int CardAt(SKPoint pixel)
    {
        var x = pixel.X / K;
        var y = pixel.Y / K + _scroll;
        var col = (int)MathF.Floor((x - Left) / ColStep);
        var row = (int)MathF.Floor((y - Top) / RowStep);
        if (col < 0 || col >= Columns || row < 0) return -1;
        if (x - Left - col * ColStep > CaseW || y - Top - row * RowStep > CaseH) return -1;
        var index = row * Columns + col;
        return index < _cards.Count ? index : -1;
    }

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        var dp = PixelsPerDp;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _down = true;
                _moved = _scrolling = _dragging = _bar = false;
                _press = _finger = e.Location;
                _velocity = 0f;
                _samples.Clear();
                _samples.Add((_clock.ElapsedMilliseconds, e.Location.Y));
                _edgePress = e.Location.X / K > 1010f;
                _pressIndex = CardAt(e.Location);
                break;

            case SKTouchAction.Moved:
            {
                if (!_down) break;
                var dx = (e.Location.X - _press.X) / dp;
                var dy = (e.Location.Y - _press.Y) / dp;
                var previous = _finger;
                _finger = e.Location;
                if (!_moved && (Math.Abs(dx) > 10f || Math.Abs(dy) > 10f))
                {
                    _moved = true;
                    if (_edgePress && Math.Abs(dy) >= Math.Abs(dx)) _bar = true;
                    else if (Math.Abs(dx) > Math.Abs(dy))
                    {
                        _dragging = true;
                        DragBegan?.Invoke();
                    }
                    else _scrolling = true;
                }

                if (_dragging) DragMoved?.Invoke(dx);
                else if (_bar)
                {
                    var track = ViewHeight - 360f;
                    var fraction = Math.Clamp((e.Location.Y / K - 140f - 75f) / Math.Max(1f, track - 150f), 0f, 1f);
                    _scroll = fraction * MaxScroll;
                    InvalidateSurface();
                }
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
            case SKTouchAction.Cancelled:
            {
                if (!_down) break;
                _down = false;
                var cancelled = e.ActionType == SKTouchAction.Cancelled;
                if (_dragging)
                {
                    _dragging = false;
                    DragEnded?.Invoke(cancelled ? 0 : (e.Location.X - _press.X) / dp);
                }
                else if (_bar)
                {
                    _bar = false;
                    InvalidateSurface();
                }
                else if (_scrolling)
                {
                    _scrolling = false;
                    if (!cancelled) StartFling();
                }
                else if (!cancelled && !_moved && _pressIndex >= 0 && _pressIndex < _cards.Count)
                {
                    try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch (Exception) { /* no vibrator */ }
                    if (PickCard is { } pick) pick(_cards[_pressIndex]);
                    else OpenEntry?.Invoke(_list, _cards[_pressIndex].LineIndex, _cards[_pressIndex].Slug);
                }
                break;
            }
        }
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
        if (_down && (_scrolling || _bar)) return;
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
