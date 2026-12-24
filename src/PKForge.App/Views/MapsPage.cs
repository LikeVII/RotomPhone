using System.Text.Json;
using PKForge.App.Services;
using PKHeX.Core;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// "Cartes" and "Localisation" are the same screen: the map of a game, with its encounter zones. Coming from the Pokédex a Pokémon is
/// already chosen and its zones carry its picture; coming from the home button the zones carry a generic mark and a search button exists.
/// Map pictures, zones and encounters come from pokemaps.net (downloaded once, then kept on the phone).
/// </summary>
public sealed class MapsPage : ContentPage
{
    public MapsPage(ISpriteService sprites, int species = 0, string? version = null, bool fromDex = false)
    {
        NavigationPage.SetHasNavigationBar(this, false);
        SafeAreaEdges = SafeAreaEdges.None;
        BackgroundColor = Color.FromArgb("#1D3E5E");
        var view = new MapsView(sprites, species, version, fromDex)
        {
            Close = () => _ = Navigation.PopAsync(),
            Ask = (title, message) => DisplayPromptAsync(title, message, "OK", "Annuler"),
            Choose = (title, options) => DisplayActionSheetAsync(title, "Annuler", null, options),
            Tell = (title, message) => DisplayAlertAsync(title, message, "OK"),
        };
        Content = view;
    }
}

/// <summary>The Alola map: zones and encounters read from pokemaps.net's files, plus the tiles of the picture.</summary>
public sealed class MapData
{
    public const int Tile = 512, Cols = 16, Rows = 15;
    public const float Pxu = Tile; // one unit of the zone files = one tile (the polygons span 0.9-15.3 over 16 columns)
    public const float Width = Cols * Tile, Height = Rows * Tile;
    private const string Base = "https://pokemaps.net/assets";
    private static readonly string[] Files =
    [
        "gen7-alola.areas-BaBlkGV_.json", "gen7-alola.areaEncounters-BQxSB9eY.json", "gen7-alola.floorEncounters-DVflQRkv.json", "gen7-alola.ingameObjects-CdDvwqL6.json",
    ];
    private static readonly string[] Names = ["areas3.json", "encounters.json", "floor.json", "objects.json"];

    /// <summary>A zone of the map: a named area (a whole route...) or one patch of grass with its own encounter table.</summary>
    public sealed record Area(string Slug, string Label, string Name, List<SKPoint[]> Polygons, SKPoint Center, string Location, string? EncKey);
    /// <summary>Something placed on the map: a trainer, an item, a shop... Objects at the same spot are stacked in <c>Also</c>.</summary>
    public sealed record Obj(string Kind, float X, float Y, string Label, string[] Versions, string Item, string Class, List<(string Species, string Form, int Level)> Party,
        List<(string Item, int Price, string Currency)> Sells, string[] Services, string[] Pokemon, string[] Awards, List<Obj> Also);
    public sealed record Enc(int Species, int Form, string Slug, string Method, int Min, int Max, int? Rate, Dictionary<string, int> Rates, int Time, string[] Callers, string[] Conditions, string[] Versions);

    public string[] VersionNames { get; } = ["Soleil", "Lune", "Ultra-Soleil", "Ultra-Lune"];
    public static readonly string[] VersionKeys = ["sun", "moon", "ultra-sun", "ultra-moon"];
    public List<Area> Areas { get; } = [];
    public List<Obj> Objects { get; } = [];
    private readonly Dictionary<string, List<Enc>> _byLocation = [];
    private readonly Dictionary<string, List<Enc>> _floor = [];
    private readonly HashSet<string> _patchLocations = [];
    private readonly Dictionary<string, Area> _bySlug = [];

    public static string Dir => Path.Combine(FileSystem.AppDataDirectory, "maps", "alola");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private static MapData? _cached;

    private static readonly string[] WalkLike = ["Walk", "Wild Encounter", "SOS Encounter"];

    /// <summary>The encounters of a zone in one game, with the rate that applies to that game.</summary>
    public IEnumerable<Enc> For(string slug, int version)
    {
        if (!_bySlug.TryGetValue(slug, out var area)) return [];
        var key = VersionKeys[version];
        if (area.EncKey is not null)
        {
            // The grass patches come from the Ultra Moon game files (Ultra Sun is given the same tables).
            if (version < 2 || !_floor.TryGetValue(area.EncKey, out var rows)) return [];
            return rows.Where(e => e.Versions.Contains(key) || (version == 2 && e.Versions.Contains("ultra-moon")));
        }
        if (!_byLocation.TryGetValue(area.Location, out var list)) return [];
        var hasPatches = version >= 2 && _patchLocations.Contains(area.Location);
        return list.Where(e => e.Versions.Contains(key) && !(hasPatches && WalkLike.Contains(e.Method)))
            .Select(e => e with { Rate = e.Rates.TryGetValue(key, out var r) ? r : e.Rate });
    }

    private static string Slugify(string name) => name.ToLowerInvariant();

