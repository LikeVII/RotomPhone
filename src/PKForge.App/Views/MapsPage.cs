using System.Text.Json;
using PKForge.App.Services;
using PKHeX.Core;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// "Cartes" and "Localisation" are the same screen: the map of a game, with its encounter places. Coming from the Pokédex a Pokémon is
/// already chosen and its places carry its picture; coming from the home button the places carry a generic mark and a search button exists.
/// </summary>
public sealed class MapsPage : ContentPage
{
    public MapsPage(ISpriteService sprites, int species = 0, string? version = null, bool fromDex = false)
    {
        NavigationPage.SetHasNavigationBar(this, false);
        SafeAreaEdges = SafeAreaEdges.None;
        BackgroundColor = Color.FromArgb("#9ADDDA");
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

/// <summary>The encounter data and the map of one region, loaded once.</summary>
public sealed class MapData
{
    public sealed record Place(string Id, string Name, float X, float Y, bool Sure);
    public sealed record Row(int Species, int Form, string Method, int Area, int Min, int Max, int Rate);

    public string[] Versions { get; private init; } = [];
    public string[] VersionNames { get; } = ["Soleil", "Lune", "Ultra-Soleil", "Ultra-Lune"];
    public List<Place> Places { get; } = [];
    public string[] Methods { get; private init; } = [];
    public string[] AreaNames { get; private init; } = [];
    // [version][place id] -> rows
    public Dictionary<string, List<Row>>[] ByVersion { get; private init; } = [];
    public SKBitmap? Image { get; private set; }
    public float Width { get; private set; }
    public float Height { get; private set; }

    private static MapData? _alola;

    public static async Task<MapData> LoadAlolaAsync()
    {
        if (_alola is not null) return _alola;
        string db, places;
        await using (var s = await FileSystem.OpenAppPackageFileAsync("encounters/alola.json")) using (var r = new StreamReader(s)) db = await r.ReadToEndAsync();
        await using (var s = await FileSystem.OpenAppPackageFileAsync("maps/alola.places.json")) using (var r = new StreamReader(s)) places = await r.ReadToEndAsync();
        SKBitmap? image = null;
        await using (var s = await FileSystem.OpenAppPackageFileAsync("maps/alola.webp")) using (var m = new MemoryStream()) { await s.CopyToAsync(m); image = SKBitmap.Decode(m.ToArray()); }

        using var dbDoc = JsonDocument.Parse(db);
        using var placeDoc = JsonDocument.Parse(places);
        var root = dbDoc.RootElement;
        var versions = root.GetProperty("versions").EnumerateArray().Select(v => v.GetString() ?? "").ToArray();
        var methods = root.GetProperty("methods").EnumerateArray().Select(v => v.GetString() ?? "").ToArray();
        var locations = root.GetProperty("locations").EnumerateArray().Select(l => (Id: l.GetProperty("id").GetString() ?? "", Name: l.GetProperty("name").GetString() ?? "")).ToArray();
        var areas = root.GetProperty("areas").EnumerateArray().Select(a => (Location: a.GetProperty("location").GetInt32(), Name: a.GetProperty("name").GetString() ?? "")).ToArray();
        var byVersion = versions.Select(_ => new Dictionary<string, List<Row>>()).ToArray();
        foreach (var e in root.GetProperty("encounters").EnumerateArray())
        {
            var a = e.EnumerateArray().ToArray();
            var area = a[1].GetInt32();
            if (area < 0 || area >= areas.Length) continue;
            var location = locations[areas[area].Location].Id;
            var list = byVersion[a[0].GetInt32()];
            if (!list.TryGetValue(location, out var rows)) list[location] = rows = [];
            rows.Add(new Row(a[2].GetInt32(), a[3].GetInt32(), methods[a[4].GetInt32()], area, a[5].GetInt32(), a[6].GetInt32(), a[7].GetInt32()));
        }

        var data = new MapData
        {
            Versions = versions, Methods = methods, AreaNames = areas.Select(a => a.Name).ToArray(), ByVersion = byVersion,
            Image = image, Width = placeDoc.RootElement.GetProperty("width").GetSingle(), Height = placeDoc.RootElement.GetProperty("height").GetSingle(),
        };
        var names = locations.ToDictionary(l => l.Id, l => l.Name);
        foreach (var p in placeDoc.RootElement.GetProperty("places").EnumerateObject())
            data.Places.Add(new Place(p.Name, names.GetValueOrDefault(p.Name, p.Name), p.Value.GetProperty("x").GetSingle(), p.Value.GetProperty("y").GetSingle(), p.Value.GetProperty("sure").GetBoolean()));
        return _alola = data;
    }
}

public sealed class MapsView : SKCanvasView
{
    private static readonly GameStrings French = GameInfo.GetStrings("fr");
    private static readonly Dictionary<string, string> MethodLabels = new()
    {
        ["walk"] = "Hautes herbes", ["surf"] = "Surf", ["super-rod"] = "Super Canne", ["gift"] = "Cadeau", ["static"] = "Rencontre unique",
        ["sos"] = "Appel à l'aide", ["bubbling-spots"] = "Bulles", ["sos-from-bubbling-spot"] = "Appel (bulles)", ["island-scan"] = "Scan de l'île",
        ["berry-trees"] = "Arbres à baies", ["npc-trade"] = "Échange",
    };
    private static readonly SKColor Ink = SKColor.Parse("#2B3A42");
    private static readonly SKColor Accent = SKColor.Parse("#E9496B");

    private sealed class Table { public string PlaceId = ""; public float X, Y = float.NaN, Scroll, MaxScroll; public int Offset; public SKRect Rect; }
    private sealed record Hotspot(SKRect Rect, Action Action);

    private readonly ISpriteService _sprites;
    private readonly bool _fromDex;
    private MapData? _data;
    private SKImage? _image;
    private int _version;
    private int _species;
    private float _camX, _camY, _zoom, _rotation;
    private bool _rotationFree, _zoomedIn, _menu;
    private readonly List<Table> _tables = [];
    private readonly List<Hotspot> _hot = [];
    private readonly Dictionary<long, SKPoint> _pointers = [];
    private SKPoint _downAt;
    private long _downTime, _lastTap;
    private Table? _lastTapTable;
    private Table? _dragging;
    private bool _moved, _tableMove;
    private float _density = 1f;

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
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _data = await MapData.LoadAlolaAsync();
            _camX = _data.Width * 0.5f;
            _camY = _data.Height * 0.45f;
            _zoom = 0f; // set on the first paint, from the size of the screen
            MainThread.BeginInvokeOnMainThread(InvalidateSurface);
        }
        catch (Exception ex)
        {
            if (Tell is { } tell) await tell("Carte", "Impossible de charger la carte : " + ex.Message);
        }
    }

