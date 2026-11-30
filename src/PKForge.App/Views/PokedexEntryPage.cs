using PKForge.App.Services;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>The page of one Pokémon: swipe left or right for the previous or next one in the list, tap Quitter to go back.</summary>
public sealed class PokedexEntryPage : ContentPage
{
    public PokedexEntryPage(IReadOnlyList<DexLine> list, int index)
    {
        NavigationPage.SetHasNavigationBar(this, false);
        BackgroundColor = Color.FromArgb("#E5435F");
        var view = new PokedexEntryView(list, index) { Close = () => _ = Navigation.PopAsync() };
        Content = view;
    }
}

/// <summary>Skia drawing of the Pokémon page, in the design units of the 1080-wide Figma frame.</summary>
public sealed class PokedexEntryView : SKCanvasView
{
    private const float DesignW = 1080f, Inset = 40f;
    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private static readonly SKColor Band = SKColor.Parse("#E9496B");
    private static readonly SKColor BandSoft = SKColor.Parse("#F3A6B3");
    private static readonly SKColor Ink = SKColor.Parse("#2B3A42");
    private const string Pok = "rotomphone/pokedex/";

    private static readonly string[] TypeFiles =
    [
        "normal", "fighting", "flying", "poison", "ground", "rock", "bug", "ghost", "steel",
        "fire", "water", "grass", "electric", "psychic", "ice", "dragon", "dark", "fairy",
    ];

    // Attack type → (double damage, half damage, no damage), PKHeX type order.
    private static readonly (string Super, string Half, string None)[] Chart =
    [
        ("", "rock steel", "ghost"),
        ("normal ice rock dark steel", "flying poison bug psychic fairy", "ghost"),
        ("fighting bug grass", "rock steel electric", ""),
        ("grass fairy", "poison ground rock ghost", "steel"),
        ("poison rock steel fire electric", "bug grass", "flying"),
        ("flying bug fire ice", "fighting ground steel", ""),
        ("grass psychic dark", "fighting flying poison ghost steel fire fairy", ""),
        ("ghost psychic", "dark", "normal"),
        ("rock ice fairy", "steel fire water electric", ""),
        ("bug steel grass ice", "rock fire water dragon", ""),
        ("ground rock fire", "water grass dragon", ""),
        ("ground rock water", "flying poison bug steel fire grass dragon", ""),
        ("flying water", "grass electric dragon", "ground"),
        ("fighting poison", "steel psychic", "dark"),
        ("flying ground grass dragon", "steel fire water ice", ""),
        ("dragon", "steel", "fairy"),
        ("ghost psychic", "fighting dark fairy", ""),
        ("fighting dragon dark", "poison steel fire", ""),
    ];

    // PokeAPI version name → stamp file, oldest first.
    private static readonly (string Version, string Stamp)[] Games =
    [
        ("red", "rouge"), ("blue", "bleu"), ("yellow", "jaune"), ("gold", "or"), ("silver", "argent"), ("crystal", "cristal"),
        ("ruby", "rubis"), ("sapphire", "saphir"), ("emerald", "emeraude"), ("firered", "rouge_feu"), ("leafgreen", "vert_feuille"),
        ("diamond", "diamant"), ("pearl", "perle"), ("platinum", "platine"), ("heartgold", "heart_gold"), ("soulsilver", "soul_silver"),
        ("black", "noir"), ("white", "blanc"), ("black-2", "noir2"), ("white-2", "blanc2"), ("x", "x"), ("y", "y"),
        ("omega-ruby", "rubis_omega"), ("alpha-sapphire", "saphir_alpha"), ("sun", "soleil"), ("moon", "lune"),
        ("ultra-sun", "ultra_soleil"), ("ultra-moon", "ultra_lune"), ("lets-go-pikachu", "letsgo_pikachu"), ("lets-go-eevee", "letsgo_evolie"),
        ("sword", "epee"), ("shield", "bouclier"), ("brilliant-diamond", "diamant_etincelant"), ("shining-pearl", "perle_scintillante"),
        ("legends-arceus", "legends_arceus"), ("scarlet", "ecarlate"), ("violet", "violet"), ("legends-za", "legends_za"),
    ];