    public static async Task<MapData> LoadAsync()
    {
        if (_cached is not null) return _cached;
        Directory.CreateDirectory(Dir);
        var texts = new string[Files.Length];
        for (var i = 0; i < Files.Length; i++)
        {
            var path = Path.Combine(Dir, Names[i]);
            try
            {
                if (!File.Exists(path))
                {
                    var bytes = await Http.GetByteArrayAsync($"{Base}/{Files[i]}");
                    await File.WriteAllBytesAsync(path + ".part", bytes);
                    File.Move(path + ".part", path, true);
                }
                texts[i] = await File.ReadAllTextAsync(path);
            }
            catch when (i == 3) { texts[i] = ""; } // the objects are a bonus: the map works without them
        }

        var french = await FrenchNamesAsync();
        var data = new MapData();
        using (var doc = JsonDocument.Parse(texts[0]))
        {
            foreach (var a in doc.RootElement.EnumerateArray())
            {
                var type = a.TryGetProperty("type", out var t) ? t.GetString() : "";
                var encKey = a.TryGetProperty("encounterAreaSlug", out var ek) && ek.ValueKind == JsonValueKind.String ? ek.GetString() : null;
                // Zones that carry a table (a patch) or whole named areas; the generic "place" and "spot" shapes are left out.
                if (!(type == "AREA" || encKey is not null)) continue;
                if (!a.TryGetProperty("shape", out var shape) || !shape.TryGetProperty("polygons", out var polys)) continue;
                var list = new List<SKPoint[]>();
                foreach (var poly in polys.EnumerateArray())
                    list.Add([.. poly.EnumerateArray().Select(p => new SKPoint(p[0].GetSingle() * Pxu, p[1].GetSingle() * Pxu))]);
                if (list.Count == 0 || list[0].Length == 0) continue;
                var slug = a.GetProperty("slug").GetString() ?? "";
                var label = a.TryGetProperty("label", out var l) ? l.GetString() ?? slug : slug;
                var location = a.TryGetProperty("locationSlug", out var ls) && ls.ValueKind == JsonValueKind.String ? ls.GetString() ?? slug : slug.Split("--")[0];
                var name = french.GetValueOrDefault(location) ?? label;
                var pts = list[0];
                var area = new Area(slug, label, name, list, new SKPoint(pts.Average(p => p.X), pts.Average(p => p.Y)), location, encKey);
                data.Areas.Add(area);
                data._bySlug[slug] = area;
                if (encKey is not null) data._patchLocations.Add(location);
            }
        }
        using (var doc = JsonDocument.Parse(texts[1]))
        {
            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                var list = new List<Enc>();
                foreach (var e in entry.Value.EnumerateArray()) list.Add(ReadEnc(e));
                data._byLocation[entry.Name] = list;
            }
        }
        using (var doc = JsonDocument.Parse(texts[2]))
        {
            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                if (!data.Areas.Any(a => a.EncKey == entry.Name)) continue;
                var list = new List<Enc>();
                foreach (var e in entry.Value.EnumerateArray()) list.Add(ReadEnc(e));
                data._floor[entry.Name] = list;
            }
        }
        if (texts[3].Length > 0)
        {
            try
            {
                using var doc = JsonDocument.Parse(texts[3]);
                foreach (var o in doc.RootElement.GetProperty("objects").EnumerateArray()) data.Objects.Add(ReadObj(o));
            }
            catch { /* no objects */ }
        }
        return _cached = data;
    }

    private static Obj ReadObj(JsonElement e)
    {
        string Text(JsonElement x, string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        string[] Strings(JsonElement x, string name) => x.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Where(i => i.ValueKind == JsonValueKind.String).Select(i => i.GetString() ?? "")] : [];
        var party = new List<(string, string, int)>();
        var cls = "";
        if (e.TryGetProperty("trainer", out var tr))
        {
            cls = Text(tr, "trainerClass");
            if (tr.TryGetProperty("party", out var pa) && pa.ValueKind == JsonValueKind.Array)
                foreach (var m in pa.EnumerateArray()) party.Add((Text(m, "species"), Text(m, "form"), m.TryGetProperty("level", out var lv) && lv.ValueKind == JsonValueKind.Number ? lv.GetInt32() : 0));
        }
        var sells = new List<(string, int, string)>();
        var services = new List<string>();
        if (e.TryGetProperty("facility", out var fa))
        {
            services.AddRange(Strings(fa, "services"));
            if (fa.TryGetProperty("sells", out var se) && se.ValueKind == JsonValueKind.Array)
                foreach (var s in se.EnumerateArray()) sells.Add((Text(s, "itemSlug"), s.TryGetProperty("price", out var pr) && pr.ValueKind == JsonValueKind.Number ? pr.GetInt32() : 0, Text(s, "currency")));
        }
        var awards = new List<string>();
        if (e.TryGetProperty("itemAwards", out var aw) && aw.ValueKind == JsonValueKind.Array) foreach (var a in aw.EnumerateArray()) awards.Add(Text(a, "name"));
        var also = new List<Obj>();
        if (e.TryGetProperty("alsoHere", out var ah) && ah.ValueKind == JsonValueKind.Array) foreach (var a in ah.EnumerateArray()) also.Add(ReadObj(a));
        return new Obj(Text(e, "kind"), e.GetProperty("x").GetSingle() * Pxu, e.GetProperty("y").GetSingle() * Pxu, Text(e, "label"), Strings(e, "versions"), Text(e, "itemSlug"), cls, party,
            sells, [.. services], Strings(e, "pokemon"), [.. awards], also);
    }

    private static Enc ReadEnc(JsonElement e)
    {
        string[] Strings(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Select(x => x.GetString() ?? "")] : [];
        int? Number(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (int)Math.Round(v.GetDouble()) : null;
        var regional = e.TryGetProperty("regionalForm", out var rf) && rf.ValueKind == JsonValueKind.String && rf.GetString() == "alola";
        var method = e.TryGetProperty("obtainMethod", out var m) ? m.GetString() ?? "" : "";
        if (method == "Unknown") method = "Walk";
        var raw = Strings("conditionsRaw");
        var callers = raw.Where(c => c.StartsWith("SOS caller:", StringComparison.OrdinalIgnoreCase))
            .SelectMany(c => c["SOS caller:".Length..].Split(',')).Select(c => c.Trim().ToLowerInvariant()).Where(c => c.Length > 0).ToArray();
        var other = raw.Where(c => !c.StartsWith("SOS caller:", StringComparison.OrdinalIgnoreCase)).ToArray();
        var time = Strings("timeOfDay") is { Length: > 0 } t ? (t[0] == "day" ? 1 : t[0] == "night" ? 2 : 0) : 0;
        var rates = e.TryGetProperty("tableRates", out var tr) && tr.ValueKind == JsonValueKind.Object
            ? tr.EnumerateObject().Where(x => x.Value.ValueKind == JsonValueKind.Number).ToDictionary(x => x.Name, x => (int)Math.Round(x.Value.GetDouble())) : [];
        return new Enc(e.GetProperty("pokemonId").GetInt32(), regional ? 1 : 0, Slugify(e.TryGetProperty("pokemonSlug", out var ps) ? ps.GetString() ?? "" : ""),
            method, Number("levelMin") ?? 0, Number("levelMax") ?? 0, Number("rarity"), rates, time, callers, other, Strings("versions"));
    }

    // French names of the places, from the PokeAPI database already in the app.
    private static async Task<Dictionary<string, string>> FrenchNamesAsync()
    {
        var names = new Dictionary<string, string>();
        try
        {
            await using var stream = await FileSystem.OpenAppPackageFileAsync("encounters/alola.json");
            using var doc = await JsonDocument.ParseAsync(stream);
            foreach (var l in doc.RootElement.GetProperty("locations").EnumerateArray())
                names[l.GetProperty("id").GetString() ?? ""] = l.GetProperty("name").GetString() ?? "";
        }
        catch { /* English names stay */ }
        return names;
    }

    // ── Tiles ────────────────────────────────────────────────────────────────

    private static readonly Dictionary<(int, int, int), SKImage?> Loaded = [];
    private static readonly HashSet<(int, int, int)> Loading = [];
    public static int DownloadedTiles, TotalTiles;
    public static bool Downloading;
    public static RectF? Bounds;

    private static string Quality(int level) => level == 0 ? "small" : "large";
    private static string TilePath(int level, int r, int c, string ext) => Path.Combine(Dir, "tiles", Quality(level), $"{r:000}_{c:000}.{ext}");

    /// <summary>The tile picture if it is already in memory; otherwise null and it is read from disk in the background.</summary>
    public static SKImage? Tile_(int level, int r, int c, Action changed)
    {
        var key = (level, r, c);
        if (Loaded.TryGetValue(key, out var bitmap)) return bitmap;
        if (Loading.Add(key))
        {
            _ = Task.Run(() =>
            {
                SKImage? decoded = null;
                foreach (var ext in new[] { "webp", "png" })
                {
                    var path = TilePath(level, r, c, ext);
                    if (File.Exists(path)) { decoded = SKImage.FromEncodedData(path)?.ToRasterImage(); break; }
                }
                var exists = decoded is not null || File.Exists(TilePath(level, r, c, "none"));
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    Loading.Remove(key);
                    if (decoded is not null || exists)
                    {
                        if (level == 1 && Loaded.Count(k => k.Key.Item1 == 1) > 90) { foreach (var k in Loaded.Keys.Where(k => k.Item1 == 1).Take(30).ToList()) Loaded.Remove(k); }
                        Loaded[key] = decoded;
                        changed();
                    }
                });
            });
        }
        return null;
    }

    public static async Task DownloadTilesAsync(Action changed)
    {
        if (Downloading) return;
        Downloading = true;
        try
        {
            TotalTiles = Cols * Rows * 2;
            DownloadedTiles = 0;
            var gate = new SemaphoreSlim(8);
            foreach (var level in new[] { 0, 1 })
            {
                Directory.CreateDirectory(Path.Combine(Dir, "tiles", Quality(level)));
                var tasks = new List<Task>();
                for (var r = 0; r < Rows; r++)
                    for (var c = 0; c < Cols; c++)
                    {
                        var (lv, rr, cc) = (level, r, c);
                        tasks.Add(Task.Run(async () =>
                        {
                            await gate.WaitAsync();
                            try { await FetchTileAsync(lv, rr, cc); }
                            catch { /* offline: tried again next time */ }
                            finally
                            {
                                gate.Release();
                                if (Interlocked.Increment(ref DownloadedTiles) % 12 == 0) MainThread.BeginInvokeOnMainThread(() => { RefreshBounds(); changed(); });
                            }
                        }));
                    }
                await Task.WhenAll(tasks);
            }
        }
        finally
        {
            Downloading = false;
            MainThread.BeginInvokeOnMainThread(() => { RefreshBounds(); changed(); });
        }
    }

    private static async Task FetchTileAsync(int level, int r, int c)
    {
        if (new[] { "webp", "png", "none" }.Any(e => File.Exists(TilePath(level, r, c, e)))) return;
        var q = Quality(level);
        foreach (var ext in new[] { "webp", "png" })
        {
            using var response = await Http.GetAsync($"{Base}/maps/gen7-alola/tiles/{q}/gen7_alola_{q}_{r:000}_{c:000}.{ext}");
            if (!response.IsSuccessStatusCode) continue;
            var bytes = await response.Content.ReadAsByteArrayAsync();
            await File.WriteAllBytesAsync(TilePath(level, r, c, ext), bytes);
            return;
        }
        await File.WriteAllBytesAsync(TilePath(level, r, c, "none"), []);
    }

    /// <summary>The part of the world that has tiles: the camera never goes outside it.</summary>
    public static void RefreshBounds()
    {
        int minR = int.MaxValue, minC = int.MaxValue, maxR = -1, maxC = -1;
        var folder = Path.Combine(Dir, "tiles", "small");
        if (!Directory.Exists(folder)) return;
        foreach (var file in Directory.EnumerateFiles(folder))
        {
            var ext = Path.GetExtension(file);
            if (ext is not (".webp" or ".png")) continue;
            var parts = Path.GetFileNameWithoutExtension(file).Split('_');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var r) || !int.TryParse(parts[1], out var c)) continue;
            minR = Math.Min(minR, r); maxR = Math.Max(maxR, r); minC = Math.Min(minC, c); maxC = Math.Max(maxC, c);
        }
        if (maxR >= 0) Bounds = new RectF(minC * Tile, minR * Tile, (maxC - minC + 1) * Tile, (maxR - minR + 1) * Tile);
    }
}

public sealed class MapsView : SKCanvasView
{
    private static readonly GameStrings French = GameInfo.GetStrings("fr");
    private static readonly SKColor Ink = SKColor.Parse("#2B3A42");
    private static readonly SKColor Accent = SKColor.Parse("#E9496B");

    private sealed class Table { public string Slug = ""; public float X, Y = float.NaN, Scale = float.NaN; public int Offset; public SKRect Rect; }
    private sealed record Hotspot(SKRect Rect, Action Action, bool Map = false);
    private sealed record Line(int Species, int Form, int Min, int Max, int? Any, int? Day, int? Night, string Cond, List<(int Species, int Form)> Intr);
    private sealed record Group(string Method, int Min, int Max, bool HasTime, List<Line> Lines);

    private readonly ISpriteService _sprites;
    private readonly bool _fromDex;
    private MapData? _data;
    private string? _error;
    private int _version;
    private int _species;
    private float _camX, _camY, _zoom, _rotation;
    private bool _zoomedIn, _menu, _calibrate, _started, _straightening;
    private long _compassUntil;
    private float _dx, _dy;
    private readonly List<Table> _tables = [];
    private readonly List<Hotspot> _hot = [];
    private readonly Dictionary<long, SKPoint> _pointers = [];
    private readonly Dictionary<string, SKPath> _paths = [];
    private SKPoint _downAt;
    private long _downTime, _lastTap;
    private Table? _lastTapTable, _dragging;
    private bool _moved, _tableMove;
    private float _density = 1f;
    private int _layers = 1 | 2 | 4 | 8;
    private readonly Dictionary<string, List<MapData.Enc>> _rows = [];
    private readonly Dictionary<string, SKPoint[]> _spots = [];
    private const int LayerPokemon = 1, LayerTrainers = 2, LayerItems = 4, LayerPlaces = 8, LayerNpc = 16;

    public Action? Close { get; set; }
    public Func<string, string, Task<string?>>? Ask { get; set; }
    public Func<string, string[], Task<string?>>? Choose { get; set; }
    public Func<string, string, Task>? Tell { get; set; }