    // ── Camera ───────────────────────────────────────────────────────────────

    // The smallest zoom at which the map still fills the whole screen: no blue behind it.
    private float Fit(float w, float h)
    {
        if (_data is null) return 1f;
        if (MathF.Abs(_rotation) > 0.5f)
        {
            var diagonal = MathF.Sqrt(w * w + h * h);
            return diagonal / Math.Min(_data.Width, _data.Height);
        }
        return Math.Max(w / _data.Width, h / _data.Height);
    }

    private void ClampCamera(float w, float h)
    {
        if (_data is null) return;
        var rotated = MathF.Abs(_rotation) > 0.5f;
        var halfW = (rotated ? MathF.Sqrt(w * w + h * h) : w) / 2f / _zoom;
        var halfH = (rotated ? MathF.Sqrt(w * w + h * h) : h) / 2f / _zoom;
        _camX = halfW * 2f >= _data.Width ? _data.Width / 2f : Math.Clamp(_camX, halfW, _data.Width - halfW);
        _camY = halfH * 2f >= _data.Height ? _data.Height / 2f : Math.Clamp(_camY, halfH, _data.Height - halfH);
    }

    private SKPoint Project(float mx, float my, float w, float h)
    {
        var dx = (mx - _camX) * _zoom;
        var dy = (my - _camY) * _zoom;
        var (sin, cos) = MathF.SinCos(_rotation * MathF.PI / 180f);
        return new SKPoint(w / 2f + dx * cos - dy * sin, h / 2f + dx * sin + dy * cos);
    }

