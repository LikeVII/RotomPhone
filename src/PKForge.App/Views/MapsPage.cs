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

    private sealed class Table { public string PlaceId = ""; public float X, Y; public float Height; }
    private sealed record Hotspot(SKRect Rect, Action Action);

    private readonly ISpriteService _sprites;
    private readonly bool _fromDex;
    private MapData? _data;
    private SKImage? _image;
    private int _version;
    private int _species;
    private float _camX, _camY, _zoom, _rotation;
    private bool _rotationFree, _zoomedIn;
    private readonly List<Table> _tables = [];
    private readonly List<Hotspot> _hot = [];
    private readonly Dictionary<long, SKPoint> _pointers = [];
    private SKPoint _downAt;
    private long _downTime, _lastTap;
    private Table? _lastTapTable;
    private Table? _dragging;
    private bool _moved;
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

    private float Fit(float w, float h) => _data is null ? 1f : Math.Min(w / _data.Width, h / _data.Height);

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
        _zoom = Fit((float)CanvasSize.Width, (float)CanvasSize.Height) * zoomFactor;
        _zoomedIn = zoomFactor > 1.5f;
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
        if (_zoom <= 0f) _zoom = Fit(w, h) * 2.2f;
        _zoom = Math.Clamp(_zoom, Fit(w, h) * 0.8f, Fit(w, h) * 10f);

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
        _tables.Add(new Table { PlaceId = placeId, X = (12f + n * 28f) * _density, Y = (90f + n * 40f) * _density });
        InvalidateSurface();
    }

    private void DrawTable(SKCanvas canvas, Table table, float w, float h)
    {
        var d = _density;
        var place = _data!.Places.FirstOrDefault(p => p.Id == table.PlaceId);
        if (place is null) return;
        var rows = _data.ByVersion[_version].GetValueOrDefault(table.PlaceId) ?? [];
        var tw = Math.Min(w - 24 * d, 380 * d);
        var rowH = 36 * d;
        var headH = 36 * d;
        var groups = rows.GroupBy(r => (r.Area, r.Method)).OrderBy(g => g.Key.Area).ThenBy(g => g.Key.Method).ToList();
        var height = 44 * d + groups.Sum(g => headH + g.Select(r => (r.Species, r.Form)).Distinct().Count() * rowH) + 8 * d;
        table.Height = height;
        table.X = Math.Clamp(table.X, 0, Math.Max(0, w - tw));
        table.Y = Math.Clamp(table.Y, 0, Math.Max(0, h - 120 * d));
        var rect = new SKRect(table.X, table.Y, table.X + tw, table.Y + Math.Min(height, h - table.Y - 110 * d));
        using var back = new SKPaint { Color = SKColor.Parse("#F4FAFB"), IsAntialias = true };
        canvas.DrawRoundRect(rect, 22 * d, 22 * d, back);
        canvas.Save();
        canvas.ClipRoundRect(new SKRoundRect(rect, 22 * d), SKClipOperation.Intersect, true);
        using var head = new SKPaint { Color = Accent, IsAntialias = true };
        canvas.DrawRect(new SKRect(rect.Left, rect.Top, rect.Right, rect.Top + 40 * d), head);
        using var white = Paint(SKColors.White, 0);
        canvas.DrawText(place.Name, rect.Left + 16 * d, rect.Top + 28 * d, SKTextAlign.Left, Font(20 * d, true), white);
        var y = rect.Top + 44 * d;
        using var ink = Paint(Ink, 0);
        using var soft = Paint(SKColor.Parse("#6B7C85"), 0);
        using var band = new SKPaint { Color = SKColor.Parse("#8ED081"), IsAntialias = true };
        foreach (var group in groups)
        {
            canvas.DrawRect(new SKRect(rect.Left, y, rect.Right, y + headH - 4 * d), band);
            var label = MethodLabels.GetValueOrDefault(group.Key.Method, group.Key.Method);
            var area = _data.AreaNames[group.Key.Area];
            canvas.DrawText(area.Length > 0 ? $"{label} · {char.ToUpper(area[0])}{area[1..]}" : label, rect.Left + 16 * d, y + 24 * d, SKTextAlign.Left, Font(16 * d, true), ink);
            canvas.DrawText("Niv.", rect.Right - 110 * d, y + 24 * d, SKTextAlign.Right, Font(14 * d), soft);
            canvas.DrawText("Taux", rect.Right - 16 * d, y + 24 * d, SKTextAlign.Right, Font(14 * d), soft);
            y += headH;
            // The same Pokémon on several slots: one line, rates added.
            foreach (var line in group.GroupBy(r => (r.Species, r.Form)).OrderByDescending(g => g.Sum(r => r.Rate)))
            {
                if (y > rect.Bottom) break;
                var species = line.Key.Species;
                var bitmap = _sprites.GetSprite(species, line.Key.Form, false);
                if (bitmap is null) _sprites.Warm(species, line.Key.Form, false, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
                else canvas.DrawBitmap(bitmap, new SKRect(rect.Left + 40 * d, y, rect.Left + 40 * d + rowH, y + rowH));
                var chosen = species == _species;
                canvas.DrawText($"{species:0000}", rect.Left + 12 * d, y + 24 * d, SKTextAlign.Left, Font(12 * d), soft);
                canvas.DrawText(SpeciesName(species), rect.Left + 40 * d + rowH + 4 * d, y + 24 * d, SKTextAlign.Left, Font(16 * d, chosen), chosen ? head : ink);
                var min = line.Min(r => r.Min);
                var max = line.Max(r => r.Max);
                canvas.DrawText(min == max ? $"{min}" : $"{min}-{max}", rect.Right - 110 * d, y + 24 * d, SKTextAlign.Right, Font(15 * d), ink);
                canvas.DrawText($"{line.Sum(r => r.Rate)} %", rect.Right - 16 * d, y + 24 * d, SKTextAlign.Right, Font(15 * d), ink);
                var rowRect = new SKRect(rect.Left, y, rect.Right, y + rowH);
                _hot.Add(new Hotspot(rowRect, () => { _species = species; InvalidateSurface(); }));
                y += rowH;
            }
        }
        canvas.Restore();
    }

    private void DrawInterface(SKCanvas canvas, float w, float h, List<MapData.Place> markers)
    {
        var d = _density;
        var inset = 12 * d;
        // Top: game.
        var gameRect = new SKRect(inset, 40 * d, inset + 200 * d, 40 * d + 40 * d);
        Button(canvas, gameRect, _data!.VersionNames[_version] + " ▾", () => _ = ChooseGameAsync());

        // Compass.
        var c = new SKPoint(w - 40 * d, 62 * d);
        using var disk = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawCircle(c, 26 * d, disk);
        canvas.Save();
        canvas.Translate(c.X, c.Y);
        canvas.RotateDegrees(_rotation);
        using var north = new SKPaint { Color = Accent, IsAntialias = true };
        using var south = new SKPaint { Color = SKColor.Parse("#9AA7AE"), IsAntialias = true };
        using var up = new SKPath(); up.MoveTo(0, -20 * d); up.LineTo(-8 * d, 0); up.LineTo(8 * d, 0); up.Close();
        using var down = new SKPath(); down.MoveTo(0, 20 * d); down.LineTo(-8 * d, 0); down.LineTo(8 * d, 0); down.Close();
        canvas.DrawPath(up, north);
        canvas.DrawPath(down, south);
        canvas.Restore();
        using var state = Paint(Ink, 0);
        canvas.DrawText(_rotationFree ? "libre" : "fixe", c.X, c.Y + 42 * d, SKTextAlign.Center, Font(12 * d), state);
        _hot.Add(new Hotspot(new SKRect(c.X - 30 * d, c.Y - 30 * d, c.X + 30 * d, c.Y + 30 * d), () =>
        {
            _rotationFree = !_rotationFree;
            if (!_rotationFree) _rotation = 0f;
            InvalidateSurface();
        }));

        // Unavailable.
        if (_species > 0 && markers.Count == 0)
        {
            var box = new SKRect(w / 2f - 110 * d, h / 2f - 26 * d, w / 2f + 110 * d, h / 2f + 26 * d);
            using var yellow = new SKPaint { Color = SKColor.Parse("#FFD84A"), IsAntialias = true };
            canvas.DrawRoundRect(box, 14 * d, 14 * d, yellow);
            using var text = Paint(Ink, 0);
            canvas.DrawText("Indisponible", box.MidX, box.MidY + 7 * d, SKTextAlign.Center, Font(22 * d, true), text);
        }

        // Bottom row.
        var bottom = h - 24 * d;
        var size = 52 * d;
        Button(canvas, new SKRect(inset, bottom - size, inset + size, bottom), "?", () => _ = Tell?.Invoke("Légende", "Point jaune : lieu de rencontre.\nPoint rouge : lieu sans Pokémon choisi.\nTouche un lieu pour voir ses rencontres, touche un Pokémon du tableau pour le choisir.\nAppui long sur un tableau pour le déplacer, double appui pour le fermer."));
        Button(canvas, new SKRect(w / 2f - size / 2f, bottom - size, w / 2f + size / 2f, bottom), "✕", () => Close?.Invoke(), Accent, SKColors.White);
        Button(canvas, new SKRect(w - inset - 110 * d, bottom - size, w - inset, bottom), _zoomedIn ? "Dézoomer" : "Zoomer", ToggleZoom);
        if (!_fromDex) Button(canvas, new SKRect(w - inset - size, bottom - size * 2 - 10 * d, w - inset, bottom - size - 10 * d), "🔍", () => _ = SearchAsync());

        // Species selector and place arrows.
        var row2 = bottom - size - 12 * d;
        if (_species > 0)
        {
            Button(canvas, new SKRect(inset, row2 - 44 * d, inset + 44 * d, row2), "‹", () => StepSpecies(-1));
            Button(canvas, new SKRect(inset + 48 * d, row2 - 44 * d, inset + 220 * d, row2), SpeciesName(_species), () => { });
            Button(canvas, new SKRect(inset + 224 * d, row2 - 44 * d, inset + 268 * d, row2), "›", () => StepSpecies(1));
            Button(canvas, new SKRect(w - inset - 96 * d, row2 - 44 * d, w - inset - 50 * d, row2), "◀", () => StepPlace(markers, -1));
            Button(canvas, new SKRect(w - inset - 44 * d, row2 - 44 * d, w - inset, row2), "▶", () => StepPlace(markers, 1));
        }
    }

    private void Button(SKCanvas canvas, SKRect rect, string label, Action action, SKColor? fill = null, SKColor? ink = null)
    {
        var d = _density;
        using var back = new SKPaint { Color = fill ?? new SKColor(255, 255, 255, 235), IsAntialias = true };
        canvas.DrawRoundRect(rect, rect.Height / 2f, rect.Height / 2f, back);
        using var text = Paint(ink ?? Ink, 0);
        canvas.DrawText(label, rect.MidX, rect.MidY + 6 * d, SKTextAlign.Center, Font(Math.Min(18 * d, rect.Height * 0.45f), true), text);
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
        if (first is not null) { CenterOn(first, 3f); OpenTable(first.Id); }
    }

    private void StepPlace(List<MapData.Place> markers, int step)
    {
        if (markers.Count == 0) return;
        var ordered = markers.OrderBy(p => p.X).ToList();
        var current = _tables.Count > 0 ? ordered.FindIndex(p => p.Id == _tables[^1].PlaceId) : -1;
        var next = ordered[((current + step) % ordered.Count + ordered.Count) % ordered.Count];
        CenterOn(next, 3f);
        OpenTable(next.Id);
        InvalidateSurface();
    }

    private void ToggleZoom()
    {
        var w = (float)CanvasSize.Width;
        var h = (float)CanvasSize.Height;
        if (_zoomedIn)
        {
            _zoom = Fit(w, h) * 1.1f;
            _camX = _data!.Width / 2f;
            _camY = _data.Height / 2f;
            _zoomedIn = false;
        }
        else
        {
            var target = _tables.Count > 0 ? _data!.Places.FirstOrDefault(p => p.Id == _tables[^1].PlaceId) : Markers().OrderBy(p => p.X).FirstOrDefault();
            if (target is not null) CenterOn(target, 3f);
            else { _zoom *= 2f; _zoomedIn = true; }
        }
        InvalidateSurface();
    }

    // ── Touch ────────────────────────────────────────────────────────────────

    private Table? TableAt(SKPoint p, float w)
    {
        var tw = Math.Min(w - 24 * _density, 380 * _density);
        for (var i = _tables.Count - 1; i >= 0; i--)
        {
            var t = _tables[i];
            if (p.X >= t.X && p.X <= t.X + tw && p.Y >= t.Y && p.Y <= t.Y + Math.Min(t.Height, 600 * _density)) return t;
        }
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
                    _downAt = p; _downTime = now; _moved = false;
                    _dragging = TableAt(p, w);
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
                    if (now - _downTime >= 350) { table.X += p.X - before.X; table.Y += p.Y - before.Y; _moved = true; }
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
        var tableHit = TableAt(p, (float)CanvasSize.Width);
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