    private static readonly string[] TypeLabels =
    [
        "Normal", "Combat", "Vol", "Poison", "Sol", "Roche", "Insecte", "Spectre", "Acier",
        "Feu", "Eau", "Plante", "Électrik", "Psy", "Glace", "Dragon", "Ténèbres", "Fée",
    ];

    private readonly IReadOnlyList<DexLine> _list;
    private int _index;
    private DexDetail? _detail;
    private bool _detailFailed;
    private bool _shiny;
    private string _lang = "fr";
    private string? _version;
    private bool _picker;

    private readonly Dictionary<string, SKImage> _images = [];
    private readonly HashSet<string> _loading = [];
    private readonly Dictionary<string, SKImage> _art = [];
    private readonly HashSet<string> _artLoading = [];
    private readonly List<(SKRect Rect, Action Tap)> _hits = [];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly List<(long T, float Y)> _samples = [];
    private IDispatcherTimer? _timer;
    private float _scroll, _velocity, _contentH = 4600f;
    private long _lastTick;
    private SKPoint _press, _finger;
    private bool _down, _moved, _vertical, _horizontal;

    public PokedexEntryView(IReadOnlyList<DexLine> list, int index)
    {
        _list = list;
        _index = Math.Clamp(index, 0, Math.Max(0, list.Count - 1));
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
        LoadDetail();
    }

    public Action? Close { get; set; }

    private DexLine Entry => _list[_index];

    private float K => CanvasSize.Width > 0 ? CanvasSize.Width / DesignW : 1f;

    private float MaxScroll => Math.Max(0f, _contentH + Inset - CanvasSize.Height / K);