    private SKPoint Unrotate(float sx, float sy)
    {
        var (sin, cos) = MathF.SinCos(-_rotation * MathF.PI / 180f);
        return new SKPoint(sx * cos - sy * sin, sx * sin + sy * cos);
    }

    private void CenterOn(MapData.Place place, float zoomFactor)
    {
        _camX = place.X * (_data?.Width ?? 1f);
        _camY = place.Y * (_data?.Height ?? 1f);
        _zoom = Math.Max(zoomFactor, Fit((float)CanvasSize.Width, (float)CanvasSize.Height));
        _zoomedIn = true;
        ClampCamera((float)CanvasSize.Width, (float)CanvasSize.Height);
    }

    // ── Data of the current game ─────────────────────────────────────────────

    private List<MapData.Place> Markers()
    {
        if (_data is null) return [];
        var table = _data.ByVersion[_version];
        return [.. _data.Places.Where(p => table.TryGetValue(p.Id, out var rows) && (_species == 0 || rows.Any(r => r.Species == _species)))];
    }

    private static string SpeciesName(int species) => species > 0 && species < French.specieslist.Length ? French.specieslist[species] : "?";

    // ── Drawing ──────────────────────────────────────────────────────────────

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColor.Parse("#7FC6D8"));
        var w = e.Info.Width;
        var h = e.Info.Height;
        _density = Width > 0 ? (float)(w / Width) : 3f;
        var d = _density;
        _hot.Clear();
        if (_data?.Image is not { } image)
        {
            using var wait = Paint(Ink, 18 * d);
            canvas.DrawText("Chargement de la carte…", w / 2f, h / 2f, SKTextAlign.Center, Font(18 * d), wait);
            return;
        }
        if (_zoom <= 0f) _zoom = Fit(w, h) * 1.3f;
        _zoom = Math.Clamp(_zoom, Fit(w, h), Math.Max(Fit(w, h), 6f));
        ClampCamera(w, h);

        // Map.
        canvas.Save();
        canvas.Translate(w / 2f, h / 2f);
        canvas.RotateDegrees(_rotation);
        canvas.Scale(_zoom);
        canvas.Translate(-_camX, -_camY);
        _image ??= SKImage.FromBitmap(image);
        canvas.DrawImage(_image, 0f, 0f, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        canvas.Restore();

        var markers = Markers();
        var selected = _tables.Select(t => t.PlaceId).ToHashSet();
        foreach (var place in markers) DrawMarker(canvas, place, w, h, selected.Contains(place.Id));
        foreach (var table in _tables) DrawTable(canvas, table, w, h);
        DrawInterface(canvas, w, h, markers);
    }

    private void DrawMarker(SKCanvas canvas, MapData.Place place, float w, float h, bool lit)
    {
        var d = _density;
        var p = Project(place.X * _data!.Width, place.Y * _data.Height, w, h);
        if (p.X < -50 || p.Y < -50 || p.X > w + 50 || p.Y > h + 50) return;
        var r = (lit ? 26f : 20f) * d;
        using var halo = new SKPaint { Color = lit ? Accent : SKColors.White, IsAntialias = true };
        canvas.DrawCircle(p, r + 3 * d, halo);
        using var fill = new SKPaint { Color = SKColor.Parse("#FFF4C2"), IsAntialias = true };
        canvas.DrawCircle(p, r, fill);
        if (_species > 0)
        {
            var bitmap = _sprites.GetSprite(_species, FirstForm(place.Id), false);
            if (bitmap is null) _sprites.Warm(_species, FirstForm(place.Id), false, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
            else canvas.DrawBitmap(bitmap, new SKRect(p.X - r * 1.3f, p.Y - r * 1.3f, p.X + r * 1.3f, p.Y + r * 1.3f), null);
        }
        else
        {
            using var dot = new SKPaint { Color = Accent, IsAntialias = true };
            canvas.DrawCircle(p, r * 0.45f, dot);
        }
        var id = place.Id;
        _hot.Add(new Hotspot(new SKRect(p.X - r - 8 * d, p.Y - r - 8 * d, p.X + r + 8 * d, p.Y + r + 8 * d), () => OpenTable(id)));
    }

    private int FirstForm(string placeId) =>
        _data!.ByVersion[_version].GetValueOrDefault(placeId)?.FirstOrDefault(r => r.Species == _species)?.Form ?? 0;

    private void OpenTable(string placeId)
    {
        if (_tables.Any(t => t.PlaceId == placeId)) return;
        if (_tables.Count >= 3) _tables.RemoveAt(0);
        var n = _tables.Count;
        _tables.Add(new Table { PlaceId = placeId, Offset = n });
        InvalidateSurface();
    }

    // Layout of the Figma frame (1080 x 2452 units): u scales it to the screen, top items hang from the top, bottom ones from the bottom.
    private static readonly Dictionary<string, SKBitmap?> Ui = [];
    private static SKBitmap? UiImage(string name)
    {
        if (Ui.TryGetValue(name, out var cached)) return cached;
        SKBitmap? bitmap = null;
        try { using var stream = FileSystem.OpenAppPackageFileAsync(name.Contains('/') ? name + ".png" : $"maps/ui/{name}.png").GetAwaiter().GetResult(); bitmap = SKBitmap.Decode(stream); }
        catch { /* no drawing from the designer yet: a plain stand-in is drawn */ }
        return Ui[name] = bitmap;
    }

    private static string MethodIcon(string method) => method switch
    {
        "walk" => "methode_hautes_herbes", "surf" => "methode_surf", "super-rod" => "methode_canne", "gift" => "methode_cadeau",
        "island-scan" => "methode_scan", "berry-trees" => "methode_baies", "sos" or "sos-from-bubbling-spot" => "sos", _ => "methode_" + method,
    };

    private bool Asset(SKCanvas canvas, string name, SKRect rect)
    {
        if (UiImage(name) is not { } bitmap) return false;
        canvas.DrawBitmap(bitmap, rect, null);
        return true;
    }

    private void DrawTable(SKCanvas canvas, Table table, float w, float h)
    {
        var u = _density * (float)Width / 1080f;
        var place = _data!.Places.FirstOrDefault(p => p.Id == table.PlaceId);
        if (place is null) return;
        var rows = _data.ByVersion[_version].GetValueOrDefault(table.PlaceId) ?? [];
        var groups = rows.GroupBy(r => (r.Area, r.Method)).OrderBy(g => g.Key.Area).ThenBy(g => g.Key.Method).ToList();
        var panelW = 562f * u;
        float rowH = 73f * u, gap = 4f * u, band = 56f * u, headTop = 66f * u, headH = 122f * u;
        var lines = groups.Select(g => g.GroupBy(r => (r.Species, r.Form)).OrderByDescending(x => x.Sum(r => r.Rate)).ToList()).ToList();
        var contentH = lines.Sum(l => band + gap + l.Count * (rowH + gap));
        var maxPanel = 722f * u;
        var panelH = Math.Min(maxPanel, headTop + headH + gap + contentH + 12 * u);
        if (float.IsNaN(table.Y)) { table.X = (w - panelW) / 2f; table.Y = h - (2452f - 2146f) * u - panelH - table.Offset * 60f * u; }
        table.X = Math.Clamp(table.X, 0, Math.Max(0, w - panelW));
        table.Y = Math.Clamp(table.Y, 0, Math.Max(0, h - panelH));
        var rect = new SKRect(table.X, table.Y, table.X + panelW, table.Y + panelH);
        table.Rect = rect;
        var viewH = panelH - (headTop + headH + gap) - 8 * u;
        table.MaxScroll = Math.Max(0, contentH - viewH);
        table.Scroll = Math.Clamp(table.Scroll, 0, table.MaxScroll);

        using var glass = new SKPaint { Color = new SKColor(215, 215, 215, 51), IsAntialias = true };
        canvas.DrawRoundRect(rect, 30 * u, 30 * u, glass);
        using var title = Paint(SKColor.Parse("#2C6BE0"), 0);
        canvas.DrawText(place.Name, rect.MidX, rect.Top + 46 * u, SKTextAlign.Center, Font(40 * u, true), title);

        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var cream = new SKPaint { Color = new SKColor(255, 241, 200, 235), IsAntialias = true };
        using var grey = new SKPaint { Color = new SKColor(252, 252, 252, 193), IsAntialias = true };
        using var greenBand = new SKPaint { Color = new SKColor(142, 232, 110), IsAntialias = true };
        using var ink = Paint(Ink, 0);
        using var soft = Paint(SKColor.Parse("#5C6B74"), 0);
        float x0 = rect.Left + 12 * u, c1 = 281 * u, c2 = 99 * u, c3 = 150 * u;
        var y0 = rect.Top + headTop;
        void Cell(SKRect r, SKPaint fill) => canvas.DrawRoundRect(r, 8 * u, 8 * u, fill);
        var headRects = new[]
        {
            (new SKRect(x0, y0, x0 + c1, y0 + headH), "Pokémon"),
            (new SKRect(x0 + c1 + gap, y0, x0 + c1 + gap + c2, y0 + headH), "Niveau"),
            (new SKRect(x0 + c1 + c2 + 2 * gap, y0, x0 + c1 + c2 + c3 + 2 * gap, y0 + headH), "Taux"),
        };
        foreach (var (r, label) in headRects)
        {
            Cell(r, white);
            canvas.DrawText(label, r.MidX, r.MidY + 12 * u, SKTextAlign.Center, Font(34 * u), ink);
        }

        canvas.Save();
        var view = new SKRect(rect.Left, y0 + headH + gap, rect.Right, rect.Bottom - 8 * u);
        canvas.ClipRect(view);
        var y = view.Top - table.Scroll;
        for (var g = 0; g < groups.Count; g++)
        {
            var group = groups[g];
            canvas.DrawRoundRect(new SKRect(x0, y, x0 + c1 + c2 + c3 + 4 * gap, y + band), 8 * u, 8 * u, greenBand);
            var label = MethodLabels.GetValueOrDefault(group.Key.Method, group.Key.Method);
            var area = _data.AreaNames[group.Key.Area];
            if (area.Length > 0) label += $" · {char.ToUpper(area[0])}{area[1..]}";
            var mid = x0 + (c1 + c2 + c3 + 4 * gap) / 2f;
            if (UiImage(MethodIcon(group.Key.Method)) is { } methodBitmap)
            {
                var iconH = 50f * u;
                var iconW = iconH * methodBitmap.Width / methodBitmap.Height;
                canvas.DrawBitmap(methodBitmap, new SKRect(mid - 150 * u, y + 3 * u, mid - 150 * u + iconW, y + 3 * u + iconH), null);
            }
            canvas.DrawText(label, mid + 20 * u, y + 40 * u, SKTextAlign.Center, Font(32 * u, true), ink);
            y += band + gap;
            foreach (var line in lines[g])
            {
                var species = line.Key.Species;
                var rowRect = new SKRect(x0, y, x0 + c1, y + rowH);
                if (rowRect.Bottom > view.Top && rowRect.Top < view.Bottom)
                {
                    var chosen = species == _species;
                    Cell(rowRect, chosen ? cream : grey);
                    var bitmap = _sprites.GetSprite(species, line.Key.Form, false);
                    if (bitmap is null) _sprites.Warm(species, line.Key.Form, false, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
                    else canvas.DrawBitmap(bitmap, new SKRect(rowRect.Left + 89 * u, y + 9 * u, rowRect.Left + 144 * u, y + 64 * u), null);
                    canvas.DrawText($"{species:0000}", rowRect.Left + 17 * u, y + 47 * u, SKTextAlign.Left, Font(30 * u), soft);
                    canvas.DrawText(SpeciesName(species), rowRect.Left + 151 * u, y + 47 * u, SKTextAlign.Left, Font(30 * u, chosen), ink);
                    var levelRect = new SKRect(x0 + c1 + gap, y, x0 + c1 + gap + c2, y + rowH);
                    Cell(levelRect, grey);
                    var min = line.Min(r => r.Min);
                    var max = line.Max(r => r.Max);
                    canvas.DrawText(min == max ? $"{min}" : $"{min}-{max}", levelRect.MidX, y + 47 * u, SKTextAlign.Center, Font(32 * u), ink);
                    var rateRect = new SKRect(x0 + c1 + c2 + 2 * gap, y, x0 + c1 + c2 + c3 + 2 * gap, y + rowH);
                    Cell(rateRect, grey);
                    canvas.DrawText($"{line.Sum(r => r.Rate)} %", rateRect.MidX, y + 47 * u, SKTextAlign.Center, Font(32 * u), ink);
                    var clipped = SKRect.Intersect(rowRect, view);
                    if (!clipped.IsEmpty) _hot.Add(new Hotspot(clipped, () => { _species = species; InvalidateSurface(); }));
                }
                y += rowH + gap;
            }
        }
        canvas.Restore();
    }

    private void DrawInterface(SKCanvas canvas, float w, float h, List<MapData.Place> markers)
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
        canvas.DrawText(_data!.VersionNames[_version], bar.Left + 440 * u, bar.Top + 71 * u, SKTextAlign.Center, Font(46 * u, true), whiteText);
        _hot.Add(new Hotspot(bar, () => { _menu = true; InvalidateSurface(); }));
        _hot.Add(new Hotspot(R(640, 24, 116, 108, false), () => SetVersion(_version ^ 1)));

        // Compass, top right: it keeps pointing north.
        var compass = At("boussole", 983, 30, false);
        if (compass.Width > 0)
        {
            canvas.Save();
            canvas.RotateDegrees(_rotation, compass.MidX, compass.MidY);
            Asset(canvas, "boussole", compass);
            canvas.Restore();
        }
        canvas.DrawText(_rotationFree ? "libre" : "fixe", compass.MidX, compass.Bottom + 28 * u, SKTextAlign.Center, Font(24 * u, true), whiteText);
        _hot.Add(new Hotspot(new SKRect(compass.Left - 30 * u, compass.Top - 10 * u, compass.Right + 30 * u, compass.Bottom + 40 * u), () =>
        {
            _rotationFree = !_rotationFree;
            if (!_rotationFree) _rotation = 0f;
            InvalidateSurface();
        }));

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
        _hot.Add(new Hotspot(help, () => _ = Tell?.Invoke("Légende", "Les zones colorées sont les lieux où l'on rencontre des Pokémon.\nTouche une zone pour ouvrir son tableau, touche un Pokémon du tableau pour le suivre.\nGlisse dans un tableau pour le faire défiler, appui long pour le déplacer, double appui pour le fermer.")));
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
            canvas.DrawText(SpeciesName(_species), box.MidX, box.Bottom - 6 * u, SKTextAlign.Center, Font(32 * u, true), whiteText);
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
    private static readonly Dictionary<(int, bool), SKFont> Fonts = [];
    private static SKFont Font(float size, bool bold = false)
    {
        var key = ((int)MathF.Round(size * 2f), bold);
        if (!Fonts.TryGetValue(key, out var font))
            Fonts[key] = font = new SKFont(SKTypeface.FromFamilyName(null, bold ? SKFontStyle.Bold : SKFontStyle.Normal), size);
        return font;
    }

    // ── Actions ──────────────────────────────────────────────────────────────

    private async Task ChooseGameAsync()
    {
        if (Choose is null || _data is null) return;
        var picked = await Choose("Jeu", _data.VersionNames);
        var index = Array.IndexOf(_data.VersionNames, picked);
        if (index < 0) return;
        _version = index;
        _tables.Clear();
        MainThread.BeginInvokeOnMainThread(InvalidateSurface);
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
        MainThread.BeginInvokeOnMainThread(() => { _species = found; _tables.Clear(); GoToFirst(); InvalidateSurface(); });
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

    private void GoToFirst()
    {
        var first = Markers().OrderBy(p => p.X).FirstOrDefault();
        if (first is not null) { CenterOn(first, 2f); OpenTable(first.Id); }
    }

    private void StepPlace(List<MapData.Place> markers, int step)
    {
        if (markers.Count == 0) return;
        var ordered = markers.OrderBy(p => p.X).ToList();
        var current = _tables.Count > 0 ? ordered.FindIndex(p => p.Id == _tables[^1].PlaceId) : -1;
        var next = ordered[((current + step) % ordered.Count + ordered.Count) % ordered.Count];
        CenterOn(next, 2f);
        OpenTable(next.Id);
        InvalidateSurface();
    }

    private void ToggleZoom()
    {
        var w = (float)CanvasSize.Width;
        var h = (float)CanvasSize.Height;
        if (_zoomedIn)
        {
            _zoom = Fit(w, h);
            _camX = _data!.Width / 2f;
            _camY = _data.Height / 2f;
            _zoomedIn = false;
        }
        else
        {
            var target = _tables.Count > 0 ? _data!.Places.FirstOrDefault(p => p.Id == _tables[^1].PlaceId) : Markers().OrderBy(p => p.X).FirstOrDefault();
            if (target is not null) CenterOn(target, 2f);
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
                    if (oldDist > 10 && newDist > 10) _zoom *= newDist / oldDist;
                    if (_rotationFree)
                    {
                        var a0 = MathF.Atan2(before.Y - other.Y, before.X - other.X);
                        var a1 = MathF.Atan2(p.Y - other.Y, p.X - other.X);
                        _rotation += (a1 - a0) * 180f / MathF.PI;
                    }
                    _moved = true;
                    _zoomedIn = _zoom > Fit(w, (float)CanvasSize.Height) * 1.5f;
                }
                else if (_dragging is { } table)
                {
                    if (now - _downTime >= 350 || _tableMove) { _tableMove = true; table.X += p.X - before.X; table.Y += p.Y - before.Y; _moved = true; }
                    else if (Dist(p, _downAt) > 12 * _density) { table.Scroll -= p.Y - before.Y; _moved = true; }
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
                if (_pointers.Remove(e.Id) && _pointers.Count == 0 && !_moved && now - _downTime < 400) Tap(p, now);
                _dragging = null;
                break;
            case SKTouchAction.Cancelled:
                _pointers.Remove(e.Id);
                _dragging = null;
                break;
        }
    }

    private void Tap(SKPoint p, long now)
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
            if (!_hot[i].Rect.Contains(p)) continue;
            _hot[i].Action();
            return;
        }
    }

    private static float Dist(SKPoint a, SKPoint b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