    public MapsView(ISpriteService sprites, int species, string? version, bool fromDex)
    {
        _sprites = sprites;
        _species = species;
        _fromDex = fromDex;
        _version = version switch { "moon" => 1, "ultra-sun" => 2, "ultra-moon" => 3, _ => 0 };
        try { _dx = Preferences.Default.Get("maps_dx", 0f); _dy = Preferences.Default.Get("maps_dy", 0f); _layers = Preferences.Default.Get("maps_layers", _layers); } catch { /* defaults */ }
        _ = RotomFont.WarmAsync().ContinueWith(_ => Redraw());
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
        _ = LoadAsync();
    }

    private void Redraw() => MainThread.BeginInvokeOnMainThread(InvalidateSurface);

    private async Task LoadAsync()
    {
        try
        {
            _data = await MapData.LoadAsync();
            MapData.RefreshBounds();
            _started = false;
            Redraw();
            _ = MapData.DownloadTilesAsync(Redraw);
        }
        catch (Exception ex)
        {
            _error = "Carte indisponible : il faut internet la première fois pour la télécharger.";
            if (Tell is { } tell) await tell("Carte", "Impossible de charger la carte (" + ex.Message + ").");
            Redraw();
        }
    }

    // ── Camera ───────────────────────────────────────────────────────────────

    private static RectF MapBounds => MapData.Bounds ?? new RectF(0, 0, MapData.Width, MapData.Height);

    // Half of the screen's footprint on the map (in map pixels) once the map is turned: the camera keeps it inside the map.
    private (float X, float Y) Reach(float w, float h)
    {
        var (sin, cos) = MathF.SinCos(_rotation * MathF.PI / 180f);
        return ((MathF.Abs(cos) * w + MathF.Abs(sin) * h) / 2f, (MathF.Abs(sin) * w + MathF.Abs(cos) * h) / 2f);
    }

    // The smallest zoom at which the map still fills the whole screen: nothing but map behind.
    private float Fit(float w, float h)
    {
        var b = MapBounds;
        var (rx, ry) = Reach(w, h);
        return Math.Max(rx * 2f / b.Width, ry * 2f / b.Height) * 1.002f;
    }

    private void ClampCamera(float w, float h)
    {
        var b = MapBounds;
        var (rx, ry) = Reach(w, h);
        var halfW = rx / _zoom;
        var halfH = ry / _zoom;
        _camX = halfW * 2f >= b.Width ? b.Left + b.Width / 2f : Math.Clamp(_camX, b.Left + halfW, b.Right - halfW);
        _camY = halfH * 2f >= b.Height ? b.Top + b.Height / 2f : Math.Clamp(_camY, b.Top + halfH, b.Bottom - halfH);
    }

    private SKPoint Project(float mx, float my, float w, float h)
    {
        var dx = (mx - _camX) * _zoom;
        var dy = (my - _camY) * _zoom;
        var (sin, cos) = MathF.SinCos(_rotation * MathF.PI / 180f);
        return new SKPoint(w / 2f + dx * cos - dy * sin, h / 2f + dx * sin + dy * cos);
    }

    private SKPoint ToWorld(float sx, float sy, float w, float h)
    {
        var (sin, cos) = MathF.SinCos(-_rotation * MathF.PI / 180f);
        var x = sx - w / 2f;
        var y = sy - h / 2f;
        return new SKPoint(_camX + (x * cos - y * sin) / _zoom, _camY + (x * sin + y * cos) / _zoom);
    }

    private SKPoint Unrotate(float sx, float sy)
    {
        var (sin, cos) = MathF.SinCos(-_rotation * MathF.PI / 180f);
        return new SKPoint(sx * cos - sy * sin, sx * sin + sy * cos);
    }

    private void CenterOn(MapData.Area area, float zoom)
    {
        _camX = area.Center.X + _dx;
        _camY = area.Center.Y + _dy;
        _zoom = Math.Max(zoom, Fit((float)CanvasSize.Width, (float)CanvasSize.Height));
        _zoomedIn = true;
        ClampCamera((float)CanvasSize.Width, (float)CanvasSize.Height);
    }

    // ── Data of the current game ─────────────────────────────────────────────

    private List<MapData.Area> Markers()
    {
        if (_data is null) return [];
        return [.. _data.Areas.Where(a =>
        {
            var rows = Rows(a.Slug);
            return _species == 0 ? rows.Count > 0 : rows.Any(r => r.Species == _species);
        })];
    }

    // The encounters of a zone in the current game, kept until the game changes.
    private List<MapData.Enc> Rows(string slug)
    {
        if (_rows.TryGetValue(slug, out var cached)) return cached;
        List<MapData.Enc> list = [];
        if (_data is not null) list.AddRange(_data.For(slug, _version));
        return _rows[slug] = list;
    }

    // Spots spread inside a zone (each one the farthest from the others), so several Pokémon can sit side by side in one patch.
    private SKPoint[] Spots(MapData.Area area)
    {
        if (_spots.TryGetValue(area.Slug, out var cached)) return cached;
        var path = PathOf(area);
        path.GetBounds(out var b);
        var candidates = new List<SKPoint>();
        const int n = 14;
        for (var iy = 0; iy < n; iy++)
            for (var ix = 0; ix < n; ix++)
            {
                var pt = new SKPoint(b.Left + (ix + 0.5f) * b.Width / n, b.Top + (iy + 0.5f) * b.Height / n);
                if (path.Contains(pt.X, pt.Y)) candidates.Add(pt);
            }
        var chosen = new List<SKPoint>();
        if (candidates.Count == 0) chosen.Add(new SKPoint(b.MidX, b.MidY));
        else
        {
            var centre = new SKPoint(b.MidX, b.MidY);
            chosen.Add(candidates.OrderBy(c => Dist(c, centre)).First());
            while (chosen.Count < 8 && chosen.Count < candidates.Count)
                chosen.Add(candidates.OrderByDescending(c => chosen.Min(k => Dist(c, k))).First());
        }
        return _spots[area.Slug] = [.. chosen];
    }

    private static string SpeciesName(int species) => species > 0 && species < French.specieslist.Length ? French.specieslist[species] : "?";

    private SKPath PathOf(MapData.Area area)
    {
        if (_paths.TryGetValue(area.Slug, out var cached)) return cached;
        var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        foreach (var poly in area.Polygons)
        {
            if (poly.Length == 0) continue;
            path.MoveTo(poly[0]);
            for (var i = 1; i < poly.Length; i++) path.LineTo(poly[i]);
            path.Close();
        }
        return _paths[area.Slug] = path;
    }