    private void LoadDetail()
    {
        var species = Entry.Number;
        _detail = null;
        _detailFailed = false;
        _version = null;
        _picker = false;
        _ = Task.Run(async () =>
        {
            var detail = await DexInfo.GetAsync(species).ConfigureAwait(false);
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (Entry.Number != species) return;
                _detail = detail;
                _detailFailed = detail is null;
                InvalidateSurface();
            });
        });
        InvalidateSurface();
    }

    private void Go(int delta)
    {
        var next = _index + delta;
        if (next < 0 || next >= _list.Count) return;
        _index = next;
        _scroll = 0f;
        _shiny = false;
        LoadDetail();
    }

    private void Open(int species)
    {
        for (var i = 0; i < _list.Count; i++)
        {
            if (_list[i].Number != species) continue;
            _index = i;
            _scroll = 0f;
            _shiny = false;
            LoadDetail();
            return;
        }
        _ = Application.Current?.Windows.FirstOrDefault()?.Page?.DisplayAlertAsync("Pokédex", "Ce Pokémon est masqué par la recherche en cours.", "OK");
    }

    // ── Pictures ─────────────────────────────────────────────────────────────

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

    private SKImage? Artwork(int species, bool shiny)
    {
        var key = $"{species}{(shiny ? "s" : "")}";
        if (_art.TryGetValue(key, out var image)) return image;
        if (!_artLoading.Add(key)) return null;
        _ = Task.Run(async () =>
        {
            SKImage? loaded = null;
            try
            {
                if (await DexArt.GetAsync(species, shiny) is { } path)
                {
                    using var bitmap = SKBitmap.Decode(path);
                    if (bitmap is not null) loaded = SKImage.FromBitmap(bitmap);
                }
            }
            catch (Exception error)
            {
                AppLog.Warn("dex", $"Artwork {key} failed: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (loaded is not null) _art[key] = loaded;
                InvalidateSurface();
            });
        });
        return null;
    }

    // ── Painting ─────────────────────────────────────────────────────────────

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var k = e.Info.Width / DesignW;
        canvas.Clear(SKColor.Parse("#E5435F"));
        _hits.Clear();

        if (Img(Pok + "pokedex_pattern_background.webp") is { } back)
        {
            var h = back.Height * (e.Info.Width / (float)back.Width);
            for (var y = -(_scroll * k % h); y < e.Info.Height; y += h)
                canvas.DrawImage(back, new SKRect(0, y, e.Info.Width, y + h), Smooth);
        }

        canvas.Save();
        canvas.Scale(k);
        canvas.Translate(0f, Inset - _scroll);
        _contentH = DrawPage(canvas);
        canvas.Restore();
    }

    private float DrawPage(SKCanvas canvas)
    {
        var entry = Entry;
        using var font = new SKFont(RotomFont.Face, 40f) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
        using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var ink = new SKPaint { Color = Ink, IsAntialias = true };
        using var band = new SKPaint { Color = Band, IsAntialias = true };
        using var soft = new SKPaint { Color = BandSoft, IsAntialias = true };
        using var glass = new SKPaint { Color = SKColors.White.WithAlpha(110), IsAntialias = true };
        using var pale = new SKPaint { Color = SKColors.White.WithAlpha(235), IsAntialias = true };
        using var line = new SKPaint { Color = SKColor.Parse("#B02B4A").WithAlpha(150), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f };

        void Text(string text, float x, float baseline, float size, SKPaint paint, SKTextAlign align = SKTextAlign.Center)
        {
            font.Size = size;
            canvas.DrawText(text, x, baseline, align, font, paint);
        }

        void Draw(string path, SKRect rect, float alpha = 1f)
        {
            if (Img(path) is not { } image) return;
            using var p = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) };
            canvas.DrawImage(image, rect, Smooth, p);
        }

        void Hit(SKRect rect, Action tap) => _hits.Add((rect, tap));

        void Section(string title, float at)
        {
            canvas.DrawRect(new SKRect(40f, at + 4f, 1040f, at + 68f), soft);
            canvas.DrawRect(new SKRect(160f, at + 4f, 920f, at + 68f), band);
            Text(title, 540f, at + 54f, 40f, white);
        }

        // Header: number, name, category, sex, shiny star.
        canvas.DrawRoundRect(new SKRect(20f, 113f, 1060f, 213f), 14f, 14f, band);
        Text($"N° {entry.Number:0000}", 65f, 177f, 38f, white, SKTextAlign.Left);
        Text(entry.NameFr, 540f, 163f, 52f, white);
        var genus = _detail is { } d0 && d0.Genus.TryGetValue(_lang, out var gg) ? gg : "";
        if (genus.Length > 0) Text(genus, 540f, 200f, 26f, white);
        var rate = _detail?.GenderRate ?? -1;
        if (_detail is not null && rate != -1)
        {
            if (rate == 0) Draw("rotomphone/shell/icon_gender_male.png", new SKRect(759f, 122f, 841f, 204f));
            else if (rate == 8) Draw("rotomphone/shell/icon_gender_female.png", new SKRect(759f, 122f, 841f, 204f));
            else
            {
                Draw("rotomphone/shell/icon_gender_male.png", new SKRect(759f, 122f, 841f, 204f));
                Draw("rotomphone/shell/icon_gender_female.png", new SKRect(877f, 137f, 928f, 188f));
            }
        }
        var star = new SKRect(970f, 123f, 1050f, 203f);
        Draw(Pok + (_shiny ? "icon_shiny_on.png" : "icon_shiny_off.png"), star);
        Hit(star, () => { _shiny = !_shiny; InvalidateSurface(); });

        // Picture.
        canvas.DrawRoundRect(new SKRect(20f, 232f, 1060f, 833f), 24f, 24f, glass);
        if (Artwork(entry.Number, _shiny) is { } art)
        {
            var scale = Math.Min(512f / art.Width, 512f / art.Height);
            var w = art.Width * scale;
            var h = art.Height * scale;
            canvas.DrawImage(art, new SKRect(540f - w / 2f, 488f - h / 2f, 540f + w / 2f, 488f + h / 2f), Smooth);
        }

        // Types.
        var types = entry.Type1 == entry.Type2 ? new[] { entry.Type1 } : new[] { entry.Type1, entry.Type2 };
        var typeX = 540f - types.Length * 235f / 2f - (types.Length - 1) * 6f;
        foreach (var t in types)
        {
            Draw($"{Pok}type_pill_{TypeFiles[t]}.png", new SKRect(typeX, 869f, typeX + 235f, 916f));
            typeX += 247f;
        }

        // Description card.
        var card = new SKRect(40f, 953f, 1040f, 1493f);
        var shape = new SKRoundRect(card, 22f);
        canvas.DrawRoundRect(shape, pale);
        canvas.Save();
        canvas.ClipRoundRect(shape, SKClipOperation.Intersect, true);
        canvas.DrawRect(new SKRect(40f, 953f, 1040f, 1053f), band);
        canvas.Restore();
        Text(genus.Length > 0 ? genus : "Pokédex", 540f, 1018f, 38f, white);
        canvas.DrawLine(40f, 1395f, 1040f, 1395f, line);
        canvas.DrawLine(539f, 1395f, 539f, 1493f, line);

        var versions = Games.Where(g => _detail?.Texts.GetValueOrDefault(_lang)?.ContainsKey(g.Version) == true).ToList();
        if (versions.Count == 0 && _lang == "fr") versions = Games.Where(g => _detail?.Texts.GetValueOrDefault("en")?.ContainsKey(g.Version) == true).ToList();
        var current = versions.FirstOrDefault(g => g.Version == _version);
        if (current.Version is null && versions.Count > 0) current = versions[^1];
        string body;
        if (_detail is null) body = _detailFailed ? "Texte indisponible hors connexion. Il sera enregistré dès que le téléphone sera en ligne." : "Chargement…";
        else if (current.Version is null) body = "Pas de texte pour ce Pokémon.";
        else body = (_detail.Texts.GetValueOrDefault(_lang)?.GetValueOrDefault(current.Version) ?? _detail.Texts["en"].GetValueOrDefault(current.Version)) ?? "";
        font.Size = 34f;
        var lineY = 1121f + 40f;
        foreach (var row in Wrap(body, font, 900f).Take(6))
        {
            canvas.DrawText(row, 73f, lineY, SKTextAlign.Left, font, ink);
            lineY += 44f;
        }

        // Language and game switches.
        var langBox = new SKRect(172f, 1418f, 292f, 1468f);
        using var langFrame = new SKPaint { Color = Ink, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f };
        canvas.DrawRoundRect(langBox, 6f, 6f, langFrame);
        Text(_lang == "fr" ? "FRA" : "ENG", langBox.MidX, langBox.MidY + 13f, 36f, ink);
        var swapLang = new SKRect(358f, 1409f, 425f, 1476f);
        Draw(Pok + "icon_swap.png", swapLang);
        Hit(new SKRect(160f, 1400f, 440f, 1486f), () => { _lang = _lang == "fr" ? "en" : "fr"; _version = null; InvalidateSurface(); });
        if (current.Version is not null)
        {
            var stamp = new SKRect(697f, 1411f, 761f, 1475f);
            Draw($"{Pok}stamp_{current.Stamp}.png", stamp);
            Draw(Pok + "icon_swap.png", new SKRect(856f, 1409f, 923f, 1476f));
            Hit(new SKRect(680f, 1400f, 940f, 1486f), () => { _picker = true; InvalidateSurface(); });
        }

        // Height and weight.
        canvas.DrawRoundRect(new SKRect(255f, 1533f, 485f, 1593f), 28f, 28f, pale);
        Draw(Pok + "icon_height.png", new SKRect(190f, 1540f, 225f, 1585f));
        Text("/", 540f, 1578f, 44f, white);
        Draw(Pok + "icon_weight.png", new SKRect(603f, 1544f, 641f, 1582f));
        if (_detail is { } d1)
        {
            Text($"{d1.HeightM:0.0} m".Replace('.', ','), 370f, 1578f, 38f, ink);
            Text($"{d1.WeightKg:0.0} kg".Replace('.', ','), 789f, 1578f, 38f, white);
        }
        else
        {
            Text("—", 370f, 1578f, 38f, ink);
            Text("—", 789f, 1578f, 38f, white);
        }

        // Localisation and moves (to come).
        foreach (var (x, title, icon) in new[] { (170f, "Localisation", "icon_location.png"), (585f, "Capacités apprises", "icon_moves.png") })
        {
            var rect = new SKRect(x, 1625f, x + 325f, 1685f);
            canvas.DrawRoundRect(rect, 30f, 30f, glass);
            Draw(Pok + icon, new SKRect(x + 38f, 1637f, x + 38f + (icon == "icon_moves.png" ? 40f : 24f), 1673f));
            Text(title, x + 190f, 1666f, 26f, white);
            var name = title;
            Hit(rect, () => _ = Application.Current?.Windows.FirstOrDefault()?.Page?.DisplayAlertAsync("Bientôt", $"« {name} » n'existe pas encore.", "OK"));
        }

        // Abilities.
        Section("Talent(s)", 1707f);
        var y = 1805f;
        for (var i = 0; i < entry.Abilities.Length; i++)
        {
            var name = entry.Abilities[i] < French.abilitylist.Length ? French.abilitylist[entry.Abilities[i]] : "?";
            if (entry.Abilities.Length == 3 && i == 2) name += " (caché)";
            canvas.DrawRoundRect(new SKRect(180f, y, 900f, y + 80f), 40f, 40f, pale);
            Text(name, 540f, y + 54f, 38f, ink);
            y += 124f;
        }

        // Stats.
        y += 10f;
        canvas.DrawLine(61f, y, 1019f, y, line);
        y += 48f;
        string[] statNames = ["PV", "Attaque", "Défense", "Atq. Spé.", "Déf. Spé.", "Vitesse"];
        using var statLabel = new SKPaint { Color = SKColor.Parse("#F7798F"), IsAntialias = true };
        using var segOn = new SKPaint { Color = SKColor.Parse("#F7C948"), IsAntialias = true };
        using var segOff = new SKPaint { Color = SKColor.Parse("#A59BC4"), IsAntialias = true };
        for (var s = 0; s < 6; s++)
        {
            Text(statNames[s], 340f, y + 54f, 36f, statLabel, SKTextAlign.Right);
            var filled = Math.Clamp((int)Math.Round(entry.Stats[s] / 200f * 15f), 1, 15);
            for (var seg = 0; seg < 15; seg++)
                canvas.DrawRoundRect(new SKRect(382f + seg * 38f, y + 33f, 414f + seg * 38f, y + 43f), 5f, 5f, seg < filled ? segOn : segOff);
            Text(entry.Stats[s].ToString(), 1020f, y + 54f, 30f, white, SKTextAlign.Right);
            y += 74.5f;
        }
        Text($"Total {entry.Total}", 540f, y + 36f, 32f, white);
        y += 60f;

        // Resistances and weaknesses.
        canvas.DrawLine(61f, y, 1019f, y, line);
        var mult = Effectiveness(entry);
        var weak = mult.Where(m => m.Value > 1f).OrderByDescending(m => m.Value).ToList();
        var resist = mult.Where(m => m.Value < 1f).OrderBy(m => m.Value).ToList();
        Text("Résistances", 281f, y + 62f, 40f, white);
        Text("Faiblesses", 798f, y + 62f, 40f, white);
        var rows = Math.Max(1, Math.Max(weak.Count, resist.Count));
        canvas.DrawLine(540f, y + 33f, 540f, y + 120f + rows * 56f, line);
        void Column(List<KeyValuePair<int, float>> items, float left)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var top = y + 90f + i * 56f;
                Draw($"{Pok}type_pill_{TypeFiles[items[i].Key]}.png", new SKRect(left, top, left + 188f, top + 38f));
                var m = items[i].Value;
                Text(m switch { 0f => "×0", 0.25f => "×¼", 0.5f => "×½", 4f => "×4", _ => "×2" }, left + 205f, top + 31f, 30f, white, SKTextAlign.Left);
            }
        }
        Column(resist, 60f);
        Column(weak, 580f);
        y += 120f + rows * 56f;
        canvas.DrawLine(61f, y, 1019f, y, line);
        y += 24f;

        // Evolutions.
        Section("Evolution", y);
        y += 95f;
        y = DrawEvolution(canvas, font, white, y);

        // Exit.
        y += 40f;
        var exit = new SKRect(469f, y, 609f, y + 157f);
        Draw("rotomphone/shell/menu_close_button.png", exit);
        Hit(exit, () => Close?.Invoke());
        y += 157f + 60f;

        // The game picker, over everything.
        if (_picker)
        {
            var panel = new SKRect(425f, 896f, 1033f, 896f + 30f + (versions.Count + 4) / 5 * 120f);
            using var dim = new SKPaint { Color = SKColors.Black.WithAlpha(90) };
            canvas.DrawRect(new SKRect(0f, 0f, DesignW, y), dim);
            Hit(new SKRect(0f, 0f, DesignW, y), () => { _picker = false; InvalidateSurface(); });
            using var gray = new SKPaint { Color = SKColor.Parse("#6E6E6E").WithAlpha(235), IsAntialias = true };
            canvas.DrawRoundRect(panel, 22f, 22f, gray);
            Hit(panel, () => { });
            for (var i = 0; i < versions.Count; i++)
            {
                var r = new SKRect(449f + i % 5 * 117f, 910f + i / 5 * 120f, 549f + i % 5 * 117f, 1010f + i / 5 * 120f);
                Draw($"{Pok}stamp_{versions[i].Stamp}.png", r);
                var version = versions[i].Version;
                Hit(r, () => { _version = version; _picker = false; InvalidateSurface(); });
            }
        }
        return y;
    }

    private static readonly PKHeX.Core.GameStrings French = PKHeX.Core.GameInfo.GetStrings("fr");

    private static IEnumerable<string> Wrap(string text, SKFont font, float width)
    {
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var test = line.Length == 0 ? word : line + " " + word;
            if (font.MeasureText(test) > width && line.Length > 0)
            {
                yield return line;
                line = word;
            }
            else line = test;
        }
        if (line.Length > 0) yield return line;
    }

    private static Dictionary<int, float> Effectiveness(DexLine entry)
    {
        var result = new Dictionary<int, float>();
        for (var defend = 0; defend < 18; defend++) result[defend] = 1f;
        var name = TypeFiles;
        foreach (var owned in entry.Type1 == entry.Type2 ? new[] { entry.Type1 } : new[] { entry.Type1, entry.Type2 })
        {
            for (var attack = 0; attack < 18; attack++)
            {
                var (super, half, none) = Chart[attack];
                if (Has(super, name[owned])) result[attack] *= 2f;
                else if (Has(half, name[owned])) result[attack] *= 0.5f;
                else if (Has(none, name[owned])) result[attack] *= 0f;
            }
        }
        return result;
    }

    private static bool Has(string list, string type) => list.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(type);

    // ── Evolution tree ───────────────────────────────────────────────────────

    private float DrawEvolution(SKCanvas canvas, SKFont font, SKPaint white, float top)
    {
        if (_detail is null)
        {
            font.Size = 32f;
            canvas.DrawText(_detailFailed ? "Indisponible hors connexion" : "Chargement…", 540f, top + 100f, SKTextAlign.Center, font, white);
            return top + 160f;
        }
        var root = _detail.Evolution;
        if (root.Next.Count == 0)
        {
            font.Size = 32f;
            canvas.DrawText("Ce Pokémon n'évolue pas.", 540f, top + 100f, SKTextAlign.Center, font, white);
            return top + 160f;
        }

        const float Cell = 182f, Pitch = 215f;
        float[] cols = [50f, 451f, 852f];
        var rows = new Dictionary<EvoNode, int>();
        var next = 0;
        void Place(EvoNode node, int depth)
        {
            if (node.Next.Count == 0) { rows[node] = next++; return; }
            foreach (var c in node.Next) Place(c, depth + 1);
            rows[node] = rows[node.Next[0]];
        }
        Place(root, 0);

        using var dots = new SKPaint { Color = SKColors.White.WithAlpha(230), IsAntialias = true };
        using var label = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var ring = new SKPaint { Color = SKColors.White.WithAlpha(200), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4f };

        void Walk(EvoNode node, int depth)
        {
            var colX = cols[Math.Min(depth, 2)];
            var rowY = top + rows[node] * Pitch;
            var rect = new SKRect(colX, rowY, colX + Cell, rowY + Cell);
            var species = node.Species;
            if (Artwork(species, false) is { } art)
            {
                var scale = Math.Min(Cell / art.Width, Cell / art.Height);
                var w = art.Width * scale;
                var h = art.Height * scale;
                canvas.DrawImage(art, new SKRect(rect.MidX - w / 2f, rect.MidY - h / 2f, rect.MidX + w / 2f, rect.MidY + h / 2f), Smooth);
            }
            if (species != Entry.Number) _hits.Add((rect, () => Open(species)));
            else canvas.DrawRoundRect(new SKRect(rect.Left - 4f, rect.Top - 4f, rect.Right + 4f, rect.Bottom + 4f), 22f, 22f, ring);

            foreach (var child in node.Next)
            {
                var childX = cols[Math.Min(depth + 1, 2)];
                var childRow = top + rows[child] * Pitch;
                var fromX = colX + Cell + 8f;
                var toX = childX - 12f;
                var fromY = rowY + Cell / 2f;
                var toY = childRow + Cell / 2f;
                var midX = (fromX + toX) / 2f;
                // dotted path: along the first row, down, then along the child's row
                float y0 = fromY;
                void Dot(float x, float y) => canvas.DrawCircle(x, y, 5f, dots);
                if (Math.Abs(toY - fromY) < 1f)
                {
                    for (var x = fromX + 10f; x < toX - 40f; x += 20f) Dot(x, fromY);
                }
                else
                {
                    for (var x = fromX + 10f; x < midX; x += 20f) Dot(x, y0);
                    for (var y = Math.Min(fromY, toY); y <= Math.Max(fromY, toY); y += 20f) Dot(midX, y);
                    for (var x = midX + 20f; x < toX - 40f; x += 20f) Dot(x, toY);
                }
                using var head = new SKPath();
                head.MoveTo(toX - 36f, toY - 26f);
                head.LineTo(toX, toY);
                head.LineTo(toX - 36f, toY + 26f);
                head.Close();
                canvas.DrawPath(head, dots);
                font.Size = 26f;
                canvas.DrawText(child.Condition, (midX + toX) / 2f, toY + 62f, SKTextAlign.Center, font, label);
                Walk(child, depth + 1);
            }
        }
        Walk(root, 0);
        return top + next * Pitch;
    }

    // ── Touch ────────────────────────────────────────────────────────────────

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        var dp = Width > 0 ? (float)(CanvasSize.Width / Width) : 1f;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _down = true;
                _moved = _vertical = _horizontal = false;
                _press = _finger = e.Location;
                _velocity = 0f;
                _samples.Clear();
                _samples.Add((_clock.ElapsedMilliseconds, e.Location.Y));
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
                    if (Math.Abs(dx) > Math.Abs(dy)) _horizontal = true;
                    else _vertical = true;
                }
                if (_vertical)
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
                var dx = (e.Location.X - _press.X) / dp;
                if (_horizontal)
                {
                    if (!cancelled && Math.Abs(dx) > 90f) Go(dx < 0 ? 1 : -1);
                }
                else if (_vertical)
                {
                    if (!cancelled) StartFling();
                }
                else if (!cancelled && !_moved)
                {
                    var x = e.Location.X / K;
                    var y = e.Location.Y / K + _scroll - Inset;
                    for (var i = _hits.Count - 1; i >= 0; i--)
                    {
                        if (!_hits[i].Rect.Contains(x, y)) continue;
                        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch (Exception) { /* no vibrator */ }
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
        if (_down && _vertical) return;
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
