using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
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

/// <summary>The map of one game region: zones and encounters read from the person's own extraction zip, plus the tiles of the picture.</summary>
public sealed class MapData
{
    public static string Scope = "gen7-alola";
    public static int Tile = 512, Cols = 16, Rows = 15;
    public static float Pxu => Tile; // one unit of the zone files = one large tile (pixel = unit * tile size)
    public static float Width => Cols * Tile;
    public static float Height => Rows * Tile;
    /// <summary>Picture levels from the smallest to the largest, and how many picture pixels each has per world unit.</summary>
    public static string[] Levels = ["small", "large"];
    public static float[] Density = [0.25f, 1f];

    /// <summary>A zone of the map: a named area (a whole route...) or one patch of grass with its own encounter table.</summary>
    public sealed record Area(string Slug, string Label, string Name, List<SKPoint[]> Polygons, SKPoint Center, string Location, string? EncKey, string[]? Methods = null)
    {
        public bool IsPatch => EncKey is not null || Methods is not null;
        /// <summary>Grass patches are kept in the data but not shown in the games where Pokémon appear by zone (Hoenn).</summary>
        public bool Locked => Methods is not null && LockPatches;
    }
    public static bool LockPatches => Scope == "gen3-hoenn";
    /// <summary>Something placed on the map: a trainer, an item, a shop... Objects at the same spot are stacked in <c>Also</c>.</summary>
    public sealed record Obj(string Kind, float X, float Y, string Label, string[] Versions, string Item, string Class, List<(string Species, string Form, int Level)> Party,
        List<(string Item, int Price, string Currency)> Sells, string[] Services, string[] Pokemon, string[] Awards, List<Obj> Also, string Sprite = "", float TileX = -1, float TileY = -1);
    public sealed record Enc(int Species, int Form, string Slug, string Method, int Min, int Max, int? Rate, Dictionary<string, int> Rates, int Time, string[] Callers, string[] Conditions, string[] Versions);
    /// <summary>Games that share one map and one table (Soleil + Lune...).</summary>
    public sealed record VGroup(string Name, string[] Keys);

    private static readonly string[][] Pairs =
    [
        ["red", "blue"], ["yellow"], ["gold", "silver"], ["crystal"], ["ruby", "sapphire"], ["emerald"], ["firered", "leafgreen"],
        ["diamond", "pearl"], ["platinum"], ["heartgold", "soulsilver"], ["black", "white"], ["black-2", "white-2"], ["x", "y"],
        ["omega-ruby", "alpha-sapphire"], ["sun", "moon"], ["ultra-sun", "ultra-moon"], ["lets-go-pikachu", "lets-go-eevee"],
        ["sword", "shield"], ["brilliant-diamond", "shining-pearl"], ["legends-arceus"], ["scarlet", "violet"],
    ];
    private static readonly Dictionary<string, (string Label, string Stamp)> Games = new()
    {
        ["red"] = ("Rouge", "rouge"), ["blue"] = ("Bleu", "bleu"), ["yellow"] = ("Jaune", "jaune"), ["green"] = ("Vert", "vert"),
        ["gold"] = ("Or", "or"), ["silver"] = ("Argent", "argent"), ["crystal"] = ("Cristal", "cristal"),
        ["ruby"] = ("Rubis", "rubis"), ["sapphire"] = ("Saphir", "saphir"), ["emerald"] = ("Émeraude", "emeraude"),
        ["firered"] = ("Rouge Feu", "rouge_feu"), ["leafgreen"] = ("Vert Feuille", "vert_feuille"),
        ["diamond"] = ("Diamant", "diamant"), ["pearl"] = ("Perle", "perle"), ["platinum"] = ("Platine", "platine"),
        ["heartgold"] = ("HeartGold", "heart_gold"), ["soulsilver"] = ("SoulSilver", "soul_silver"),
        ["black"] = ("Noir", "noir"), ["white"] = ("Blanc", "blanc"), ["black-2"] = ("Noir 2", "noir2"), ["white-2"] = ("Blanc 2", "blanc2"),
        ["x"] = ("X", "x"), ["y"] = ("Y", "y"), ["omega-ruby"] = ("Rubis Oméga", "rubis_omega"), ["alpha-sapphire"] = ("Saphir Alpha", "saphir_alpha"),
        ["sun"] = ("Soleil", "soleil"), ["moon"] = ("Lune", "lune"), ["ultra-sun"] = ("Ultra-Soleil", "ultra_soleil"), ["ultra-moon"] = ("Ultra-Lune", "ultra_lune"),
        ["lets-go-pikachu"] = ("Let's Go Pikachu", "letsgo_pikachu"), ["lets-go-eevee"] = ("Let's Go Évoli", "letsgo_evolie"),
        ["sword"] = ("Épée", "epee"), ["shield"] = ("Bouclier", "bouclier"),
        ["brilliant-diamond"] = ("Diamant Étincelant", "diamant_etincelant"), ["shining-pearl"] = ("Perle Scintillante", "perle_scintillante"),
        ["legends-arceus"] = ("Légendes Arceus", "legends_arceus"), ["scarlet"] = ("Écarlate", "ecarlate"), ["violet"] = ("Violet", "violet"),
    };
    private static readonly Dictionary<string, string> Regions = new()
    {
        ["gen1-kanto"] = "Kanto (Rouge, Bleu, Jaune)", ["gen2-johto"] = "Johto (Or, Argent, Cristal)", ["gen3-hoenn"] = "Hoenn (Rubis, Saphir, Émeraude)",
        ["gen3-kanto"] = "Kanto (Rouge Feu, Vert Feuille)", ["gen3-orre"] = "Orre", ["gen3-sevii"] = "Îles Sevii", ["gen4-johto"] = "Johto (HeartGold, SoulSilver)",
        ["gen4-sinnoh"] = "Sinnoh (Diamant, Perle, Platine)", ["gen5-unova"] = "Unys", ["gen6-kalos"] = "Kalos", ["gen7-alola"] = "Alola",
        ["gen8-galar"] = "Galar", ["gen8-hisui"] = "Hisui", ["gen8-sinnoh"] = "Sinnoh (Diamant Étincelant, Perle Scintillante)",
        ["gen9-blueberry"] = "Myrtille", ["gen9-kitakami"] = "Kitakami", ["gen9-lumiose"] = "Illumis", ["gen9-paldea"] = "Paldea",
    };
    public static string RegionLabel(string scope) => Regions.GetValueOrDefault(scope, scope);
    public static string GameLabel(string key) => Games.TryGetValue(key, out var g) ? g.Label : key;
    public static string StampOf(string key) => "rotomphone/pokedex/stamp_" + (Games.TryGetValue(key, out var g) ? g.Stamp : key.Replace('-', '_'));

    // Interiors (buildings, caves, floors): plans, the doors between them and the doors to the map.
    public sealed record Placement(string InteriorId, int Row, int Col, string Asset);
    public sealed record IntLevel(string Label, string Slug, int Rows, int Cols, List<Placement> Placements);
    public sealed record Instance(string Id, string Label, string MapId, List<IntLevel> Levels);
    public sealed record Side(string Kind, string InteriorId, List<SKPoint> Cells);
    public sealed record Link(string Instance, Side A, Side B);
    public sealed record AssetInfo(string Image, int W, int H);
    public sealed record IntHab(string Map, string Level, string[] Methods, List<SKPoint[]> Polys);
    public List<Instance> Instances { get; } = [];
    public Dictionary<string, AssetInfo> InteriorAssets { get; } = [];
    public List<Link> Links { get; } = [];
    public List<(string Map, string Level, Obj O)> InteriorObjects { get; } = [];
    public List<IntHab> InteriorHabs { get; } = [];

    /// <summary>The links (doors) that start at this tile of the map.</summary>
    public Link? DoorAt(float tileX, float tileY)
    {
        foreach (var l in Links)
        {
            if (l.A.Kind == "overworld" && l.A.Cells.Any(c => MathF.Abs(c.X - tileX) <= 1.01f && MathF.Abs(c.Y - tileY) <= 1.6f)) return l;
        }
        return null;
    }

    public IEnumerable<Enc> RowsAt(string location, int group)
    {
        if (!_byLocation.TryGetValue(location, out var list) || group < 0 || group >= Groups.Count) return [];
        var keys = Groups[group].Keys;
        var rows = new List<Enc>();
        foreach (var e in list)
        {
            var v = keys.Where(k => e.Versions.Contains(k)).ToArray();
            if (v.Length > 0) rows.Add(e with { Versions = v });
        }
        return rows;
    }

    public IEnumerable<Area> Habitats(string location) => Areas.Where(a => a.Methods is not null && a.Location == location);

    public List<VGroup> Groups { get; private set; } = [];
    public List<Area> Areas { get; } = [];
    public List<Obj> Objects { get; } = [];
    private readonly Dictionary<string, List<Enc>> _byLocation = [];
    private readonly Dictionary<string, List<Enc>> _floor = [];
    private readonly HashSet<string> _patchLocations = [];
    private readonly Dictionary<(string Location, int Species), string> _exclusive = [];
    private readonly Dictionary<string, Area> _bySlug = [];

    public static string Root => Path.Combine(FileSystem.AppDataDirectory, "maps");
    public static string Dir => Path.Combine(Root, Scope);
    private static MapData? _cached;
    private static string? _cachedScope;

    private static readonly string[] WalkLike = ["Walk", "Wild Encounter", "SOS Encounter"];

    /// <summary>Index of the group that holds this game (0 if unknown).</summary>
    public int GroupOf(string? key)
    {
        if (key is null) return 0;
        var i = Groups.FindIndex(g => g.Keys.Contains(key));
        return i < 0 ? 0 : i;
    }

    /// <summary>The encounters of a zone in one group of games; each row lists the games of the group that really have it.</summary>
    public IEnumerable<Enc> For(string slug, int group)
    {
        if (!_bySlug.TryGetValue(slug, out var area) || group < 0 || group >= Groups.Count) return [];
        var keys = Groups[group].Keys;
        if (area.EncKey is not null)
        {
            // The grass patches come from the Ultra Moon game files (Ultra Sun is given the same tables).
            if (!_floor.TryGetValue(area.EncKey, out var floor)) return [];
            var result = new List<Enc>();
            foreach (var e in floor)
            {
                var v = keys.Where(k => (e.Versions.Contains(k) || (k == "ultra-sun" && e.Versions.Contains("ultra-moon")))
                    && !(_exclusive.TryGetValue((area.Location, e.Species), out var only) && only != k)).ToArray();
                if (v.Length > 0) result.Add(e with { Versions = v });
            }
            return result;
        }
        if (!_byLocation.TryGetValue(area.Location, out var list)) return [];
        var hasPatches = keys.Any(k => k.StartsWith("ultra-", StringComparison.Ordinal)) && _patchLocations.Contains(area.Location);
        var rows = new List<Enc>();
        foreach (var e in list)
        {
            if (area.Methods is not null && !area.Methods.Contains(e.Method)) continue;
            if (hasPatches && WalkLike.Contains(e.Method)) continue;
            var v = keys.Where(k => e.Versions.Contains(k)).ToArray();
            if (v.Length == 0) continue;
            rows.Add(e with { Rate = e.Rates.TryGetValue(v[0], out var r) ? r : e.Rate, Versions = v });
        }
        return rows;
    }