    // ── Drawing ──────────────────────────────────────────────────────────────

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColor.Parse("#2A5D9F"));
        var w = (float)e.Info.Width;
        var h = (float)e.Info.Height;
        _density = Width > 0 ? (float)(w / Width) : 3f;
        _hot.Clear();
        if (_data is null)
        {
            canvas.DrawText(_error ?? "Chargement de la carte…", w / 2f, h / 2f, SKTextAlign.Center, Font(18 * _density), Paint(SKColors.White, 0));
            return;
        }
        if (!_started)
        {
            _started = true;
            var b = MapBounds;
            _camX = b.Left + b.Width * 0.5f;
            _camY = b.Top + b.Height * 0.5f;
            _zoom = Fit(w, h) * 1.4f;
            if (_species > 0) { var first = Markers().OrderBy(a => a.Center.X).FirstOrDefault(); if (first is not null) { CenterOn(first, 0.7f); OpenTable(first.Slug); } }
        }
        _zoom = Math.Clamp(_zoom, Fit(w, h), Math.Max(Fit(w, h), 2.5f));
        ClampCamera(w, h);

        // Tiles.
        canvas.Save();
        canvas.Translate(w / 2f, h / 2f);
        canvas.RotateDegrees(_rotation);
        canvas.Scale(_zoom);
        canvas.Translate(-_camX, -_camY);
        var level = _zoom >= 0.5f ? 1 : 0;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var (cx, cy) in new[] { (0f, 0f), (w, 0f), (0f, h), (w, h) })
        {
            var p = ToWorld(cx, cy, w, h);
            minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X); minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
        }
        int c0 = Math.Max(0, (int)(minX / MapData.Tile)), c1 = Math.Min(MapData.Cols - 1, (int)(maxX / MapData.Tile));
        int r0 = Math.Max(0, (int)(minY / MapData.Tile)), r1 = Math.Min(MapData.Rows - 1, (int)(maxY / MapData.Tile));
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);
        for (var r = r0; r <= r1; r++)
            for (var c = c0; c <= c1; c++)
            {
                var tile = MapData.Tile_(level, r, c, Redraw) ?? (level == 1 ? MapData.Tile_(0, r, c, Redraw) : null);
                if (tile is not null) canvas.DrawImage(tile, new SKRect(c * MapData.Tile - 0.4f, r * MapData.Tile - 0.4f, (c + 1) * MapData.Tile + 0.4f, (r + 1) * MapData.Tile + 0.4f), sampling);
            }

        // Zones: the dashed border of every place, like on pokemaps; the zones with an open table are filled.
        var markers = Markers();
        var open = _tables.Select(t => t.Slug).ToHashSet();
        canvas.Translate(_dx, _dy);
        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var stroke = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f / _zoom };
        var px = _density / _zoom;
        using var under = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5.5f * px, Color = new SKColor(255, 255, 255, 215), StrokeJoin = SKStrokeJoin.Round };
        using var dash = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3.2f * px, Color = new SKColor(255, 150, 20),
            PathEffect = SKPathEffect.CreateDash([13f * px, 9f * px], 0), StrokeJoin = SKStrokeJoin.Round,
        };
        var view = new SKRect(minX - _dx, minY - _dy, maxX - _dx, maxY - _dy);
        foreach (var area in _data.Areas.Where(a => a.EncKey is null))
        {
            var path = PathOf(area);
            path.GetBounds(out var bounds);
            if (!bounds.IntersectsWith(view)) continue;
            canvas.DrawPath(path, under);
            canvas.DrawPath(path, dash);
        }
        if (_species > 0)
        {
            using var mark = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.4f * px, Color = new SKColor(255, 255, 255, 230) };
            foreach (var area in markers.Where(a => a.EncKey is not null && !open.Contains(a.Slug))) canvas.DrawPath(PathOf(area), mark);
        }
        foreach (var area in markers.Where(a => open.Contains(a.Slug)))
        {
            fill.Color = new SKColor(255, 216, 74, 90);
            stroke.Color = new SKColor(255, 200, 0, 255);
            canvas.DrawPath(PathOf(area), fill);
            canvas.DrawPath(PathOf(area), stroke);
        }
        canvas.Restore();

        if ((_layers & LayerPokemon) != 0) DrawSprites(canvas, markers, open, w, h);
        DrawObjects(canvas, w, h);
        foreach (var table in _tables) DrawTable(canvas, table, w, h);
        DrawInterface(canvas, w, h, markers);
        DrawStatus(canvas, w, h);
        if (_calibrate) DrawCalibration(canvas, w, h);
    }

    private void DrawStatus(SKCanvas canvas, float w, float h)
    {
        if (!MapData.Downloading || MapData.TotalTiles == 0) return;
        var u = _density * (float)Width / 1080f;
        var percent = Math.Min(100, MapData.DownloadedTiles * 100 / MapData.TotalTiles);
        using var back = new SKPaint { Color = new SKColor(0, 0, 0, 130), IsAntialias = true };
        var box = new SKRect(w / 2f - 300 * u, 150 * u, w / 2f + 300 * u, 210 * u);
        canvas.DrawRoundRect(box, 28 * u, 28 * u, back);
        canvas.DrawText($"Téléchargement de la carte… {percent} %", box.MidX, box.MidY + 11 * u, SKTextAlign.Center, Font(32 * u), Paint(SKColors.White, 0));
    }

    private void DrawCalibration(SKCanvas canvas, float w, float h)
    {
        var u = _density * (float)Width / 1080f;
        float Bot(float y) => h - (2452f - y) * u;
        using var back = new SKPaint { Color = new SKColor(0, 0, 0, 170), IsAntialias = true };
        var panel = new SKRect(250 * u, Bot(1680), 830 * u, Bot(1980));
        _hot.Add(new Hotspot(panel, () => { }));
        canvas.DrawRoundRect(panel, 30 * u, 30 * u, back);
        canvas.DrawText($"Zones : {_dx:0} / {_dy:0}", 540 * u, Bot(1730), SKTextAlign.Center, Font(34 * u, true), Paint(SKColors.White, 0));
        void Pad(string label, float x, float y, Action action)
        {
            var r = new SKRect(x * u, Bot(y), (x + 110) * u, Bot(y + 80));
            using var key = new SKPaint { Color = SKColors.White, IsAntialias = true };
            canvas.DrawRoundRect(r, 20 * u, 20 * u, key);
            canvas.DrawText(label, r.MidX, r.MidY + 14 * u, SKTextAlign.Center, Font(40 * u, true), Paint(Ink, 0));
            _hot.Add(new Hotspot(r, action));
        }
        Pad("◀", 300, 1760, () => { _dx -= 3; Redraw(); });
        Pad("▶", 530, 1760, () => { _dx += 3; Redraw(); });
        Pad("▲", 415, 1760 - 0, () => { _dy -= 3; Redraw(); });
        Pad("▼", 415, 1860, () => { _dy += 3; Redraw(); });
        Pad("OK", 680, 1860, () =>
        {
            _calibrate = false;
            try { Preferences.Default.Set("maps_dx", _dx); Preferences.Default.Set("maps_dy", _dy); } catch { /* not kept */ }
            Redraw();
        });
    }

    // ── Pokémon of every zone, all at once ───────────────────────────────────

    private void DrawSprites(SKCanvas canvas, List<MapData.Area> markers, HashSet<string> open, float w, float h)
    {
        var u = _density * (float)Width / 1080f;
        var size = 74f * u * Math.Clamp(0.6f + _zoom * 0.55f, 0.75f, 1.25f);
        using var glow = new SKPaint { Color = new SKColor(255, 255, 255, 95), IsAntialias = true };
        using var ring = new SKPaint { Color = Accent, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4f * u };
        foreach (var area in markers)
        {
            var rows = Rows(area.Slug);
            List<(int Species, int Form)> kinds;
            if (_species > 0) kinds = [(_species, rows.First(r => r.Species == _species).Form)];
            else kinds = rows.Where(r => r.Method != "SOS Encounter" || rows.All(o => o.Method == "SOS Encounter"))
                .GroupBy(r => (r.Species, r.Form)).OrderByDescending(g => g.Max(r => r.Rate ?? 0)).Select(g => g.Key).ToList();
            if (kinds.Count == 0) continue;
            var spots = Spots(area);
            var count = Math.Min(Math.Min(kinds.Count, spots.Length), _zoom < 0.3f ? 1 : area.EncKey is null ? 6 : 8);
            for (var i = 0; i < count; i++)
            {
                var p = Project(spots[i].X + _dx, spots[i].Y + _dy, w, h);
                if (p.X < -size || p.Y < -size || p.X > w + size || p.Y > h + size) continue;
                var (species, form) = kinds[i];
                var rect = new SKRect(p.X - size / 2f, p.Y - size / 2f, p.X + size / 2f, p.Y + size / 2f);
                canvas.DrawCircle(p, size * 0.42f, glow);
                if (_species > 0 || open.Contains(area.Slug)) canvas.DrawCircle(p, size * 0.46f, ring);
                var bitmap = _sprites.GetSprite(species, form, false);
                if (bitmap is null) _sprites.Warm(species, form, false, Redraw);
                else canvas.DrawBitmap(bitmap, rect, null);
                var slug = area.Slug;
                _hot.Add(new Hotspot(rect, () => OpenTable(slug), true));
            }
        }
    }

    // ── Trainers, items and places ───────────────────────────────────────────

    private static string Norm(string text) => string.Concat(text.ToLowerInvariant().Where(char.IsLetterOrDigit));
    private static Dictionary<string, string>? _itemNames, _speciesNames;

    private static string ItemName(string english)
    {
        if (_itemNames is null)
        {
            var en = GameInfo.GetStrings("en").itemlist;
            var fr = French.itemlist;
            var map = new Dictionary<string, string>();
            for (var i = 0; i < Math.Min(en.Length, fr.Length); i++) if (en[i].Length > 0) map.TryAdd(Norm(en[i]), fr[i]);
            _itemNames = map;
        }
        if (english.StartsWith("TM", StringComparison.OrdinalIgnoreCase) && english.Length > 2 && char.IsDigit(english[2])) return "CT" + english[2..];
        return _itemNames.TryGetValue(Norm(english), out var name) ? name : english;
    }

    private static string SpeciesFr(string english, string form = "")
    {
        if (_speciesNames is null)
        {
            var en = GameInfo.GetStrings("en").specieslist;
            var map = new Dictionary<string, string>();
            for (var i = 1; i < Math.Min(en.Length, French.specieslist.Length); i++) if (en[i].Length > 0) map.TryAdd(Norm(en[i]), French.specieslist[i]);
            _speciesNames = map;
        }
        var name = _speciesNames.TryGetValue(Norm(english), out var fr) ? fr : english;
        return form.Equals("Alola", StringComparison.OrdinalIgnoreCase) ? name + " d'Alola" : name;
    }

    private bool Visible(MapData.Obj o)
    {
        var key = MapData.VersionKeys[_version];
        if (!o.Versions.Contains(key)) return false;
        return o.Kind switch
        {
            "trainer" => (_layers & LayerTrainers) != 0,
            "item" or "hidden-item" or "tm" or "berry-spot" => (_layers & LayerItems) != 0,
            "npc" => (_layers & LayerNpc) != 0,
            _ => (_layers & LayerPlaces) != 0,
        };
    }

    private void DrawObjects(SKCanvas canvas, float w, float h)
    {
        if (_data is null || _data.Objects.Count == 0 || _zoom < 0.4f) return;
        var u = _density * (float)Width / 1080f;
        var s = 40f * u * Math.Clamp(0.65f + _zoom * 0.5f, 0.8f, 1.2f);
        var margin = s;
        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f * u, Color = new SKColor(20, 30, 40, 230) };
        using var text = new SKPaint { IsAntialias = true, Color = SKColors.White };
        foreach (var o in _data.Objects)
        {
            if (!Visible(o)) continue;
            var p = Project(o.X + _dx, o.Y + _dy, w, h);
            if (p.X < -margin || p.Y < -margin || p.X > w + margin || p.Y > h + margin) continue;
            var r = s / 2f;
            switch (o.Kind)
            {
                case "trainer":
                    {
                        var box = new SKRect(p.X - r, p.Y - r * 0.8f, p.X + r, p.Y + r * 0.8f);
                        fill.Color = SKColor.Parse("#2F6FE0");
                        canvas.DrawRoundRect(box, 6 * u, 6 * u, fill);
                        line.Color = SKColors.White;
                        canvas.DrawRoundRect(box, 6 * u, 6 * u, line);
                        canvas.DrawText("VS", p.X, p.Y + s * 0.2f, SKTextAlign.Center, Font(s * 0.55f, true), text);
                        break;
                    }
                case "item" or "hidden-item" or "tm" or "berry-spot":
                    {
                        var rad = o.Kind == "hidden-item" ? r * 0.62f : r * 0.8f;
                        var ball = new SKRect(p.X - rad, p.Y - rad, p.X + rad, p.Y + rad);
                        if (o.Kind == "tm") { fill.Color = SKColor.Parse("#5B3FA5"); canvas.DrawCircle(p, rad, fill); fill.Color = SKColor.Parse("#D9CCF5"); canvas.DrawCircle(p, rad * 0.45f, fill); fill.Color = SKColor.Parse("#5B3FA5"); canvas.DrawCircle(p, rad * 0.14f, fill); }
                        else if (o.Kind == "berry-spot") { fill.Color = SKColor.Parse("#E85D9E"); canvas.DrawCircle(p, rad, fill); fill.Color = SKColor.Parse("#6CC24A"); canvas.DrawCircle(p.X + rad * 0.2f, p.Y - rad * 0.55f, rad * 0.35f, fill); }
                        else
                        {
                            fill.Color = SKColors.White; canvas.DrawCircle(p, rad, fill);
                            fill.Color = o.Kind == "hidden-item" ? SKColor.Parse("#F2B632") : SKColor.Parse("#E5483F");
                            canvas.DrawArc(ball, 180, 180, true, fill);
                            fill.Color = SKColor.Parse("#20303B"); canvas.DrawRect(p.X - rad, p.Y - rad * 0.08f, rad * 2f, rad * 0.16f, fill);
                            fill.Color = SKColors.White; canvas.DrawCircle(p, rad * 0.26f, fill);
                        }
                        line.Color = new SKColor(20, 30, 40, 230);
                        canvas.DrawCircle(p, rad, line);
                        break;
                    }
                case "pokecenter" or "shop" or "service":
                    {
                        var box = new SKRect(p.X - r, p.Y - r, p.X + r, p.Y + r);
                        fill.Color = o.Kind == "pokecenter" ? Accent : o.Kind == "shop" ? SKColor.Parse("#2F6FE0") : SKColor.Parse("#3BAA6B");
                        canvas.DrawRoundRect(box, 9 * u, 9 * u, fill);
                        line.Color = SKColors.White;
                        canvas.DrawRoundRect(box, 9 * u, 9 * u, line);
                        if (o.Kind == "pokecenter")
                        {
                            fill.Color = SKColors.White;
                            canvas.DrawRect(p.X - r * 0.6f, p.Y - r * 0.18f, r * 1.2f, r * 0.36f, fill);
                            canvas.DrawRect(p.X - r * 0.18f, p.Y - r * 0.6f, r * 0.36f, r * 1.2f, fill);
                        }
                        else canvas.DrawText(o.Kind == "shop" ? "M" : "S", p.X, p.Y + s * 0.19f, SKTextAlign.Center, Font(s * 0.55f, true), text);
                        break;
                    }
                default:
                    fill.Color = new SKColor(255, 255, 255, 210);
                    canvas.DrawCircle(p, r * 0.55f, fill);
                    line.Color = new SKColor(60, 70, 80, 230);
                    canvas.DrawCircle(p, r * 0.55f, line);
                    break;
            }
            var obj = o;
            _hot.Add(new Hotspot(new SKRect(p.X - r * 1.3f, p.Y - r * 1.3f, p.X + r * 1.3f, p.Y + r * 1.3f), () => _ = ShowObjectAsync(obj), true));
        }
    }

    private static string Describe(MapData.Obj o)
    {
        var lines = new List<string>();
        switch (o.Kind)
        {
            case "trainer":
                lines.Add($"Dresseur : {o.Label}");
                foreach (var (species, form, level) in o.Party) lines.Add($"  {SpeciesFr(species, form)} niv. {level}");
                break;
            case "item": lines.Add("Objet : " + ItemName(o.Label)); break;
            case "hidden-item": lines.Add("Objet caché : " + ItemName(o.Label)); break;
            case "tm": lines.Add("Capsule : " + ItemName(o.Label)); break;
            case "berry-spot":
                lines.Add("Tas de baies");
                if (o.Pokemon.Length > 0) lines.Add("  Pokémon possibles : " + string.Join(", ", o.Pokemon.Select(p => SpeciesFr(p.Replace('-', ' ')))));
                break;
            case "pokecenter": lines.Add("Centre Pokémon : soigne vos Pokémon"); break;
            case "shop":
                lines.Add("Boutique : " + o.Label);
                foreach (var (item, price, currency) in o.Sells.Take(14)) lines.Add($"  {ItemName(item.Replace('-', ' '))} — {price} {(currency.Length > 0 ? currency : "₽")}");
                if (o.Sells.Count > 14) lines.Add($"  … et {o.Sells.Count - 14} autres");
                break;
            case "service": lines.Add(o.Label); foreach (var sv in o.Services) lines.Add("  " + sv); break;
            default:
                lines.Add(o.Label);
                foreach (var a in o.Awards) lines.Add("  " + ItemName(a));
                break;
        }
        return string.Join('\n', lines);
    }

    private async Task ShowObjectAsync(MapData.Obj o)
    {
        if (Tell is null) return;
        var parts = new List<string> { Describe(o) };
        parts.AddRange(o.Also.Where(a => a.Versions.Contains(MapData.VersionKeys[_version])).Select(Describe));
        await Tell(o.Kind == "trainer" ? "Dresseur" : "Carte", string.Join("\n\n", parts));
    }

    private async Task LayersAsync()
    {
        if (Choose is null) return;
        string[] names = ["Pokémon", "Dresseurs", "Objets", "Lieux (centres, boutiques)", "PNJ"];
        int[] bits = [LayerPokemon, LayerTrainers, LayerItems, LayerPlaces, LayerNpc];
        while (true)
        {
            var options = names.Select((n, i) => ((_layers & bits[i]) != 0 ? "✔ " : "✖ ") + n).Append("Terminer").ToArray();
            var picked = await Choose("Calques", options);
            var index = picked is null ? -1 : Array.IndexOf(options, picked);
            if (index < 0 || index >= names.Length) break;
            _layers ^= bits[index];
            try { Preferences.Default.Set("maps_layers", _layers); } catch { /* not kept */ }
            Redraw();
        }
    }

    private void OpenTable(string slug)
    {
        if (_tables.Any(t => t.Slug == slug)) return;
        if (_tables.Count >= 3) _tables.RemoveAt(0);
        _tables.Add(new Table { Slug = slug, Offset = _tables.Count });
        Redraw();
    }

    // ── The encounter table ──────────────────────────────────────────────────

    private static readonly Dictionary<string, string> MethodLabels = new()
    {
        ["Walk"] = "Hautes herbes", ["Wild Encounter"] = "Rencontre sauvage", ["Ambush Encounter"] = "Embuscade", ["Static Encounter"] = "Rencontre unique",
        ["SOS Encounter"] = "Appel à l'aide", ["Surf"] = "Surf", ["Super Rod"] = "Super Canne", ["Berry Tree"] = "Arbre à baies",
        ["Berry Piles"] = "Tas de baies", ["Gift"] = "Cadeau", ["NPC Trade"] = "Échange", ["Island Scan"] = "Scan de l'île",
    };

    private static string MethodIcon(string method) => method switch
    {
        "Walk" or "Wild Encounter" => "methode_hautes_herbes", "Surf" => "methode_surf", "Super Rod" => "methode_canne", "Gift" => "methode_cadeau",
        "Island Scan" => "methode_scan", "Berry Tree" or "Berry Piles" => "methode_baies", "SOS Encounter" => "sos", "Ambush Encounter" => "dirt_cloud",
        _ => "methode_" + method.ToLowerInvariant().Replace(' ', '_'),
    };

    private static string Condition(string raw) => raw switch
    {
        "Bubbling fishing spot" => "Remous de pêche", "Bubbling spot" => "Remous", "Rustling grass" => "Herbe qui bouge", _ => raw,
    };

    private List<Group> Groups(string slug)
    {
        var rows = Rows(slug);
        var mains = rows.Where(e => e.Method != "SOS Encounter").ToList();
        var sos = rows.Where(e => e.Method == "SOS Encounter").ToList();
        var used = new HashSet<MapData.Enc>();
        var groups = new List<Group>();
        foreach (var byMethod in mains.GroupBy(e => (e.Method, e.Min, e.Max)).OrderBy(g => g.Key.Method).ThenBy(g => g.Key.Min))
        {
            var lines = new List<Line>();
            foreach (var mon in byMethod.GroupBy(e => (e.Species, e.Form, Other(e))))
            {
                int? any = null, day = null, night = null;
                foreach (var e in mon)
                {
                    if (e.Time == 1) day = (day ?? 0) + (e.Rate ?? 0);
                    else if (e.Time == 2) night = (night ?? 0) + (e.Rate ?? 0);
                    else if (e.Rate is not null) any = (any ?? 0) + e.Rate;
                }
                if (day is not null && day == night) { any = day; day = null; night = null; }
                var slugOfMon = mon.First().Slug;
                var called = sos.Where(c => c.Callers.Contains(slugOfMon) && c.Min == byMethod.Key.Min && c.Max == byMethod.Key.Max).ToList();
                foreach (var c in called) used.Add(c);
                lines.Add(new Line(mon.Key.Species, mon.Key.Form, byMethod.Key.Min, byMethod.Key.Max, any, day, night, mon.Key.Item3,
                    [.. called.Select(c => (c.Species, c.Form)).Distinct()]));
            }
            var ordered = lines.OrderByDescending(l => (l.Any ?? 0) + (l.Day ?? 0) + (l.Night ?? 0)).ThenBy(l => l.Species).ToList();
            groups.Add(new Group(byMethod.Key.Method, byMethod.Key.Min, byMethod.Key.Max, ordered.Any(l => l.Day is not null || l.Night is not null), ordered));
        }
        // SOS Pokémon nobody calls for (or the games without callers): their own block.
        foreach (var byLevel in sos.Where(c => !used.Contains(c)).GroupBy(e => (e.Min, e.Max)).OrderBy(g => g.Key.Min))
        {
            var lines = byLevel.GroupBy(e => (e.Species, e.Form, Other(e)))
                .Select(g => new Line(g.Key.Species, g.Key.Form, byLevel.Key.Min, byLevel.Key.Max, g.Sum(e => e.Rate ?? 0) is var total && total > 0 ? total : null, null, null, g.Key.Item3, []))
                .OrderBy(l => l.Species).ToList();
            groups.Add(new Group("SOS Encounter", byLevel.Key.Min, byLevel.Key.Max, false, lines));
        }
        return groups;
    }

    private static string Other(MapData.Enc e) => string.Join(", ", e.Conditions.Select(Condition));

    // Layout of the Figma frame (1080 units wide): the table is 911 wide, rows are 73 high.
    private void DrawTable(SKCanvas canvas, Table table, float w, float h)
    {
        var u = _density * (float)Width / 1080f;
        var area = _data!.Areas.FirstOrDefault(a => a.Slug == table.Slug);
        if (area is null) return;
        var groups = Groups(table.Slug);
        var hasIntr = groups.Any(g => g.Lines.Any(l => l.Intr.Count > 0));
        var hasCond = hasIntr || groups.Any(g => g.Lines.Any(l => l.Cond.Length > 0));
        float pad = 12, gap = 4, c2 = 99, c3 = 150, c4 = 345;
        var c1 = hasCond ? 281f : 281f + gap + c4;
        float rowH = 73, band = 56, iconRow = 62, headTop = 66, headH = 122;
        var contentUnits = groups.Sum(g => band + gap + (g.HasTime ? iconRow + gap : 0) + g.Lines.Count * (rowH + gap));
        var totalUnits = headTop + headH + gap + contentUnits + pad;
        var available = (h - (2452f - 2146f) * u) - 170f * u;
        if (float.IsNaN(table.Scale)) table.Scale = Math.Clamp(available / (totalUnits * u), 0.5f, 1f);
        var s = u * table.Scale;
        var panelW = (pad * 2 + c1 + c2 + c3 + gap * 2 + (hasCond ? c4 + gap : 0)) * s;
        var panelH = totalUnits * s;
        if (float.IsNaN(table.Y)) { table.X = (w - panelW) / 2f; table.Y = h - (2452f - 2146f) * u - panelH - table.Offset * 70f * u; }
        table.X = Math.Clamp(table.X, Math.Min(0, w - panelW), Math.Max(0, w - panelW));
        table.Y = Math.Clamp(table.Y, 0, Math.Max(0, h - panelH));
        var rect = new SKRect(table.X, table.Y, table.X + panelW, table.Y + panelH);
        table.Rect = rect;

        using var glass = new SKPaint { Color = new SKColor(217, 217, 217, 51), IsAntialias = true };
        canvas.DrawRoundRect(rect, 16 * s, 16 * s, glass);
        using var title = Paint(SKColors.White, 0);
        canvas.DrawText(area.Name, rect.MidX, rect.Top + 46 * s, SKTextAlign.Center, Font(39 * s, true), title);

        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var cell = new SKPaint { Color = new SKColor(255, 255, 255, 179), IsAntialias = true };
        using var chosenCell = new SKPaint { Color = new SKColor(255, 238, 186, 220), IsAntialias = true };
        using var sunCell = new SKPaint { Color = new SKColor(124, 192, 250, 215), IsAntialias = true };
        using var moonCell = new SKPaint { Color = new SKColor(185, 166, 230, 215), IsAntialias = true };
        using var greenBand = new SKPaint { Color = new SKColor(0x8E, 0xE8, 0x6E), IsAntialias = true };
        using var ink = Paint(SKColors.Black, 0);
        using var soft = Paint(SKColors.Black, 0);
        var x0 = rect.Left + pad * s;
        var y0 = rect.Top + headTop * s;
        void Cell(SKRect r, SKPaint fill) => canvas.DrawRoundRect(r, 4 * s, 4 * s, fill);
        var colPoke = new SKRect(x0, y0, x0 + c1 * s, y0 + headH * s);
        var colLevel = new SKRect(colPoke.Right + gap * s, y0, colPoke.Right + (gap + c2) * s, y0 + headH * s);
        var colRate = new SKRect(colLevel.Right + gap * s, y0, colLevel.Right + (gap + c3) * s, y0 + headH * s);
        var colCond = new SKRect(colRate.Right + gap * s, y0, colRate.Right + (gap + c4) * s, y0 + headH * s);
        var headers = new List<(SKRect, string)> { (colPoke, "Pokémon"), (colLevel, "Niveau"), (colRate, "Taux") };
        if (hasCond) headers.Add((colCond, hasIntr ? "Intrusion" : "Particularités"));
        foreach (var (r, label) in headers)
        {
            Cell(r, white);
            canvas.DrawText(label, r.MidX, r.MidY + 10 * s, SKTextAlign.Center, Font(29 * s, true), ink);
        }

        canvas.Save();
        var view = new SKRect(rect.Left, y0 + (headH + gap) * s, rect.Right, rect.Bottom + 8 * s);
        canvas.ClipRect(view);
        var y = view.Top;
        var rowPx = rowH * s;
        foreach (var group in groups)
        {
            var bandRect = new SKRect(x0, y, hasCond ? colCond.Right : colRate.Right, y + band * s);
            canvas.DrawRoundRect(bandRect, 4 * s, 4 * s, greenBand);
            var label = MethodLabels.GetValueOrDefault(group.Method, group.Method);
            if (groups.Count(g => g.Method == group.Method) > 1) label += group.Min == group.Max ? $" · niv. {group.Min}" : $" · niv. {group.Min}-{group.Max}";
            if (UiImage(MethodIcon(group.Method)) is { } methodBitmap)
            {
                var iconH = 50f * s;
                var iconW = iconH * methodBitmap.Width / methodBitmap.Height;
                canvas.DrawBitmap(methodBitmap, new SKRect(bandRect.MidX - 140 * s, y + 3 * s, bandRect.MidX - 140 * s + iconW, y + 3 * s + iconH), null);
            }
            canvas.DrawText(label, bandRect.MidX + 20 * s, y + 36 * s, SKTextAlign.Center, Font(25 * s, true), ink);
            y += (band + gap) * s;
            if (group.HasTime)
            {
                var sun = new SKRect(colRate.Left, y, colRate.Left + 73 * s, y + iconRow * s);
                var moon = new SKRect(colRate.Left + 77 * s, y, colRate.Left + 150 * s, y + iconRow * s);
                if (!Asset(canvas, "icone_jour", sun)) Cell(sun, sunCell);
                if (!Asset(canvas, "icone_nuit", moon)) Cell(moon, moonCell);
                y += (iconRow + gap) * s;
            }
            foreach (var line in group.Lines)
            {
                var rowRect = new SKRect(x0, y, colPoke.Right, y + rowPx);
                if (rowRect.Bottom > view.Top && rowRect.Top < view.Bottom)
                {
                    var species = line.Species;
                    var chosen = species == _species;
                    Cell(rowRect, chosen ? chosenCell : cell);
                    var bitmap = _sprites.GetSprite(species, line.Form, false);
                    if (bitmap is null) _sprites.Warm(species, line.Form, false, Redraw);
                    else canvas.DrawBitmap(bitmap, new SKRect(rowRect.Left + 89 * s, y + 9 * s, rowRect.Left + 144 * s, y + 64 * s), null);
                    canvas.DrawText($"{species:0000}", rowRect.Left + 17 * s, y + 45 * s, SKTextAlign.Left, Font(25 * s, true), soft);
                    canvas.DrawText(SpeciesName(species), rowRect.Left + 151 * s, y + 45 * s, SKTextAlign.Left, Font(25 * s, true), ink);
                    var levelRect = new SKRect(colLevel.Left, y, colLevel.Right, y + rowPx);
                    Cell(levelRect, cell);
                    canvas.DrawText(line.Min == line.Max ? $"{line.Min}" : $"{line.Min}-{line.Max}", levelRect.MidX, y + 45 * s, SKTextAlign.Center, Font(25 * s, true), ink);
                    if (group.HasTime && (line.Day is not null || line.Night is not null))
                    {
                        var sunRect = new SKRect(colRate.Left, y, colRate.Left + 73 * s, y + rowPx);
                        var moonRect = new SKRect(colRate.Left + 77 * s, y, colRate.Left + 150 * s, y + rowPx);
                        Cell(sunRect, sunCell); Cell(moonRect, moonCell);
                        canvas.DrawText(Rate(line.Day ?? line.Any), sunRect.MidX, y + 45 * s, SKTextAlign.Center, Font(25 * s, true), ink);
                        canvas.DrawText(Rate(line.Night ?? line.Any), moonRect.MidX, y + 45 * s, SKTextAlign.Center, Font(25 * s, true), ink);
                    }
                    else
                    {
                        var rateRect = new SKRect(colRate.Left, y, colRate.Right, y + rowPx);
                        Cell(rateRect, cell);
                        canvas.DrawText(Rate(line.Any), rateRect.MidX, y + 45 * s, SKTextAlign.Center, Font(25 * s, true), ink);
                    }
                    if (hasCond)
                    {
                        var condRect = new SKRect(colCond.Left, y, colCond.Right, y + rowPx);
                        Cell(condRect, cell);
                        if (hasIntr)
                        {
                            // The Pokémon this one calls with an SOS: one in full, several as a row of faces.
                            var intr = line.Intr;
                            var many = intr.Count > 1;
                            for (var k = 0; k < Math.Min(intr.Count, many ? 5 : 1); k++)
                            {
                                var (sp, fm) = intr[k];
                                var face = _sprites.GetSprite(sp, fm, false);
                                if (face is null) { _sprites.Warm(sp, fm, false, Redraw); continue; }
                                var left = many ? condRect.Left + (12 + k * 64) * s : condRect.Left + 76 * s;
                                canvas.DrawBitmap(face, new SKRect(left, y + 9 * s, left + 55 * s, y + 64 * s), null);
                            }
                            if (!many && intr.Count == 1)
                            {
                                canvas.DrawText($"{intr[0].Species:0000}", condRect.Left + 17 * s, y + 45 * s, SKTextAlign.Left, Font(25 * s, true), soft);
                                canvas.DrawText(SpeciesName(intr[0].Species), condRect.Left + 138 * s, y + 45 * s, SKTextAlign.Left, Font(25 * s, true), ink);
                            }
                        }
                        else canvas.DrawText(line.Cond, condRect.MidX, y + 44 * s, SKTextAlign.Center, Font(22 * s, true), ink);
                    }
                    var clipped = SKRect.Intersect(rowRect, view);
                    if (!clipped.IsEmpty) _hot.Add(new Hotspot(clipped, () => { _species = species; Redraw(); }));
                }
                y += rowPx + gap * s;
            }
        }
        canvas.Restore();
    }

    private static string Rate(int? value) => value is null ? "—" : $"{value} %";

    // Layout of the Figma frame (1080 x 2452 units): u scales it to the screen, top items hang from the top, bottom ones from the bottom.
    private static readonly Dictionary<string, SKBitmap?> Ui = [];
    private static SKBitmap? UiImage(string name)
    {
        if (Ui.TryGetValue(name, out var cached)) return cached;
        SKBitmap? bitmap = null;
        try { using var stream = FileSystem.OpenAppPackageFileAsync(name.Contains('/') ? name + ".png" : $"maps/ui/{name}.png").GetAwaiter().GetResult(); bitmap = SKBitmap.Decode(stream); }
        catch { /* no drawing from the designer for this one yet: nothing is drawn */ }
        return Ui[name] = bitmap;
    }

    private bool Asset(SKCanvas canvas, string name, SKRect rect)
    {
        if (UiImage(name) is not { } bitmap) return false;
        canvas.DrawBitmap(bitmap, rect, null);
        return true;
    }

    private void DrawInterface(SKCanvas canvas, float w, float h, List<MapData.Area> markers)
    {
        var u = _density * (float)Width / 1080f;
        float Bot(float designY) => h - (2452f - designY) * u;
        // The designer's pictures are drawn at twice the size of the Figma frame: half their pixels = their size in the layout.
        SKRect At(string name, float x, float y, bool bottom, float? width = null, float? height = null)
        {
            var bitmap = UiImage(name);
            var rw = width ?? (bitmap?.Width ?? 0) / 2f;
            var rh = height ?? (bitmap?.Height ?? 0) / 2f;
            return bottom ? new SKRect(x * u, Bot(y), (x + rw) * u, Bot(y + rh)) : new SKRect(x * u, y * u, (x + rw) * u, (y + rh) * u);
        }
        SKRect R(float x, float y, float width, float height, bool bottom) => bottom
            ? new SKRect(x * u, Bot(y), (x + width) * u, Bot(y + height))
            : new SKRect(x * u, y * u, (x + width) * u, (y + height) * u);
        using var whiteText = Paint(SKColors.White, 0);

        // Top bar: the game's stamp, the title, and on the right the button that swaps Soleil <-> Lune.
        var bar = At("btn_actualiser", 19, 24, false, 737, 108);
        if (!Asset(canvas, "btn_actualiser", bar))
        {
            using var glass = new SKPaint { Color = new SKColor(30, 60, 90, 150), IsAntialias = true };
            canvas.DrawRoundRect(bar, 50 * u, 50 * u, glass);
        }
        var stampName = _version switch { 0 => "soleil", 1 => "lune", 2 => "ultra_soleil", _ => "ultra_lune" };
        Asset(canvas, "rotomphone/pokedex/stamp_" + stampName, R(61, 42, 64, 64, false));
        canvas.DrawText(_data!.VersionNames[_version], bar.Left + 440 * u, bar.Top + 71 * u, SKTextAlign.Center, Font(39 * u, true), whiteText);
        _hot.Add(new Hotspot(bar, () => { _menu = true; InvalidateSurface(); }));
        _hot.Add(new Hotspot(R(640, 24, 116, 108, false), () => SetVersion(_version ^ 1)));

        // Compass, top right: only there while the map is turned (and 4 seconds after it is put back straight).
        var now = Environment.TickCount64;
        var turned = MathF.Abs(_rotation) > 0.5f;
        float alpha = turned ? 1f : Math.Clamp((_compassUntil - now) / 500f, 0f, 1f);
        if (alpha > 0f)
        {
            var compass = At("boussole", 983, 30, false);
            using var fade = new SKPaint { Color = new SKColor(255, 255, 255, (byte)(alpha * 255)) };
            canvas.SaveLayer(fade);
            canvas.RotateDegrees(_rotation, compass.MidX, compass.MidY);
            Asset(canvas, "boussole", compass);
            canvas.Restore();
            _hot.Add(new Hotspot(new SKRect(compass.Left - 30 * u, compass.Top - 10 * u, compass.Right + 30 * u, compass.Bottom + 30 * u), StraightenMap));
        }

        // Not in this game.
        if (_species > 0 && markers.Count == 0)
        {
            var box = R(109, 1144, 863, 112, false);
            if (!Asset(canvas, "bandeau_indisponible", box))
            {
                using var orange = new SKPaint { Color = SKColor.Parse("#F8B91C"), IsAntialias = true };
                canvas.DrawRoundRect(box, 36 * u, 36 * u, orange);
                canvas.DrawText("Indisponible", box.MidX, box.MidY + 22 * u, SKTextAlign.Center, Font(62 * u, true), Paint(SKColor.Parse("#5A3200"), 0));
            }
        }

        // Left tab "?", right tab search (only from the home button).
        var help = At("btn_aide", 0, 1943, true);
        Asset(canvas, "btn_aide", help);
        _hot.Add(new Hotspot(help, () => _ = HelpAsync()));
        if (!_fromDex)
        {
            var search = At("btn_recherche", 944, 1941, true);
            Asset(canvas, "btn_recherche", search);
            _hot.Add(new Hotspot(search, () => _ = SearchAsync()));
        }

        // Previous / next place.
        if (_species > 0)
        {
            RoundButton(canvas, At("btn_precedent", 43, 2189, true), "btn_precedent", "‹", () => StepPlace(markers, -1), "#2E86F0");
            RoundButton(canvas, At("btn_suivant", 963, 2189, true), "btn_suivant", "›", () => StepPlace(markers, 1), "#2E86F0");
        }
        var exit = At("btn_fermer", 470, 2256, true);
        Asset(canvas, "btn_fermer", exit);
        _hot.Add(new Hotspot(exit, () => Close?.Invoke()));
        var zoom = _zoomedIn ? "btn_zoom_arriere" : "btn_zoom_pokemon";
        RoundButton(canvas, At(zoom, 930, 2292, true), zoom, _zoomedIn ? "−" : "+", ToggleZoom, "#2FA7F2");

        // The Pokémon switch, bottom left: the picture holds both arrows, the Pokémon's face goes in the middle.
        if (_species > 0)
        {
            var box = At("bouton_switch", 39, 2337, true, 296, 115);
            Asset(canvas, "bouton_switch", box);
            var bitmap = _sprites.GetSprite(_species, 0, false);
            if (bitmap is null) _sprites.Warm(_species, 0, false, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
            else canvas.DrawBitmap(bitmap, R(154, 2337, 76, 76, true), null);
            canvas.DrawText(SpeciesName(_species), box.MidX, box.Bottom - 6 * u, SKTextAlign.Center, Font(34 * u, true), whiteText);
            _hot.Add(new Hotspot(new SKRect(box.Left, box.Top, box.Left + 100 * u, box.Bottom), () => StepSpecies(-1)));
            _hot.Add(new Hotspot(new SKRect(box.Right - 100 * u, box.Top, box.Right, box.Bottom), () => StepSpecies(1)));
        }

        if (_menu) DrawMenu(canvas, w, h, u, Bot);
    }

    // The list of games: one pill per pair (Soleil/Lune, Ultra-Soleil/Ultra-Lune), the Rotom button closes it.
    private void DrawMenu(SKCanvas canvas, float w, float h, float u, Func<float, float> bot)
    {
        using var dim = new SKPaint { Color = new SKColor(0, 20, 40, 110) };
        canvas.DrawRect(0, 0, w, h, dim);
        _hot.Add(new Hotspot(new SKRect(0, 0, w, h), () => { _menu = false; InvalidateSurface(); }));
        var panel = new SKRect(92 * u, bot(113), 988 * u, bot(2441));
        Asset(canvas, "menu_jeu", panel);
        _hot.Add(new Hotspot(panel, () => { }));
        string[][] pairs = [["soleil", "lune"], ["ultra_soleil", "ultra_lune"]];
        var names = new[] { "Soleil / Lune", "Ultra-Soleil / Ultra-Lune" };
        for (var i = 0; i < 2; i++)
        {
            var pill = new SKRect(165 * u, panel.Top + (100 + i * 150) * u, 914 * u, panel.Top + (228 + i * 150) * u);
            if (!Asset(canvas, "pillule", pill))
            {
                using var back = new SKPaint { Color = new SKColor(255, 255, 255, 90), IsAntialias = true };
                canvas.DrawRoundRect(pill, 40 * u, 40 * u, back);
            }
            if (_version / 2 == i)
            {
                using var rim = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5 * u };
                canvas.DrawRoundRect(pill, 40 * u, 40 * u, rim);
            }
            Asset(canvas, "rotomphone/pokedex/stamp_" + pairs[i][0], new SKRect(pill.Left + 30 * u, pill.MidY - 32 * u, pill.Left + 94 * u, pill.MidY + 32 * u));
            Asset(canvas, "rotomphone/pokedex/stamp_" + pairs[i][1], new SKRect(pill.Left + 102 * u, pill.MidY - 32 * u, pill.Left + 166 * u, pill.MidY + 32 * u));
            canvas.DrawText(names[i], pill.Left + 190 * u, pill.MidY + 14 * u, SKTextAlign.Left, Font(42 * u, true), Paint(SKColors.White, 0));
            var index = i * 2 + (_version & 1);
            _hot.Add(new Hotspot(pill, () => { _menu = false; SetVersion(index); }));
        }
        var exit = new SKRect(470 * u, bot(2256), 610 * u, bot(2413));
        _hot.Add(new Hotspot(exit, () => { _menu = false; InvalidateSurface(); }));
    }

    private void SetVersion(int index)
    {
        _version = index;
        _rows.Clear();
        _tables.Clear();
        InvalidateSurface();
    }

    private void RoundButton(SKCanvas canvas, SKRect rect, string asset, string glyph, Action action, string color)
    {
        if (!Asset(canvas, asset, rect))
        {
            using var back = new SKPaint { Color = SKColor.Parse(color), IsAntialias = true };
            using var rim = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = rect.Width * 0.06f };
            canvas.DrawCircle(rect.MidX, rect.MidY, rect.Width / 2f, back);
            canvas.DrawCircle(rect.MidX, rect.MidY, rect.Width / 2f, rim);
            canvas.DrawText(glyph, rect.MidX, rect.MidY + rect.Width * 0.18f, SKTextAlign.Center, Font(rect.Width * 0.55f, true), Paint(SKColors.White, 0));
        }
        _hot.Add(new Hotspot(rect, action));
    }

    private static SKPaint Paint(SKColor color, float size) => new() { Color = color, IsAntialias = true };
    // The app's own typeface (the one of the Figma), cached by size.
    private static readonly Dictionary<(int, SKTypeface), SKFont> Fonts = [];
    private static SKFont Font(float size, bool bold = false)
    {
        var face = RotomFont.Face;
        var key = ((int)MathF.Round(size * 2f), face);
        if (!Fonts.TryGetValue(key, out var font)) Fonts[key] = font = new SKFont(face, size);
        return font;
    }

    // ── Actions ──────────────────────────────────────────────────────────────

    private async Task HelpAsync()
    {
        if (Choose is null) return;
        var picked = await Choose("Légende", ["Comment ça marche", "Calques", "Décaler les zones"]);
        if (picked == "Décaler les zones") { _calibrate = true; Redraw(); }
        else if (picked == "Calques") await LayersAsync();
        else if (picked == "Comment ça marche" && Tell is not null)
            await Tell("Légende", "Les pointillés orange entourent les lieux ; chaque touffe d'herbe montre ses Pokémon.\nVS = dresseur, boule = objet, boule dorée = objet caché ; touche une icône pour les détails (calques dans la légende).\nTouche une zone pour ouvrir son tableau, touche un Pokémon du tableau pour le suivre.\nGlisse un tableau pour le déplacer, pince-le pour l'agrandir ou le réduire, double appui pour le fermer.\n\nCarte et données : pokemaps.net.");
    }

    private async Task SearchAsync()
    {
        if (Ask is null) return;
        var typed = (await Ask("Rechercher", "Nom du Pokémon"))?.Trim();
        if (string.IsNullOrEmpty(typed)) return;
        var found = Enumerable.Range(1, French.specieslist.Length - 1)
            .FirstOrDefault(i => string.Equals(French.specieslist[i], typed, StringComparison.OrdinalIgnoreCase));
        if (found == 0)
        {
            if (Tell is not null) await Tell("Rechercher", "Aucun Pokémon de ce nom.");
            return;
        }
        MainThread.BeginInvokeOnMainThread(() => { _species = found; _tables.Clear(); GoToFirst(true); InvalidateSurface(); });
    }

    private void StepSpecies(int step)
    {
        var next = _species + step;
        if (next < 1) next = 807;
        if (next > 807) next = 1;
        _species = next;
        _tables.Clear();
        GoToFirst();
        InvalidateSurface();
    }

    private void GoToFirst(bool openTable = false)
    {
        var first = Markers().OrderBy(a => a.Center.X).FirstOrDefault();
        if (first is null) return;
        CenterOn(first, 0.7f);
        if (openTable) OpenTable(first.Slug);
    }

    private void StepPlace(List<MapData.Area> markers, int step)
    {
        if (markers.Count == 0) return;
        var ordered = markers.OrderBy(a => a.Center.X).ToList();
        var current = _tables.Count > 0 ? ordered.FindIndex(a => a.Slug == _tables[^1].Slug) : -1;
        var next = ordered[((current + step) % ordered.Count + ordered.Count) % ordered.Count];
        CenterOn(next, 0.7f);
        OpenTable(next.Slug);
        InvalidateSurface();
    }

    // Turns the map back to north with a smooth movement; the compass follows, then fades 4 seconds later.
    private void StraightenMap()
    {
        if (_straightening) return;
        var from = _rotation % 360f;
        if (from > 180f) from -= 360f;
        if (from < -180f) from += 360f;
        _rotation = from;
        var start = Environment.TickCount64;
        _straightening = true;
        Dispatcher.StartTimer(TimeSpan.FromMilliseconds(16), () =>
        {
            var t = Math.Clamp((Environment.TickCount64 - start) / 450f, 0f, 1f);
            var eased = 1f - (1f - t) * (1f - t) * (1f - t);
            _rotation = from * (1f - eased);
            if (t >= 1f)
            {
                _rotation = 0f;
                _straightening = false;
                _compassUntil = Environment.TickCount64 + 4000;
                Dispatcher.StartTimer(TimeSpan.FromMilliseconds(50), () => { InvalidateSurface(); return Environment.TickCount64 < _compassUntil; });
                InvalidateSurface();
                return false;
            }
            InvalidateSurface();
            return true;
        });
    }

    private void ToggleZoom()
    {
        var w = (float)CanvasSize.Width;
        var h = (float)CanvasSize.Height;
        if (_zoomedIn)
        {
            _zoom = Fit(w, h);
            var b = MapBounds;
            _camX = b.Left + b.Width / 2f;
            _camY = b.Top + b.Height / 2f;
            _zoomedIn = false;
        }
        else
        {
            var target = _tables.Count > 0 ? _data?.Areas.FirstOrDefault(a => a.Slug == _tables[^1].Slug) : Markers().OrderBy(a => a.Center.X).FirstOrDefault();
            if (target is not null) CenterOn(target, 0.7f);
            else { _zoom *= 2f; _zoomedIn = true; }
        }
        InvalidateSurface();
    }

    // ── Touch ────────────────────────────────────────────────────────────────

    private Table? TableAt(SKPoint p)
    {
        for (var i = _tables.Count - 1; i >= 0; i--)
            if (_tables[i].Rect.Contains(p)) return _tables[i];
        return null;
    }

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        var w = (float)CanvasSize.Width;
        var h = (float)CanvasSize.Height;
        var p = e.Location;
        var now = Environment.TickCount64;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _pointers[e.Id] = p;
                if (_pointers.Count == 1)
                {
                    _downAt = p; _downTime = now; _moved = false; _tableMove = false;
                    _dragging = TableAt(p);
                }
                else _dragging = null;
                break;
            case SKTouchAction.Moved when _pointers.ContainsKey(e.Id):
                var before = _pointers[e.Id];
                if (_pointers.Count >= 2)
                {
                    var other = _pointers.First(kv => kv.Key != e.Id).Value;
                    var oldDist = Dist(before, other);
                    var newDist = Dist(p, other);
                    var onTable = TableAt(p);
                    if (onTable is not null && onTable == TableAt(other))
                    {
                        // Two fingers on a table: make that table bigger or smaller.
                        if (oldDist > 10) onTable.Scale = Math.Clamp(onTable.Scale * newDist / oldDist, 0.4f, 1.18f);
                    }
                    else
                    {
                        if (oldDist > 10 && newDist > 10) _zoom *= newDist / oldDist;
                        if (!_straightening)
                        {
                            var a0 = MathF.Atan2(before.Y - other.Y, before.X - other.X);
                            var a1 = MathF.Atan2(p.Y - other.Y, p.X - other.X);
                            _rotation += (a1 - a0) * 180f / MathF.PI;
                        }
                        _zoomedIn = _zoom > Fit(w, h) * 1.5f;
                    }
                    _moved = true;
                }
                else if (_dragging is { } table)
                {
                    if (_tableMove || Dist(p, _downAt) > 14 * _density) { _tableMove = true; table.X += p.X - before.X; table.Y += p.Y - before.Y; _moved = true; }
                }
                else
                {
                    var delta = Unrotate(p.X - before.X, p.Y - before.Y);
                    _camX -= delta.X / _zoom;
                    _camY -= delta.Y / _zoom;
                    if (Dist(p, _downAt) > 12 * _density) _moved = true;
                }
                _pointers[e.Id] = p;
                InvalidateSurface();
                break;
            case SKTouchAction.Released:
                if (_pointers.Remove(e.Id) && _pointers.Count == 0 && !_moved && now - _downTime < 400) Tap(p, now, w, h);
                _dragging = null;
                break;
            case SKTouchAction.Cancelled:
                _pointers.Remove(e.Id);
                _dragging = null;
                break;
        }
    }

    private void Tap(SKPoint p, long now, float w, float h)
    {
        var tableHit = TableAt(p);
        if (tableHit is not null && _lastTapTable == tableHit && now - _lastTap < 350)
        {
            _tables.Remove(tableHit);
            _lastTapTable = null;
            InvalidateSurface();
            return;
        }
        _lastTapTable = tableHit;
        _lastTap = now;
        for (var i = _hot.Count - 1; i >= 0; i--)
        {
            if (!_hot[i].Rect.Contains(p) || (_hot[i].Map && tableHit is not null)) continue;
            _hot[i].Action();
            return;
        }
        if (_data is null || tableHit is not null) return;
        // A tap on a zone of the map opens its table (the smallest zone under the finger).
        var world = ToWorld(p.X, p.Y, w, h);
        var hit = Markers().Where(a => PathOf(a).Contains(world.X - _dx, world.Y - _dy))
            .OrderBy(a => { PathOf(a).GetBounds(out var b); return b.Width * b.Height; }).FirstOrDefault();
        if (hit is not null) OpenTable(hit.Slug);
    }

    private static float Dist(SKPoint a, SKPoint b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