    private static string Slugify(string name) => name.ToLowerInvariant();

    // ── Which maps are on the phone ─────────────────────────────────────────

    public static List<string> InstalledScopes()
    {
        var list = new List<string>();
        try
        {
            if (Directory.Exists(Root))
                foreach (var d in Directory.EnumerateDirectories(Root))
                    if (File.Exists(Path.Combine(d, "imported.txt")) && File.Exists(Path.Combine(d, "manifest.json")) && File.Exists(Path.Combine(d, "areas.json"))) list.Add(Path.GetFileName(d));
        }
        catch { /* none */ }
        list.Sort(StringComparer.Ordinal);
        return list;
    }

    public static string[] VersionsOf(string scope)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, scope, "manifest.json")));
            return [.. doc.RootElement.GetProperty("versions").EnumerateArray().Select(v => v.GetString() ?? "")];
        }
        catch { return []; }
    }

    /// <summary>Reads the sizes of the picture (tile size, number of tiles, resolutions) from the manifest the extractor wrote.</summary>
    public static void Use(string scope)
    {
        Scope = scope;
        Bounds = null;
        _cached = null;
        Loaded.Clear();
        Loading.Clear();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "manifest.json")));
            var grid = doc.RootElement.GetProperty("grid");
            var sizes = grid.GetProperty("tileSizes").EnumerateObject().Select(p => (p.Name, Size: p.Value.GetInt32())).OrderBy(p => p.Size).ToList();
            var present = new HashSet<string>();
            if (grid.TryGetProperty("levels", out var lv))
                foreach (var l in lv.EnumerateArray()) present.Add(l.GetProperty("name").GetString() ?? "");
            var usable = sizes.Where(p => present.Count == 0 || present.Contains(p.Name)).ToList();
            if (usable.Count == 0) usable = sizes;
            Levels = [.. usable.Select(p => p.Name)];
            Tile = usable[^1].Size;
            Density = [.. usable.Select(p => p.Size / (float)Tile)];
            var cols = grid.GetProperty("cols").GetInt32();
            var rows = grid.GetProperty("rows").GetInt32();
            if (doc.RootElement.TryGetProperty("bounds", out var b) && b.ValueKind == JsonValueKind.Object)
            {
                cols = b.GetProperty("max_col").GetInt32() + 1;
                rows = b.GetProperty("max_row").GetInt32() + 1;
            }
            Cols = cols;
            Rows = rows;
        }
        catch { /* the defaults (Alola) stay */ }
    }

    public static async Task<MapData> LoadAsync()
    {
        if (_cached is not null && _cachedScope == Scope) return _cached;
        async Task<string> Read(string name)
        {
            var path = Path.Combine(Dir, name);
            return File.Exists(path) ? await File.ReadAllTextAsync(path) : "";
        }
        var areasText = await Read("areas.json");
        var coarseText = await Read("coarseAreas.json");
        var encountersText = await Read("areaEncounters.json");
        var floorText = await Read("floorEncounters.json");
        var objectsText = await Read("objects.json");
        if (areasText.Length == 0 || encountersText.Length == 0) throw new InvalidDataException("la carte n'est pas importée");

        var french = await FrenchNamesAsync();
        var data = new MapData();
        string[] manifestVersions = VersionsOf(Scope);
        using (var doc = JsonDocument.Parse(areasText))
        {
            var oldStyle = !doc.RootElement.EnumerateArray().Any(a => a.TryGetProperty("type", out var t) && t.GetString() == "AREA");
            foreach (var a in doc.RootElement.EnumerateArray()) data.AddZone(a, french, oldStyle, false);
        }
        // The older games only have patches: their named places (routes, cities, caves) come from the coarse table.
        if (coarseText.Length > 0 && !data.Areas.Any(a => !a.IsPatch))
        {
            using var doc = JsonDocument.Parse(coarseText);
            foreach (var a in doc.RootElement.EnumerateArray()) data.AddZone(a, french, false, true);
        }
        using (var doc = JsonDocument.Parse(encountersText))
        {
            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                var list = new List<Enc>();
                foreach (var e in entry.Value.EnumerateArray()) list.Add(ReadEnc(e));
                data._byLocation[entry.Name] = list;
                foreach (var g in list.GroupBy(e => e.Species))
                {
                    var sun = g.Any(e => e.Versions.Contains("ultra-sun"));
                    var moon = g.Any(e => e.Versions.Contains("ultra-moon"));
                    if (sun != moon) data._exclusive[(entry.Name, g.Key)] = sun ? "ultra-sun" : "ultra-moon";
                }
            }
        }
        if (floorText.Length > 0)
        {
            using var doc = JsonDocument.Parse(floorText);
            foreach (var entry in doc.RootElement.EnumerateObject())
            {
                if (!data.Areas.Any(a => a.EncKey == entry.Name)) continue;
                var list = new List<Enc>();
                foreach (var e in entry.Value.EnumerateArray()) list.Add(ReadEnc(e));
                data._floor[entry.Name] = list;
            }
        }
        if (objectsText.Length > 0)
        {
            try
            {
                using var doc = JsonDocument.Parse(objectsText);
                foreach (var o in doc.RootElement.GetProperty("objects").EnumerateArray())
                {
                    // Objects inside buildings and caves use the plan of the interior, not the map: they wait for the interiors.
                    if (o.TryGetProperty("interiorId", out var iid) && o.TryGetProperty("levelId", out var lid))
                    {
                        data.InteriorObjects.Add((iid.GetString() ?? "", lid.GetString() ?? "", ReadObj(o)));
                        continue;
                    }
                    data.Objects.Add(ReadObj(o));
                }
            }
            catch { /* no objects */ }
        }
        data.LoadInteriors();
        var keys = manifestVersions.Length > 0 ? manifestVersions
            : [.. data._byLocation.Values.SelectMany(l => l).SelectMany(e => e.Versions).Distinct()];
        data.Groups = BuildGroups(keys);
        _cachedScope = Scope;
        return _cached = data;
    }

    private static string? ExtraFile(string part)
    {
        var folder = Path.Combine(Dir, "extra");
        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*" + part + "*.json").FirstOrDefault() : null;
    }

    private void LoadInteriors()
    {
        try
        {
            if (ExtraFile("interiorConnections") is { } path)
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                foreach (var a in root.GetProperty("assets").EnumerateArray())
                    InteriorAssets[a.GetProperty("slug").GetString() ?? ""] = new AssetInfo(a.GetProperty("image").GetString() ?? "", a.GetProperty("width").GetInt32(), a.GetProperty("height").GetInt32());
                foreach (var i in root.GetProperty("instances").EnumerateArray())
                {
                    var levels = new List<IntLevel>();
                    foreach (var l in i.GetProperty("levels").EnumerateArray())
                    {
                        var places = new List<Placement>();
                        foreach (var pl in l.GetProperty("placements").EnumerateArray())
                            places.Add(new Placement(pl.GetProperty("interiorId").GetString() ?? "", pl.GetProperty("row").GetInt32(), pl.GetProperty("col").GetInt32(), pl.TryGetProperty("assetSlug", out var asg) ? asg.GetString() ?? "" : ""));
                        levels.Add(new IntLevel(l.TryGetProperty("label", out var lb) ? lb.GetString() ?? "" : "", l.TryGetProperty("slug", out var sl) ? sl.GetString() ?? "" : "",
                            Math.Max(1, l.GetProperty("rows").GetInt32()), Math.Max(1, l.GetProperty("cols").GetInt32()), places));
                    }
                    Instances.Add(new Instance(i.GetProperty("id").GetString() ?? "", i.TryGetProperty("label", out var il) ? il.GetString() ?? "" : "",
                        i.TryGetProperty("interiorMapId", out var im) && im.ValueKind == JsonValueKind.String ? im.GetString() ?? "" : "", levels));
                }
                Side ReadSide(JsonElement e)
                {
                    var surface = e.GetProperty("surface");
                    var cells = new List<SKPoint>();
                    if (e.TryGetProperty("region", out var region) && region.TryGetProperty("cells", out var cs))
                        foreach (var c in cs.EnumerateArray()) cells.Add(new SKPoint(c[0].GetSingle(), c[1].GetSingle()));
                    return new Side(surface.GetProperty("kind").GetString() ?? "", surface.TryGetProperty("interiorId", out var ii) ? ii.GetString() ?? "" : "", cells);
                }
                foreach (var c in root.GetProperty("connections").EnumerateArray())
                    Links.Add(new Link(c.GetProperty("instanceId").GetString() ?? "", ReadSide(c.GetProperty("a")), ReadSide(c.GetProperty("b"))));
            }
            if (ExtraFile("interiorHabitats") is { } hp)
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(hp));
                foreach (var h in doc.RootElement.GetProperty("habitats").EnumerateArray())
                {
                    var polys = new List<SKPoint[]>();
                    foreach (var poly in h.GetProperty("polygons").EnumerateArray())
                        polys.Add([.. poly.EnumerateArray().Select(q => new SKPoint(q[0].GetSingle(), q[1].GetSingle()))]);
                    var methods = h.TryGetProperty("methods", out var mm) ? mm.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : [];
                    InteriorHabs.Add(new IntHab(h.GetProperty("interiorId").GetString() ?? "", h.GetProperty("levelId").GetString() ?? "", methods, polys));
                }
            }
        }
        catch { /* no interiors for this map */ }
    }

    private static List<VGroup> BuildGroups(string[] keys)
    {
        var groups = new List<VGroup>();
        var used = new HashSet<string>();
        foreach (var pair in Pairs)
        {
            var have = pair.Where(keys.Contains).ToArray();
            if (have.Length == 0) continue;
            foreach (var k in have) used.Add(k);
            groups.Add(new VGroup(string.Join(" / ", have.Select(GameLabel)), have));
        }
        foreach (var k in keys.Where(k => !used.Contains(k))) groups.Add(new VGroup(GameLabel(k), [k]));
        if (groups.Count == 0) groups.Add(new VGroup("", []));
        return groups;
    }

    private void AddZone(JsonElement a, Dictionary<string, string> french, bool oldStyle, bool coarse)
    {
        var type = a.TryGetProperty("type", out var t) ? t.GetString() : "";
        var encKey = a.TryGetProperty("encounterAreaSlug", out var ek) && ek.ValueKind == JsonValueKind.String ? ek.GetString() : null;
        string[]? methods = null;
        if (oldStyle && type == "HABITAT" && a.TryGetProperty("methods", out var mm) && mm.ValueKind == JsonValueKind.Array)
            methods = [.. mm.EnumerateArray().Select(x => x.GetString() ?? "")];
        // Named places, grass patches with their own table, and (older games) habitats that list the ways of meeting Pokémon there.
        var named = coarse || (type != "HABITAT" && encKey is null);
        if (!(named || encKey is not null || methods is not null)) return;
        if (!a.TryGetProperty("shape", out var shape) || !shape.TryGetProperty("polygons", out var polys)) return;
        var list = new List<SKPoint[]>();
        foreach (var poly in polys.EnumerateArray())
            list.Add([.. poly.EnumerateArray().Select(p => new SKPoint(p[0].GetSingle() * Pxu, p[1].GetSingle() * Pxu))]);
        if (list.Count == 0 || list[0].Length == 0) return;
        var slug = a.GetProperty("slug").GetString() ?? "";
        if (_bySlug.ContainsKey(slug)) return;
        var label = a.TryGetProperty("label", out var l) ? l.GetString() ?? slug : slug;
        var location = a.TryGetProperty("locationSlug", out var ls) && ls.ValueKind == JsonValueKind.String ? ls.GetString() ?? slug : slug.Split("--")[0];
        var name = french.GetValueOrDefault(location) ?? label;
        var pts = list[0];
        var area = new Area(slug, label, name, list, new SKPoint(pts.Average(p => p.X), pts.Average(p => p.Y)), location, encKey, methods);
        Areas.Add(area);
        _bySlug[slug] = area;
        if (encKey is not null) _patchLocations.Add(location);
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
            sells, [.. services], Strings(e, "pokemon"), [.. awards], also, Text(e, "spriteId"),
            e.TryGetProperty("tileX", out var tx) && tx.ValueKind == JsonValueKind.Number ? tx.GetSingle() : -1f,
            e.TryGetProperty("tileY", out var ty) && ty.ValueKind == JsonValueKind.Number ? ty.GetSingle() : -1f);
    }

    private static Enc ReadEnc(JsonElement e)
    {
        string[] Strings(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? [.. v.EnumerateArray().Select(x => x.GetString() ?? "")] : [];
        int? Number(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (int)Math.Round(v.GetDouble()) : null;
        var regional = e.TryGetProperty("regionalForm", out var rf) && rf.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(rf.GetString());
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

    // French names of the places: the extractor's own table first, then the PokeAPI database already in the app (Alola).
    private static async Task<Dictionary<string, string>> FrenchNamesAsync()
    {
        var names = new Dictionary<string, string>();
        try
        {
            var path = Path.Combine(Dir, "names_fr.json");
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(path));
                if (doc.RootElement.TryGetProperty("locations", out var locations))
                    foreach (var p in locations.EnumerateObject()) names[p.Name] = p.Value.GetString() ?? "";
            }
        }
        catch { /* English names stay */ }
        if (Scope == "gen7-alola")
        {
            try
            {
                await using var stream = await FileSystem.OpenAppPackageFileAsync("encounters/alola.json");
                using var doc = await JsonDocument.ParseAsync(stream);
                foreach (var l in doc.RootElement.GetProperty("locations").EnumerateArray())
                    names[l.GetProperty("id").GetString() ?? ""] = l.GetProperty("name").GetString() ?? "";
            }
            catch { /* English names stay */ }
        }
        return names;
    }

    // ── Tiles ────────────────────────────────────────────────────────────────

    private static readonly Dictionary<(int, int, int), SKImage?> Loaded = [];
    private static readonly HashSet<(int, int, int)> Loading = [];
    public static RectF? Bounds;

    private static string TilePath(int level, int r, int c, string ext) => Path.Combine(Dir, "tiles", Levels[level], $"{r:000}_{c:000}.{ext}");

    /// <summary>The tile picture if it is already in memory; otherwise null and it is read from disk in the background.</summary>
    public static SKImage? Tile_(int level, int r, int c, Action changed)
    {
        var key = (level, r, c);
        if (Loaded.TryGetValue(key, out var bitmap)) return bitmap;
        if (Loading.Add(key))
        {
            var scope = Scope;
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
                    if (scope != Scope) return;
                    if (decoded is not null || exists)
                    {
                        // Keep about 100 MB of the biggest pictures in memory.
                        var top = Levels.Length - 1;
                        var most = Math.Max(12, 100_000_000 / Math.Max(1, Tile * Tile * 4));
                        if (level == top && Loaded.Count(k => k.Key.Item1 == top) > most) { foreach (var k in Loaded.Keys.Where(k => k.Item1 == top).Take(most / 3).ToList()) Loaded.Remove(k); }
                        Loaded[key] = decoded;
                        changed();
                    }
                });
            });
        }
        return null;
    }

    private static readonly Dictionary<string, string> ImportNames = new()
    {
        ["data/areas.json"] = "areas.json", ["data/coarseAreas.json"] = "coarseAreas.json", ["data/areaEncounters.json"] = "areaEncounters.json",
        ["data/floorEncounters.json"] = "floorEncounters.json", ["data/objects.json"] = "objects.json", ["names_fr.json"] = "names_fr.json",
        ["manifest.json"] = "manifest.json",
    };

    /// <summary>Reads a zip made by the extractor (pick it from the phone) and keeps everything in the app's own folder. Returns the map's code.</summary>
    public static async Task<string?> ImportAsync(Action<string>? progress = null)
    {
        var zipType = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            [DevicePlatform.Android] = ["application/zip", "application/x-zip-compressed", "application/octet-stream"],
            [DevicePlatform.WinUI] = [".zip"],
            [DevicePlatform.iOS] = ["public.zip-archive"],
            [DevicePlatform.MacCatalyst] = ["public.zip-archive"],
        });
        var file = await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Choisis le zip d'une carte", FileTypes = zipType });
        if (file is null) return null;
        await using var stream = await file.OpenReadAsync();
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var names = zip.Entries.Select(e => (Entry: e, Name: e.FullName.Replace('\\', '/'))).ToList();
        var rootName = names.Select(n => n.Name).FirstOrDefault(n => n.EndsWith("manifest.json", StringComparison.Ordinal));
        if (rootName is null || !names.Any(n => n.Name.EndsWith("data/areas.json", StringComparison.Ordinal))) throw new InvalidDataException("Ce zip ne contient pas une carte extraite.");
        var prefix = rootName[..^"manifest.json".Length];
        string scope;
        using (var reader = new StreamReader(names.First(n => n.Name == rootName).Entry.Open()))
        using (var doc = JsonDocument.Parse(await reader.ReadToEndAsync())) scope = doc.RootElement.GetProperty("scope").GetString() ?? "";
        if (!Regex.IsMatch(scope, @"^[a-z0-9\-]+$")) throw new InvalidDataException("Zip sans nom de carte.");
        Scope = scope;
        Directory.CreateDirectory(Dir);
        var tile = new Regex(@"^tiles/([a-z]+)/(\d{3}_\d{3}\.(?:webp|png))$");
        var picture = new Regex(@"^(sprites|sprites_ow|icons/items|icons/items_site)/([\w\-]+\.(?:png|webp|gif))$");
        var extra = new Regex(@"^data/extra/([\w\.\-]+\.json)$");
        var interior = new Regex(@"^interiors/([\w\-/\.]+\.(?:png|webp))$");
        var count = 0;
        foreach (var (entry, full) in names)
        {
            if (!full.StartsWith(prefix, StringComparison.Ordinal) || entry.Length == 0) continue;
            var rel = full[prefix.Length..];
            string? target = null;
            if (ImportNames.TryGetValue(rel, out var fixedName)) target = Path.Combine(Dir, fixedName);
            else if (tile.Match(rel) is { Success: true } t) target = Path.Combine(Dir, "tiles", t.Groups[1].Value, t.Groups[2].Value);
            else if (picture.Match(rel) is { Success: true } pm) target = Path.Combine(Dir, pm.Groups[1].Value.Replace('/', Path.DirectorySeparatorChar), pm.Groups[2].Value);
            else if (extra.Match(rel) is { Success: true } xm) target = Path.Combine(Dir, "extra", xm.Groups[1].Value);
            else if (interior.Match(rel) is { Success: true } im && !im.Groups[1].Value.Contains("..", StringComparison.Ordinal))
                target = Path.Combine(Dir, "interiors", im.Groups[1].Value.Replace('/', Path.DirectorySeparatorChar));
            if (target is null) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using (var source = entry.Open())
            await using (var output = File.Create(target)) await source.CopyToAsync(output);
            count++;
            if (count % 200 == 0) progress?.Invoke($"{count} fichiers…");
        }
        Use(scope);
        // The cells that have no picture (open sea) are marked so that nothing ever looks for them.
        for (var level = 0; level < Levels.Length; level++)
        {
            Directory.CreateDirectory(Path.Combine(Dir, "tiles", Levels[level]));
            for (var r = 0; r < Rows; r++)
                for (var c = 0; c < Cols; c++)
                    if (!new[] { "webp", "png", "none" }.Any(e => File.Exists(TilePath(level, r, c, e)))) await File.WriteAllBytesAsync(TilePath(level, r, c, "none"), []);
        }
        await File.WriteAllTextAsync(Path.Combine(Dir, "imported.txt"), DateTime.UtcNow.ToString("O"));
        _cached = null;
        return scope;
    }

    /// <summary>The part of the world that has tiles: the camera never goes outside it.</summary>
    public static void RefreshBounds()
    {
        int minR = int.MaxValue, minC = int.MaxValue, maxR = -1, maxC = -1;
        var folder = Path.Combine(Dir, "tiles", Levels[0]);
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
    private sealed record Line(int Species, int Form, int Min, int Max, int? Any, int? Day, int? Night, string Cond, List<(int Species, int Form)> Intr, string[] Ver);
    private sealed record Group(string Method, int Min, int Max, bool HasTime, List<Line> Lines);

    private readonly ISpriteService _sprites;
    private readonly bool _fromDex;
    private MapData? _data;
    private string? _error;
    private int _version;
    private readonly string? _versionKey;
    private bool _rotateFree;
    private int _species, _form;
    private bool _search;
    private float _scroll;
    private string? _focusSlug;
    private HashSet<(int, int)>? _avail;
    private const float MaxZoom = 5f;
    private float _camX, _camY, _zoom, _rotation;
    private bool _zoomedIn, _menu, _calibrate, _started, _straightening;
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
    private int _layers = 2 | 4 | 8;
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
        _versionKey = version;
        try { _layers = Preferences.Default.Get("maps_layers2", _layers); } catch { /* defaults */ }
        _ = RotomFont.WarmAsync().ContinueWith(_ => Redraw());
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
        _ = LoadAsync();
    }

    private void Redraw() => MainThread.BeginInvokeOnMainThread(InvalidateSurface);

    private async Task LoadAsync()
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                var scopes = MapData.InstalledScopes();
                if (scopes.Count == 0)
                {
                    _error = "Aucune carte importée.";
                    Redraw();
                    await Task.Yield();
                    await OfferImportAsync();
                    scopes = MapData.InstalledScopes();
                }
                if (scopes.Count == 0) { _error = "Aucune carte importée : rouvre l'écran pour importer un zip."; Redraw(); return; }
                var scope = await ChooseScopeAsync(scopes);
                await OpenScopeAsync(scope);
                _error = null;
                return;
            }
            catch (Exception ex)
            {
                _error = "Carte indisponible : " + ex.Message;
                Redraw();
                if (attempt == 0) { await Task.Yield(); await OfferImportAsync(); }
            }
        }
    }

    // The map that holds the game asked for; otherwise the last one opened; otherwise the person picks.
    private async Task<string> ChooseScopeAsync(List<string> scopes)
    {
        if (_versionKey is not null)
            foreach (var sc in scopes) if (MapData.VersionsOf(sc).Contains(_versionKey)) return sc;
        string last = "";
        try { last = Preferences.Default.Get("maps_scope", ""); } catch { /* none */ }
        if (scopes.Count == 1) return scopes[0];
        if (_versionKey is null && scopes.Contains(last)) return last;
        if (Choose is not null)
        {
            var labels = scopes.Select(MapData.RegionLabel).ToArray();
            var pick = await Choose("Quelle carte ?", labels);
            var i = pick is null ? -1 : Array.IndexOf(labels, pick);
            if (i >= 0) return scopes[i];
        }
        return scopes.Contains(last) ? last : scopes[0];
    }

    private async Task OpenScopeAsync(string scope)
    {
        MapData.Use(scope);
        try { Preferences.Default.Set("maps_scope", scope); } catch { /* not kept */ }
        _data = null;
        _rows.Clear(); _spots.Clear(); _paths.Clear(); _tables.Clear();
        _avail = null; _focusSlug = null; _in = null;
        _regionSpots.Clear(); _pictures.Clear(); _plans.Clear();
        _dx = _dy = 0f;
        try
        {
            var suffix = scope == "gen7-alola" ? "" : "_" + scope;
            _dx = Preferences.Default.Get("maps_dx" + suffix, 0f);
            _dy = Preferences.Default.Get("maps_dy" + suffix, 0f);
        }
        catch { /* defaults */ }
        _data = await MapData.LoadAsync();
        _version = _data.GroupOf(_versionKey);
        if (_species > 0 && _form == 0 && !Available().Contains((_species, 0)) && Available().Contains((_species, 1))) _form = 1;
        MapData.RefreshBounds();
        _started = false;
        Redraw();
    }

    // The maps come from the person's own zips (kept forever, work offline).
    private async Task OfferImportAsync()
    {
        if (Choose is null || Tell is null) return;
        var pick = await Choose("Cartes hors ligne", ["Importer un zip d'extraction"]);
        if (pick is null) return;
        await ImportMapAsync();
    }

    private async Task ImportMapAsync()
    {
        if (Tell is null) return;
        try
        {
            var scope = await MapData.ImportAsync();
            if (scope is not null)
            {
                await Tell("Carte", MapData.RegionLabel(scope) + " importée. Elle marche maintenant sans internet.");
                if (_data is not null) await OpenScopeAsync(scope);
            }
        }
        catch (Exception ex)
        {
            await Tell("Carte", "Import impossible : " + ex.Message);
        }
    }

    // ── Camera ───────────────────────────────────────────────────────────────

    private RectF MapBounds => _in?.Bounds ?? MapData.Bounds ?? new RectF(0, 0, MapData.Width, MapData.Height);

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
        return [.. _data.Areas.Where(a => !a.Locked).Where(a =>
        {
            var rows = Rows(a.Slug);
            return _species == 0 ? rows.Count > 0 : rows.Any(r => r.Species == _species && r.Form == _form);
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
        _zoom = Math.Clamp(_zoom, Fit(w, h), Math.Max(Fit(w, h), MaxZoom));
        ClampCamera(w, h);
        if (_in is not null) { DrawInside(canvas, w, h); return; }

        // Tiles.
        canvas.Save();
        canvas.Translate(w / 2f, h / 2f);
        canvas.RotateDegrees(_rotation);
        canvas.Scale(_zoom);
        canvas.Translate(-_camX, -_camY);
        // The smallest picture that still has a pixel for every screen pixel; the pixels stay sharp when they are enlarged.
        var top = MapData.Levels.Length - 1;
        var level = top;
        for (var i = 0; i < MapData.Levels.Length; i++)
            if (MapData.Density[i] >= _zoom * 0.95f) { level = i; break; }
        var enlarged = _zoom > MapData.Density[level] * 1.02f;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var (cx, cy) in new[] { (0f, 0f), (w, 0f), (0f, h), (w, h) })
        {
            var p = ToWorld(cx, cy, w, h);
            minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X); minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y);
        }
        int c0 = Math.Max(0, (int)(minX / MapData.Tile)), c1 = Math.Min(MapData.Cols - 1, (int)(maxX / MapData.Tile));
        int r0 = Math.Max(0, (int)(minY / MapData.Tile)), r1 = Math.Min(MapData.Rows - 1, (int)(maxY / MapData.Tile));
        var sampling = enlarged ? new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None) : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        for (var r = r0; r <= r1; r++)
            for (var c = c0; c <= c1; c++)
            {
                SKImage? tile = null;
                for (var l = level; l >= 0 && tile is null; l--) tile = MapData.Tile_(l, r, c, Redraw);
                if (tile is not null) canvas.DrawImage(tile, new SKRect(c * MapData.Tile - 0.4f, r * MapData.Tile - 0.4f, (c + 1) * MapData.Tile + 0.4f, (r + 1) * MapData.Tile + 0.4f), sampling);
            }

        // Zones: no border until a zone is touched; the touched ones get a white dashed border and a light fill, like on pokemaps.
        var markers = Markers();
        var selected = SelectedSlugs();
        canvas.Translate(_dx, _dy);
        var px = _density / _zoom;
        using var haze = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = new SKColor(255, 255, 255, 70) };
        using var shade = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4.2f * px, Color = new SKColor(0, 0, 0, 70), StrokeJoin = SKStrokeJoin.Round };
        using var dash = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.6f * px, Color = SKColors.White, StrokeJoin = SKStrokeJoin.Round,
            PathEffect = SKPathEffect.CreateDash([30f, 18f], 0),
        };
        foreach (var area in _data.Areas.Where(a => !a.Locked && selected.Contains(a.Slug)))
        {
            var path = PathOf(area);
            canvas.DrawPath(path, haze);
            canvas.DrawPath(path, shade);
            canvas.DrawPath(path, dash);
        }
        canvas.Restore();

        // Pokémon only appear on the touched zones, unless the Pokémon layer (filters) or a search asks for all of them.
        var shown = (_layers & LayerPokemon) != 0 || _species > 0 ? markers : [.. markers.Where(a => selected.Contains(a.Slug))];
        DrawSprites(canvas, shown, w, h);
        DrawObjects(canvas, w, h);
        foreach (var table in _tables) DrawTable(canvas, table, w, h);
        DrawInterface(canvas, w, h, markers);
        if (_calibrate) DrawCalibration(canvas, w, h);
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
            try { var suffix = MapData.Scope == "gen7-alola" ? "" : "_" + MapData.Scope; Preferences.Default.Set("maps_dx" + suffix, _dx); Preferences.Default.Set("maps_dy" + suffix, _dy); } catch { /* not kept */ }
            Redraw();
        });
    }

    // ── Pokémon of every zone, all at once ───────────────────────────────────

    // ── Where the Pokémon sit ────────────────────────────────────────────────

    private sealed record Spawn(int Species, int Form, SKPoint P, bool Static);
    private readonly Dictionary<string, SKPoint[]> _regionSpots = [];

    private static bool IsStatic(string method) => method.StartsWith("Static", StringComparison.Ordinal);

    // Points spread over a region (each one the farthest from the ones before), so the first of them are always well apart.
    private SKPoint[] RegionSpots(string key, List<SKPath> paths)
    {
        if (_regionSpots.TryGetValue(key, out var cached)) return cached;
        var candidates = new List<SKPoint>();
        foreach (var path in paths)
        {
            path.GetBounds(out var b);
            var step = Math.Max(Math.Max(b.Width, b.Height) / 24f, 6f);
            for (var y = b.Top + step / 2f; y < b.Bottom; y += step)
                for (var x = b.Left + step / 2f; x < b.Right; x += step)
                    if (path.Contains(x, y)) candidates.Add(new SKPoint(x, y));
            if (candidates.Count == 0) candidates.Add(new SKPoint(b.MidX, b.MidY));
        }
        if (candidates.Count > 700)
        {
            var every = candidates.Count / 700 + 1;
            candidates = [.. candidates.Where((_, i) => i % every == 0)];
        }
        var cx = candidates.Average(c => c.X);
        var cy = candidates.Average(c => c.Y);
        var chosen = new List<SKPoint> { candidates.OrderBy(c => Dist(c, new SKPoint(cx, cy))).First() };
        var nearest = candidates.Select(c => Dist(c, chosen[0])).ToArray();
        while (chosen.Count < 40 && chosen.Count < candidates.Count)
        {
            var best = 0;
            for (var i = 1; i < nearest.Length; i++) if (nearest[i] > nearest[best]) best = i;
            if (nearest[best] <= 0f) break;
            var pick = candidates[best];
            chosen.Add(pick);
            for (var i = 0; i < nearest.Length; i++) nearest[i] = Math.Min(nearest[i], Dist(candidates[i], pick));
        }
        return _regionSpots[key] = [.. chosen];
    }

    // The Pokémon of one region placed on its spots: rarest first when there are few spots, and the same Pokémon several times when there are many.
    private List<Spawn> Place(string key, List<SKPath> paths, List<MapData.Enc> rows, int slots, bool isStatic)
    {
        var result = new List<Spawn>();
        var spots = RegionSpots(key, paths);
        var kinds = rows.GroupBy(r => (r.Species, r.Form))
            .Select(g => (g.Key.Species, g.Key.Form, Weight: Math.Max(1, g.Sum(r => r.Rate ?? 1)))).OrderBy(k => k.Weight).ToList();
        if (kinds.Count == 0 || spots.Length == 0) return result;
        slots = Math.Min(slots, spots.Length);
        if (isStatic) slots = Math.Min(kinds.Count, spots.Length);
        if (slots <= 0) return result;
        if (slots <= kinds.Count)
        {
            for (var i = 0; i < slots; i++) result.Add(new Spawn(kinds[i].Species, kinds[i].Form, spots[i], isStatic));
            return result;
        }
        var counts = kinds.Select(_ => 1).ToArray();
        var extra = slots - kinds.Count;
        var total = kinds.Sum(k => (double)k.Weight);
        var shares = kinds.Select(k => extra * k.Weight / total).ToArray();
        for (var i = 0; i < counts.Length; i++) counts[i] += (int)shares[i];
        var left = slots - counts.Sum();
        foreach (var i in Enumerable.Range(0, counts.Length).OrderByDescending(i => shares[i] - Math.Floor(shares[i])).Take(Math.Max(0, left))) counts[i]++;
        var order = new List<(double Key, int Kind)>();
        for (var i = 0; i < counts.Length; i++)
            for (var j = 0; j < counts[i]; j++) order.Add(((j + 0.5) / counts[i], i));
        var sequence = order.OrderBy(o => o.Key).ThenBy(o => o.Kind).ToList();
        for (var n = 0; n < sequence.Count && n < spots.Length; n++)
        {
            var k = kinds[sequence[n].Kind];
            result.Add(new Spawn(k.Species, k.Form, spots[n], false));
        }
        return result;
    }

    private int Budget() => _zoom < 0.3f ? 4 : _zoom < 0.5f ? 6 : _zoom < 0.8f ? 10 : _zoom < 1.2f ? 16 : _zoom < 2f ? 24 : 36;

    // All the Pokémon of one zone: gifts never appear on the map; static ones are alone on their own spot.
    private List<Spawn> SpawnsOf(MapData.Area area)
    {
        var rows = Rows(area.Slug).Where(r => r.Method != "Gift").ToList();
        if (_species > 0) rows = [.. rows.Where(r => r.Species == _species && r.Form == _form)];
        else if (rows.Any(r => r.Method != "SOS Encounter")) rows = [.. rows.Where(r => r.Method != "SOS Encounter")];
        var groups = new Dictionary<string, (List<SKPath> Paths, List<MapData.Enc> Rows)>();
        foreach (var r in rows)
        {
            List<MapData.Area> habitats = [];
            if (!area.IsPatch && MapData.LockPatches) habitats = [.. _data!.Habitats(area.Location).Where(h => h.Methods!.Contains(r.Method))];
            string key;
            List<SKPath> paths;
            if (habitats.Count > 0) { key = area.Location + "|" + string.Join(",", habitats.Select(h => h.Slug)); paths = [.. habitats.Select(PathOf)]; }
            else if (MapData.LockPatches && !area.IsPatch) continue; // no place for this way of meeting it (trade, roaming...)
            else { key = area.Slug; paths = [PathOf(area)]; }
            if (IsStatic(r.Method)) key += "|static";
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = (paths, []);
            g.Rows.Add(r);
        }
        var totalKinds = groups.Where(g => !g.Key.EndsWith("|static", StringComparison.Ordinal)).Sum(g => g.Value.Rows.Select(r => (r.Species, r.Form)).Distinct().Count());
        var budget = Budget();
        var result = new List<Spawn>();
        foreach (var (key, g) in groups)
        {
            var isStatic = key.EndsWith("|static", StringComparison.Ordinal);
            var kindCount = g.Rows.Select(r => (r.Species, r.Form)).Distinct().Count();
            var slots = isStatic ? kindCount : (int)MathF.Max(1, MathF.Round(budget * kindCount / (float)Math.Max(1, totalKinds)));
            if (_species > 0) slots = Math.Min(slots, 10);
            result.AddRange(Place(key, g.Paths, g.Rows, slots, isStatic));
        }
        return result;
    }

    private HashSet<string> SelectedSlugs()
    {
        var set = _tables.Select(t => t.Slug).ToHashSet();
        if (_focusSlug is not null) set.Add(_focusSlug);
        return set;
    }

    private void DrawSprites(SKCanvas canvas, List<MapData.Area> zones, float w, float h)
    {
        var u = _density * (float)Width / 1080f;
        var size = (84f - 38f * Math.Clamp((_zoom - 0.25f) / 1.25f, 0f, 1f)) * u;
        var taken = new List<SKRect>();
        foreach (var area in zones)
        {
            var spawns = SpawnsOf(area);
            // The static ones are drawn last so they stay on top.
            foreach (var spawn in spawns.OrderBy(s => s.Static))
            {
                var s = spawn.Static ? size * 1.35f : size;
                var p = Project(spawn.P.X + _dx, spawn.P.Y + _dy, w, h);
                if (p.X < -s || p.Y < -s || p.X > w + s || p.Y > h + s) continue;
                var rect = new SKRect(p.X - s / 2f, p.Y - s / 2f, p.X + s / 2f, p.Y + s / 2f);
                if (!spawn.Static)
                {
                    var tight = SKRect.Inflate(rect, -s * 0.18f, -s * 0.18f);
                    if (taken.Any(t => t.IntersectsWith(tight))) continue;
                    taken.Add(tight);
                }
                var bitmap = _sprites.GetSprite(spawn.Species, spawn.Form, false);
                if (bitmap is null) { _sprites.Warm(spawn.Species, spawn.Form, false, Redraw); continue; }
                if (spawn.Static)
                {
                    // A purple outline around the static Pokémon.
                    using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(SKColor.Parse("#C21BD6"), SKBlendMode.SrcIn) };
                    var o = Math.Max(2f, s * 0.035f);
                    foreach (var (ox, oy) in new[] { (-o, 0f), (o, 0f), (0f, -o), (0f, o), (-o, -o), (o, -o), (-o, o), (o, o) })
                        canvas.DrawBitmap(bitmap, new SKRect(rect.Left + ox, rect.Top + oy, rect.Right + ox, rect.Bottom + oy), tint);
                }
                canvas.DrawBitmap(bitmap, rect, null);
                var slug = area.Slug;
                _hot.Add(new Hotspot(rect, () => OpenTable(slug), true));
            }
        }
    }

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
        var keys = _data!.Groups[_version].Keys;
        if (o.Versions.Length > 0 && !o.Versions.Any(keys.Contains)) return false;
        return o.Kind switch
        {
            "trainer" => (_layers & LayerTrainers) != 0,
            "item" or "hidden-item" or "tm" or "berry-spot" => (_layers & LayerItems) != 0,
            "npc" => (_layers & LayerNpc) != 0,
            _ => (_layers & LayerPlaces) != 0,
        };
    }

    private readonly Dictionary<string, SKBitmap?> _pictures = [];

    // A picture kept in the map's own folder (item icons, trainer sprites); null when the zip did not have it.
    private SKBitmap? Picture(string folder, string name)
    {
        var key = folder + "/" + name;
        if (_pictures.TryGetValue(key, out var cached)) return cached;
        SKBitmap? bitmap = null;
        try
        {
            foreach (var ext in new[] { "png", "webp", "gif" })
            {
                var path = Path.Combine(MapData.Dir, folder.Replace('/', Path.DirectorySeparatorChar), name + "." + ext);
                if (File.Exists(path)) { bitmap = SKBitmap.Decode(path); break; }
            }
        }
        catch { /* no picture */ }
        return _pictures[key] = bitmap;
    }

    private static readonly HashSet<string> DoorKinds = ["entrance", "gym", "pokecenter", "shop", "service", "secret-base", "interior-link"];

    private void DrawObjects(SKCanvas canvas, float w, float h)
    {
        if (_data is null || _data.Objects.Count == 0) return;
        DrawObjectList(canvas, w, h, _data.Objects.Select(o => (o, new SKPoint(o.X + _dx, o.Y + _dy))), true);
    }

    // Draws objects at points of the current world (the map or an interior plan). Sprites keep their pixels square, like the pictures of the site.
    private void DrawObjectList(SKCanvas canvas, float w, float h, IEnumerable<(MapData.Obj O, SKPoint World)> list, bool overworld)
    {
        var u = _density * (float)Width / 1080f;
        var sc = Math.Max(_zoom, 0.95f * _density);
        var tile = 16f * sc;
        var margin = tile * 3f;
        using var fill = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2.5f * u, Color = new SKColor(20, 30, 40, 230) };
        using var text = new SKPaint { IsAntialias = true, Color = SKColors.White };
        using var sharp = new SKPaint { IsAntialias = false };
        foreach (var (o, world) in list)
        {
            if (!Visible(o)) continue;
            var isDoor = DoorKinds.Contains(o.Kind);
            if (_zoom < (isDoor ? 0.22f : 0.4f)) continue;
            var p = Project(world.X, world.Y, w, h);
            if (p.X < -margin || p.Y < -margin || p.X > w + margin || p.Y > h + margin) continue;
            var r = tile / 2f;
            SKRect hit;
            if (isDoor)
            {
                // The blue frame around a door.
                var box = new SKRect(p.X - r, p.Y - r, p.X + r, p.Y + r);
                line.Color = SKColor.Parse("#2F6FE0");
                line.StrokeWidth = Math.Max(2f * u, tile * 0.12f);
                canvas.DrawRoundRect(box, tile * 0.18f, tile * 0.18f, line);
                line.StrokeWidth = 2.5f * u;
                hit = SKRect.Inflate(box, tile * 0.4f, tile * 0.4f);
            }
            else if (o.Kind == "sign")
            {
                var box = new SKRect(p.X - r, p.Y - r, p.X + r, p.Y + r);
                fill.Color = SKColor.Parse("#2F6FE0");
                canvas.DrawRoundRect(box, tile * 0.2f, tile * 0.2f, fill);
                line.Color = new SKColor(255, 255, 255, 230);
                canvas.DrawRoundRect(box, tile * 0.2f, tile * 0.2f, line);
                for (var k = 0; k < 3; k++) canvas.DrawLine(box.Left + tile * 0.25f, box.Top + tile * (0.3f + k * 0.2f), box.Right - tile * 0.25f, box.Top + tile * (0.3f + k * 0.2f), line);
                hit = SKRect.Inflate(box, tile * 0.3f, tile * 0.3f);
            }
            else if (o.Kind is "trainer" or "npc" && o.Sprite.Length > 0 && Picture("sprites_ow", o.Sprite.Split('/')[^1]) is { } person)
            {
                // Standing sprite, feet on the spot.
                var ph = Math.Min(person.Height, 32f) * sc;
                var pw = ph * person.Width / person.Height;
                var dest = new SKRect(p.X - pw / 2f, p.Y + r - ph, p.X + pw / 2f, p.Y + r);
                canvas.DrawBitmap(person, new SKRect(0, 0, person.Width, person.Height), dest, sharp);
                hit = SKRect.Inflate(dest, tile * 0.2f, tile * 0.2f);
            }
            else if (o.Kind is "item" or "hidden-item" or "tm" && o.Item.Length > 0 && (Picture("icons/items", o.Item) ?? Picture("icons/items_site", o.Item)) is { } icon)
            {
                var dest = new SKRect(p.X - tile * 0.6f, p.Y - tile * 0.6f, p.X + tile * 0.6f, p.Y + tile * 0.6f);
                if (o.Kind == "hidden-item")
                {
                    using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1.5f * u, tile * 0.07f), Color = SKColor.Parse("#F2B632") };
                    canvas.DrawCircle(p, tile * 0.62f, ring);
                }
                canvas.DrawBitmap(icon, new SKRect(0, 0, icon.Width, icon.Height), dest, sharp);
                hit = SKRect.Inflate(dest, tile * 0.2f, tile * 0.2f);
            }
            else if (o.Kind == "trainer")
            {
                var box = new SKRect(p.X - r, p.Y - r * 0.8f, p.X + r, p.Y + r * 0.8f);
                fill.Color = SKColor.Parse("#2F6FE0");
                canvas.DrawRoundRect(box, 6 * u, 6 * u, fill);
                line.Color = SKColors.White;
                canvas.DrawRoundRect(box, 6 * u, 6 * u, line);
                canvas.DrawText("VS", p.X, p.Y + tile * 0.2f, SKTextAlign.Center, Font(tile * 0.55f, true), text);
                hit = SKRect.Inflate(box, tile * 0.3f, tile * 0.3f);
            }
            else if (o.Kind is "item" or "hidden-item" or "tm" or "berry-spot")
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
                hit = SKRect.Inflate(ball, tile * 0.3f, tile * 0.3f);
            }
            else
            {
                fill.Color = new SKColor(255, 255, 255, 210);
                canvas.DrawCircle(p, r * 0.55f, fill);
                line.Color = new SKColor(60, 70, 80, 230);
                canvas.DrawCircle(p, r * 0.55f, line);
                hit = new SKRect(p.X - r, p.Y - r, p.X + r, p.Y + r);
            }
            var obj = o;
            if (overworld && isDoor && o.TileX >= 0 && _data!.DoorAt(o.TileX, o.TileY) is { } door) _hot.Add(new Hotspot(hit, () => EnterInterior(door), true));
            else _hot.Add(new Hotspot(hit, () => _ = ShowObjectAsync(obj), true));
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
        parts.AddRange(o.Also.Where(a => a.Versions.Length == 0 || a.Versions.Any(_data!.Groups[_version].Keys.Contains)).Select(Describe));
        await Tell(o.Kind == "trainer" ? "Dresseur" : "Carte", string.Join("\n\n", parts));
    }

    // ── Inside buildings and caves ───────────────────────────────────────────

    private sealed class Inside { public MapData.Instance Inst = null!; public int Level; public RectF Bounds; }
    private Inside? _in;
    private (float X, float Y, float Zoom, bool ZoomedIn) _outer;
    private readonly Dictionary<string, SKImage?> _plans = [];

    private (float CW, float CH) CellSize(MapData.IntLevel level)
    {
        float cw = 0, ch = 0;
        foreach (var p in level.Placements)
            if (_data!.InteriorAssets.TryGetValue(p.Asset, out var a)) { cw = Math.Max(cw, a.W); ch = Math.Max(ch, a.H); }
        return (cw > 0 ? cw : 480f, ch > 0 ? ch : 512f);
    }

    private SKImage? Plan(string asset)
    {
        if (_plans.TryGetValue(asset, out var cached)) return cached;
        SKImage? image = null;
        try
        {
            if (_data!.InteriorAssets.TryGetValue(asset, out var info))
            {
                var path = Path.Combine(MapData.Dir, "interiors", info.Image.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path)) image = SKImage.FromEncodedData(path)?.ToRasterImage();
            }
        }
        catch { /* the plan is missing */ }
        return _plans[asset] = image;
    }

    // Where a door cell of a placement is on the plan of its floor.
    private bool PlanPoint(MapData.Instance inst, int level, string placementId, SKPoint cell, out SKPoint point)
    {
        point = default;
        var l = inst.Levels[level];
        var (cw, ch) = CellSize(l);
        var pl = l.Placements.FirstOrDefault(p => p.InteriorId == placementId);
        if (pl is null) return false;
        float aw = cw, ah = ch;
        if (_data!.InteriorAssets.TryGetValue(pl.Asset, out var a)) { aw = a.W; ah = a.H; }
        // The pictures of the site show the map with a margin of 8 tiles around it.
        point = new SKPoint(pl.Col * cw + (cw - aw) / 2f + cell.X * 16f + 8f + 128f, pl.Row * ch + (ch - ah) / 2f + cell.Y * 16f + 8f + 128f);
        return true;
    }

    private bool FindPlacement(string placementId, out MapData.Instance inst, out int level)
    {
        foreach (var i in _data!.Instances)
            for (var l = 0; l < i.Levels.Count; l++)
                if (i.Levels[l].Placements.Any(p => p.InteriorId == placementId)) { inst = i; level = l; return true; }
        inst = null!; level = 0;
        return false;
    }

    private void EnterInterior(MapData.Link link)
    {
        if (_data is null || !FindPlacement(link.B.InteriorId, out var inst, out var level)) { Redraw(); return; }
        if (_in is null) _outer = (_camX, _camY, _zoom, _zoomedIn);
        _tables.Clear();
        ShowLevel(inst, level, link.B.Cells.Count > 0 ? link.B.Cells[0] : null, link.B.InteriorId);
    }

    private void ShowLevel(MapData.Instance inst, int level, SKPoint? cell, string? placementId)
    {
        _in = new Inside { Inst = inst, Level = level };
        var l = inst.Levels[level];
        var (cw, ch) = CellSize(l);
        _in.Bounds = new RectF(0, 0, cw * l.Cols, ch * l.Rows);
        var w = (float)CanvasSize.Width;
        var h = (float)CanvasSize.Height;
        _rotation = 0f;
        _zoom = Fit(w, h);
        _camX = _in.Bounds.Width / 2f;
        _camY = _in.Bounds.Height / 2f;
        if (cell is { } c && placementId is not null && PlanPoint(inst, level, placementId, c, out var pt))
        {
            _zoom = Math.Max(_zoom, Math.Min(MaxZoom, 2.2f * _density));
            _camX = pt.X; _camY = pt.Y;
        }
        ClampCamera(w, h);
        InvalidateSurface();
    }

    private void ExitInterior(SKPoint? tile)
    {
        if (_in is null) return;
        _in = null;
        _camX = _outer.X; _camY = _outer.Y; _zoom = _outer.Zoom; _zoomedIn = _outer.ZoomedIn;
        if (tile is { } t)
        {
            _camX = (t.X + 0.5f) * MapData.Tile / 32f + _dx;
            _camY = (t.Y + 0.5f) * MapData.Tile / 32f + _dy;
            _zoom = Math.Max(_zoom, 1.5f);
            _zoomedIn = true;
        }
        ClampCamera((float)CanvasSize.Width, (float)CanvasSize.Height);
        InvalidateSurface();
    }

    private void Traverse(MapData.Link link, MapData.Side from)
    {
        var other = ReferenceEquals(from, link.A) ? link.B : link.A;
        if (other.Kind == "overworld") { ExitInterior(other.Cells.Count > 0 ? other.Cells[0] : null); return; }
        if (FindPlacement(other.InteriorId, out var inst, out var level)) ShowLevel(inst, level, other.Cells.Count > 0 ? other.Cells[0] : null, other.InteriorId);
    }

    private bool LevelHolds(string levelId, MapData.IntLevel l) =>
        levelId == l.Slug || levelId.StartsWith(l.Slug + "-", StringComparison.Ordinal) || l.Placements.Any(p => p.Asset.EndsWith("/" + levelId, StringComparison.Ordinal));

    private void DrawInside(SKCanvas canvas, float w, float h)
    {
        var u = _density * (float)Width / 1080f;
        var inside = _in!;
        var level = inside.Inst.Levels[inside.Level];
        canvas.Clear(SKColor.Parse("#101820"));
        var (cw, ch) = CellSize(level);
        canvas.Save();
        canvas.Translate(w / 2f, h / 2f);
        canvas.RotateDegrees(_rotation);
        canvas.Scale(_zoom);
        canvas.Translate(-_camX, -_camY);
        var sampling = new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None);
        foreach (var pl in level.Placements)
        {
            var image = Plan(pl.Asset);
            if (image is null) continue;
            var x = pl.Col * cw + (cw - image.Width) / 2f;
            var y = pl.Row * ch + (ch - image.Height) / 2f;
            canvas.DrawImage(image, new SKRect(x, y, x + image.Width, y + image.Height), sampling);
        }
        canvas.Restore();

        // Pokémon of the floor, when they are asked for.
        if ((_layers & LayerPokemon) != 0 || _species > 0)
        {
            var size = (84f - 38f * Math.Clamp((_zoom - 0.25f) / 1.25f, 0f, 1f)) * u;
            var taken = new List<SKRect>();
            var index = 0;
            foreach (var hab in _data!.InteriorHabs.Where(x => x.Map == inside.Inst.MapId && LevelHolds(x.Level, level)))
            {
                index++;
                var rows = _data.RowsAt(inside.Inst.MapId, _version).Where(r => r.Method != "Gift" && hab.Methods.Contains(r.Method) && (_species == 0 || (r.Species == _species && r.Form == _form))).ToList();
                if (rows.Count == 0) continue;
                var path = new SKPath { FillType = SKPathFillType.EvenOdd };
                foreach (var poly in hab.Polys)
                {
                    path.MoveTo(poly[0].X * cw * level.Cols, poly[0].Y * ch * level.Rows);
                    for (var i = 1; i < poly.Length; i++) path.LineTo(poly[i].X * cw * level.Cols, poly[i].Y * ch * level.Rows);
                    path.Close();
                }
                var statics = rows.Where(r => IsStatic(r.Method)).ToList();
                var normal = rows.Where(r => !IsStatic(r.Method)).ToList();
                var key = $"in|{inside.Inst.Id}|{inside.Level}|{index}";
                var spawns = Place(key, [path], normal, Budget(), false);
                spawns.AddRange(Place(key + "|s", [path], statics, statics.Count, true));
                foreach (var spawn in spawns.OrderBy(s => s.Static))
                {
                    var s = spawn.Static ? size * 1.35f : size;
                    var p = Project(spawn.P.X, spawn.P.Y, w, h);
                    var rect = new SKRect(p.X - s / 2f, p.Y - s / 2f, p.X + s / 2f, p.Y + s / 2f);
                    if (!spawn.Static)
                    {
                        var tight = SKRect.Inflate(rect, -s * 0.18f, -s * 0.18f);
                        if (taken.Any(t => t.IntersectsWith(tight))) continue;
                        taken.Add(tight);
                    }
                    var bitmap = _sprites.GetSprite(spawn.Species, spawn.Form, false);
                    if (bitmap is null) { _sprites.Warm(spawn.Species, spawn.Form, false, Redraw); continue; }
                    if (spawn.Static)
                    {
                        using var tint = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(SKColor.Parse("#C21BD6"), SKBlendMode.SrcIn) };
                        var o = Math.Max(2f, s * 0.035f);
                        foreach (var (ox, oy) in new[] { (-o, 0f), (o, 0f), (0f, -o), (0f, o), (-o, -o), (o, -o), (-o, o), (o, o) })
                            canvas.DrawBitmap(bitmap, new SKRect(rect.Left + ox, rect.Top + oy, rect.Right + ox, rect.Bottom + oy), tint);
                    }
                    canvas.DrawBitmap(bitmap, rect, null);
                }
            }
        }

        // Trainers and items of the floor.
        var inner = _data!.InteriorObjects.Where(x => x.Map == inside.Inst.MapId && LevelHolds(x.Level, level))
            .Select(x => (x.O, new SKPoint(x.O.X / MapData.Pxu * cw, x.O.Y / MapData.Pxu * ch)));
        DrawObjectList(canvas, w, h, inner, false);

        // Doors: the way out, and to the other rooms.
        var tile = 16f * Math.Max(_zoom, 0.95f * _density);
        using var frame = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(2f * u, tile * 0.12f), Color = SKColor.Parse("#2F6FE0") };
        foreach (var link in _data.Links)
            foreach (var side in new[] { link.A, link.B })
            {
                if (side.Kind != "interior" || side.Cells.Count == 0 || !level.Placements.Any(p => p.InteriorId == side.InteriorId)) continue;
                if (!PlanPoint(inside.Inst, inside.Level, side.InteriorId, new SKPoint(side.Cells.Average(c => c.X), side.Cells.Average(c => c.Y)), out var pt)) continue;
                var q = Project(pt.X, pt.Y, w, h);
                var box = new SKRect(q.X - tile / 2f, q.Y - tile / 2f, q.X + tile / 2f, q.Y + tile / 2f);
                canvas.DrawRoundRect(box, tile * 0.18f, tile * 0.18f, frame);
                var captured = (link, side);
                _hot.Add(new Hotspot(SKRect.Inflate(box, tile * 0.5f, tile * 0.5f), () => Traverse(captured.link, captured.side), true));
            }

        // Title, the way back, and the floors.
        var bar = new SKRect(20 * u, 24 * u, 1060 * u, 120 * u);
        using var glass = new SKPaint { Color = new SKColor(16, 24, 32, 215), IsAntialias = true };
        canvas.DrawRoundRect(bar, 48 * u, 48 * u, glass);
        canvas.DrawText("‹  " + inside.Inst.Label, bar.MidX, bar.MidY + 15 * u, SKTextAlign.Center, Font(42 * u, true), Paint(SKColors.White, 0));
        _hot.Add(new Hotspot(bar, () => ExitInterior(null)));
        if (inside.Inst.Levels.Count > 1)
        {
            var count = inside.Inst.Levels.Count;
            var pillW = Math.Min(190f, 940f / count) * u;
            var left = (w - pillW * count) / 2f;
            for (var i = 0; i < count; i++)
            {
                var pill = new SKRect(left + i * pillW + 4 * u, h - 190 * u, left + (i + 1) * pillW - 4 * u, h - 90 * u);
                using var back = new SKPaint { Color = i == inside.Level ? SKColor.Parse("#2F6FE0") : new SKColor(16, 24, 32, 215), IsAntialias = true };
                canvas.DrawRoundRect(pill, 40 * u, 40 * u, back);
                var name = inside.Inst.Levels[i].Label.Length > 0 ? inside.Inst.Levels[i].Label : inside.Inst.Levels[i].Slug;
                canvas.DrawText(name, pill.MidX, pill.MidY + 13 * u, SKTextAlign.Center, Font(36 * u, true), Paint(SKColors.White, 0));
                var target = i;
                _hot.Add(new Hotspot(pill, () => ShowLevel(inside.Inst, target, null, null)));
            }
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
                    [.. called.Select(c => (c.Species, c.Form)).Distinct()], [.. mon.SelectMany(e => e.Versions).Distinct()]));
            }
            var ordered = lines.OrderByDescending(l => (l.Any ?? 0) + (l.Day ?? 0) + (l.Night ?? 0)).ThenBy(l => l.Species).ToList();
            groups.Add(new Group(byMethod.Key.Method, byMethod.Key.Min, byMethod.Key.Max, ordered.Any(l => l.Day is not null || l.Night is not null), ordered));
        }
        // SOS Pokémon nobody calls for (or the games without callers): their own block.
        foreach (var byLevel in sos.Where(c => !used.Contains(c)).GroupBy(e => (e.Min, e.Max)).OrderBy(g => g.Key.Min))
        {
            var lines = byLevel.GroupBy(e => (e.Species, e.Form, Other(e)))
                .Select(g => new Line(g.Key.Species, g.Key.Form, byLevel.Key.Min, byLevel.Key.Max, g.Sum(e => e.Rate ?? 0) is var total && total > 0 ? total : null, null, null, g.Key.Item3, [], [.. g.SelectMany(e => e.Versions).Distinct()]))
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
                    var chosen = species == _species && line.Form == _form;
                    Cell(rowRect, chosen ? chosenCell : cell);
                    var bitmap = _sprites.GetSprite(species, line.Form, false);
                    if (bitmap is null) _sprites.Warm(species, line.Form, false, Redraw);
                    else canvas.DrawBitmap(bitmap, new SKRect(rowRect.Left + 89 * s, y + 9 * s, rowRect.Left + 144 * s, y + 64 * s), null);
                    canvas.DrawText($"{species:0000}", rowRect.Left + 17 * s, y + 45 * s, SKTextAlign.Left, Font(25 * s, true), soft);
                    canvas.DrawText(SpeciesName(species), rowRect.Left + 151 * s, y + 45 * s, SKTextAlign.Left, Font(25 * s, true), ink);
                    // A Pokémon that only some of the games of this map have wears their logo.
                    var shared = _data!.Groups[_version].Keys;
                    if (line.Ver.Length > 0 && line.Ver.Length < shared.Length)
                        for (var k = 0; k < line.Ver.Length; k++)
                        {
                            var logo = new SKRect(rowRect.Right - (44 + k * 40) * s, y + 4 * s, rowRect.Right - (4 + k * 40) * s, y + 44 * s);
                            Asset(canvas, MapData.StampOf(line.Ver[k]), logo);
                        }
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
                    if (!clipped.IsEmpty) _hot.Add(new Hotspot(clipped, () => { _species = species; _form = line.Form; Redraw(); }));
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
        var current = _data!.Groups[_version];
        for (var k = 0; k < Math.Min(current.Keys.Length, 2); k++)
            Asset(canvas, MapData.StampOf(current.Keys[k]), R(61 + k * 58, 42, 64, 64, false));
        canvas.DrawText(current.Name, bar.Left + (current.Keys.Length > 1 ? 450 : 400) * u, bar.Top + 71 * u, SKTextAlign.Center, Font(Math.Min(39f, 520f / Math.Max(10, current.Name.Length) * 1.9f) * u, true), whiteText);
        _hot.Add(new Hotspot(bar, () => { _menu = true; InvalidateSurface(); }));

        // Compass, top right: the map is locked facing north; a tap frees it for turning, a second tap puts it straight and locks it again.
        {
            var compass = At("boussole", 983, 30, false);
            canvas.Save();
            canvas.RotateDegrees(_rotation, compass.MidX, compass.MidY);
            Asset(canvas, "boussole", compass);
            canvas.Restore();
            _hot.Add(new Hotspot(new SKRect(compass.Left - 30 * u, compass.Top - 10 * u, compass.Right + 30 * u, compass.Bottom + 30 * u), CompassTap));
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
            _hot.Add(new Hotspot(search, () => { _search = true; _scroll = 0; Redraw(); }));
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
            var bitmap = _sprites.GetSprite(_species, _form, false);
            if (bitmap is null) _sprites.Warm(_species, _form, false, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
            else canvas.DrawBitmap(bitmap, R(154, 2337, 76, 76, true), null);
            canvas.DrawText(FormName(_species, _form), box.MidX, box.Bottom - 6 * u, SKTextAlign.Center, Font(34 * u, true), whiteText);
            _hot.Add(new Hotspot(new SKRect(box.Left, box.Top, box.Left + 100 * u, box.Bottom), () => StepSpecies(-1)));
            _hot.Add(new Hotspot(new SKRect(box.Right - 100 * u, box.Top, box.Right, box.Bottom), () => StepSpecies(1)));
            // A tap on the Pokémon itself lets go of it: the map shows everything again.
            _hot.Add(new Hotspot(new SKRect(box.Left + 100 * u, box.Top, box.Right - 100 * u, box.Bottom), () =>
            {
                _species = 0; _form = 0; _tables.Clear(); _focusSlug = null; _zoomedIn = false;
                Redraw();
            }));
        }

        if (_menu) DrawMenu(canvas, w, h, u, Bot);
        if (_search) DrawSearch(canvas, w, h, u);
    }

    // The list of games of this map: one pill per group of games that share a map (Soleil / Lune, Ultra-Soleil / Ultra-Lune...).
    private void DrawMenu(SKCanvas canvas, float w, float h, float u, Func<float, float> bot)
    {
        using var dim = new SKPaint { Color = new SKColor(0, 20, 40, 110) };
        canvas.DrawRect(0, 0, w, h, dim);
        _hot.Add(new Hotspot(new SKRect(0, 0, w, h), () => { _menu = false; InvalidateSurface(); }));
        var panel = new SKRect(92 * u, bot(113), 988 * u, bot(2441));
        Asset(canvas, "menu_jeu", panel);
        _hot.Add(new Hotspot(panel, () => { }));
        var groups = _data!.Groups;
        for (var i = 0; i < groups.Count && i < 8; i++)
        {
            var pill = new SKRect(165 * u, panel.Top + (100 + i * 150) * u, 914 * u, panel.Top + (228 + i * 150) * u);
            if (!Asset(canvas, "pillule", pill))
            {
                using var back = new SKPaint { Color = new SKColor(255, 255, 255, 90), IsAntialias = true };
                canvas.DrawRoundRect(pill, 40 * u, 40 * u, back);
            }
            if (_version == i)
            {
                using var rim = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5 * u };
                canvas.DrawRoundRect(pill, 40 * u, 40 * u, rim);
            }
            var keys = groups[i].Keys;
            for (var k = 0; k < Math.Min(keys.Length, 2); k++)
                Asset(canvas, MapData.StampOf(keys[k]), new SKRect(pill.Left + (30 + k * 72) * u, pill.MidY - 32 * u, pill.Left + (94 + k * 72) * u, pill.MidY + 32 * u));
            canvas.DrawText(groups[i].Name, pill.Left + 190 * u, pill.MidY + 14 * u, SKTextAlign.Left, Font(Math.Min(42f, 640f / Math.Max(10, groups[i].Name.Length) * 1.9f) * u, true), Paint(SKColors.White, 0));
            var index = i;
            _hot.Add(new Hotspot(pill, () => { _menu = false; SetVersion(index); }));
        }
        var exit = new SKRect(470 * u, bot(2256), 610 * u, bot(2413));
        _hot.Add(new Hotspot(exit, () => { _menu = false; InvalidateSurface(); }));
    }

    private void SetVersion(int index)
    {
        _version = index;
        _rows.Clear();
        _avail = null;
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
        var picked = await Choose("Légende", ["Comment ça marche", "Changer de carte", "Importer une carte (zip)", "Décaler les zones"]);
        if (picked == "Décaler les zones") { _calibrate = true; Redraw(); }
        else if (picked == "Importer une carte (zip)") await ImportMapAsync();
        else if (picked == "Changer de carte")
        {
            var scopes = MapData.InstalledScopes();
            var labels = scopes.Select(MapData.RegionLabel).ToArray();
            var pick = await Choose("Quelle carte ?", labels);
            var i = pick is null ? -1 : Array.IndexOf(labels, pick);
            if (i >= 0) { _species = 0; _form = 0; await OpenScopeAsync(scopes[i]); }
        }
        else if (picked == "Comment ça marche" && Tell is not null)
            await Tell("Légende", "La carte est vide au départ ; le filtre « Pokémon » montre tous les Pokémon d'un coup.\nVS = dresseur, boule = objet, boule dorée = objet caché ; touche une icône pour les détails (filtres dans la recherche).\nTouche une zone pour voir ses Pokémon et ouvrir son tableau, touche un Pokémon du tableau pour le suivre ; touche-le en bas à gauche pour le lâcher. Touche une porte bleue pour entrer dans un bâtiment.\nGlisse un tableau pour le déplacer, pince-le pour l'agrandir ou le réduire, double appui pour le fermer.\n\nCarte et données : pokemaps.net.");
    }

    private static readonly int[] AlolaForms = [19, 20, 26, 27, 28, 37, 38, 50, 51, 52, 53, 74, 75, 76, 88, 89, 103, 105];
    private static List<(int Species, int Form)>? _dex;

    // Every Pokémon, with its Alola form right after it.
    private static List<(int Species, int Form)> Dex()
    {
        if (_dex is not null) return _dex;
        var list = new List<(int, int)>();
        for (var i = 1; i <= 807; i++)
        {
            list.Add((i, 0));
            if (AlolaForms.Contains(i)) list.Add((i, 1));
        }
        return _dex = list;
    }

    private static string FormName(int species, int form) => form == 1 ? SpeciesName(species) + " d'Alola" : SpeciesName(species);

    private HashSet<(int, int)> Available()
    {
        if (_avail is not null) return _avail;
        var set = new HashSet<(int, int)>();
        if (_data is not null)
            foreach (var a in _data.Areas)
                foreach (var r in Rows(a.Slug)) set.Add((r.Species, r.Form));
        return _avail = set;
    }

    private void SaveLayers()
    {
        try { Preferences.Default.Set("maps_layers2", _layers); } catch { /* not kept */ }
    }

    private void DrawSearch(SKCanvas canvas, float w, float h, float u)
    {
        using var dim = new SKPaint { Color = new SKColor(0, 20, 40, 150) };
        canvas.DrawRect(0, 0, w, h, dim);
        _hot.Add(new Hotspot(new SKRect(0, 0, w, h), () => { }));
        var panel = new SKRect(40 * u, 120 * u, w - 40 * u, h - 120 * u);
        using var back = new SKPaint { Color = new SKColor(245, 248, 250), IsAntialias = true };
        canvas.DrawRoundRect(panel, 36 * u, 36 * u, back);
        _hot.Add(new Hotspot(panel, () => { }));
        canvas.DrawText("Rechercher", panel.Left + 40 * u, panel.Top + 78 * u, SKTextAlign.Left, Font(46 * u, true), Paint(Ink, 0));

        void Pill(SKRect r, string label, bool active, Action action)
        {
            using var fill = new SKPaint { Color = active ? Accent : new SKColor(221, 228, 233), IsAntialias = true };
            canvas.DrawRoundRect(r, r.Height / 2f, r.Height / 2f, fill);
            canvas.DrawText(label, r.MidX, r.MidY + 10 * u, SKTextAlign.Center, Font(29 * u, true), Paint(active ? SKColors.White : Ink, 0));
            _hot.Add(new Hotspot(r, action));
        }
        Pill(new SKRect(panel.Right - 230 * u, panel.Top + 28 * u, panel.Right - 30 * u, panel.Top + 100 * u), "Fermer", false, () => { _search = false; Redraw(); });

        // Filters: what is shown on the map, all together or one by one.
        var chipTop = panel.Top + 124 * u;
        var cw = (panel.Width - 60 * u - 3 * 12 * u) / 4f;
        (string Label, int Bits)[] chips = [("Pokémon", LayerPokemon), ("Objets", LayerItems | LayerPlaces), ("Dresseurs", LayerTrainers)];
        for (var i = 0; i < chips.Length; i++)
        {
            var bits = chips[i].Bits;
            var x = panel.Left + 30 * u + i * (cw + 12 * u);
            Pill(new SKRect(x, chipTop, x + cw, chipTop + 70 * u), chips[i].Label, (_layers & bits) != 0, () =>
            {
                _layers = (_layers & bits) != 0 ? _layers & ~bits : _layers | bits;
                SaveLayers();
                Redraw();
            });
        }
        var resetX = panel.Left + 30 * u + 3 * (cw + 12 * u);
        Pill(new SKRect(resetX, chipTop, resetX + cw, chipTop + 70 * u), "Réinit.", false, () =>
        {
            _species = 0; _form = 0; _layers = LayerTrainers | LayerItems | LayerPlaces;
            _tables.Clear(); _focusSlug = null;
            SaveLayers();
            Redraw();
        });

        // The list of every Pokémon and regional form; the ones not in this game are marked.
        var list = new SKRect(panel.Left + 20 * u, chipTop + 96 * u, panel.Right - 20 * u, panel.Bottom - 24 * u);
        var dex = Dex().Where(d => d.Form == 0 || Available().Contains(d)).ToList();
        var rowH = 112f * u;
        _scroll = Math.Clamp(_scroll, Math.Min(0f, list.Height - dex.Count * rowH), 0f);
        var available = Available();
        canvas.Save();
        canvas.ClipRect(list);
        using var rowFill = new SKPaint { IsAntialias = true };
        var first = Math.Max(0, (int)(-_scroll / rowH));
        for (var i = first; i < dex.Count; i++)
        {
            var y = list.Top + _scroll + i * rowH;
            if (y > list.Bottom) break;
            var (species, form) = dex[i];
            var on = available.Contains((species, form));
            var row = new SKRect(list.Left, y, list.Right, y + rowH - 8 * u);
            rowFill.Color = species == _species && form == _form ? new SKColor(255, 226, 232) : on ? SKColors.White : new SKColor(232, 236, 239);
            canvas.DrawRoundRect(row, 20 * u, 20 * u, rowFill);
            var bitmap = _sprites.GetSprite(species, form, false);
            if (bitmap is null) _sprites.Warm(species, form, false, Redraw);
            else
            {
                using var dimmed = new SKPaint { Color = new SKColor(255, 255, 255, (byte)(on ? 255 : 110)) };
                canvas.DrawBitmap(bitmap, new SKRect(row.Left + 12 * u, row.Top + 6 * u, row.Left + 98 * u, row.Top + 92 * u), dimmed);
            }
            var ink = on ? Ink : new SKColor(130, 140, 148);
            canvas.DrawText($"{species:0000}", row.Left + 120 * u, row.MidY + 10 * u, SKTextAlign.Left, Font(27 * u, true), Paint(new SKColor(140, 150, 158), 0));
            canvas.DrawText(FormName(species, form), row.Left + 230 * u, row.MidY + 11 * u, SKTextAlign.Left, Font(33 * u, true), Paint(ink, 0));
            if (!on) canvas.DrawText("Indisponible", row.Right - 24 * u, row.MidY + 10 * u, SKTextAlign.Right, Font(26 * u, true), Paint(SKColor.Parse("#D98A00"), 0));
            var clipped = SKRect.Intersect(row, list);
            if (!clipped.IsEmpty)
            {
                var pickedSpecies = species;
                var pickedForm = form;
                _hot.Add(new Hotspot(clipped, () =>
                {
                    _species = pickedSpecies; _form = pickedForm; _search = false; _tables.Clear();
                    GoToFirst();
                    Redraw();
                }));
            }
        }
        canvas.Restore();
    }

    private void StepSpecies(int step)
    {
        var dex = Dex();
        var index = Math.Max(0, dex.IndexOf((_species, _form)));
        (_species, _form) = dex[((index + step) % dex.Count + dex.Count) % dex.Count];
        _tables.Clear();
        GoToFirst();
        InvalidateSurface();
    }

    // The patches where the Pokémon lives (or its places when the game has no patches for it).
    private static List<MapData.Area> Navigables(List<MapData.Area> markers)
    {
        var patches = markers.Where(a => a.IsPatch).ToList();
        return patches.Count > 0 ? patches : markers;
    }

    // Zooms as far as possible onto one zone, without opening any table.
    private void FocusOn(MapData.Area area)
    {
        var w = (float)CanvasSize.Width;
        var h = (float)CanvasSize.Height;
        PathOf(area).GetBounds(out var b);
        _camX = b.MidX + _dx;
        _camY = b.MidY + _dy;
        var wanted = Math.Min(w * 0.7f / Math.Max(b.Width, 1f), h * 0.7f / Math.Max(b.Height, 1f));
        var fit = Fit(w, h);
        _zoom = Math.Clamp(wanted, fit, Math.Max(fit, MaxZoom));
        _zoomedIn = true;
        _focusSlug = area.Slug;
        ClampCamera(w, h);
    }

    private void GoToFirst(bool openTable = false)
    {
        var first = Navigables(Markers()).OrderBy(a => a.Center.X).FirstOrDefault();
        if (first is null) return;
        FocusOn(first);
        if (openTable) OpenTable(first.Slug);
    }

    private void StepPlace(List<MapData.Area> markers, int step)
    {
        var ordered = Navigables(markers).OrderBy(a => a.Center.X).ToList();
        if (ordered.Count == 0) return;
        var current = ordered.FindIndex(a => a.Slug == _focusSlug);
        if (current < 0) current = step > 0 ? -1 : 0;
        var next = ordered[((current + step) % ordered.Count + ordered.Count) % ordered.Count];
        FocusOn(next);
        InvalidateSurface();
    }

    // First tap: the map can be turned with two fingers. Second tap: it goes back to north and is locked again.
    private void CompassTap()
    {
        if (_straightening) return;
        if (!_rotateFree) { _rotateFree = true; InvalidateSurface(); return; }
        _rotateFree = false;
        StraightenMap();
    }

    // Turns the map back to north with a smooth movement.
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
                if (_search)
                {
                    if (Dist(p, _downAt) > 12 * _density) _moved = true;
                    if (_moved) _scroll += p.Y - before.Y;
                    _pointers[e.Id] = p;
                    InvalidateSurface();
                    break;
                }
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
                        if (_rotateFree && !_straightening)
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
        if (_data is null || tableHit is not null || _in is not null) return;
        // A tap on a zone of the map opens its table (the smallest zone under the finger).
        var world = ToWorld(p.X, p.Y, w, h);
        var hit = Markers().Where(a => PathOf(a).Contains(world.X - _dx, world.Y - _dy))
            .OrderBy(a => { PathOf(a).GetBounds(out var b); return b.Width * b.Height; }).FirstOrDefault();
        if (hit is not null) OpenTable(hit.Slug);
    }

    private static float Dist(SKPoint a, SKPoint b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
