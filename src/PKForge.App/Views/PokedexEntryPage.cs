using PKForge.App.Services;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>The page of one Pokémon: swipe left or right for the previous or next one in the list, tap Quitter to go back.</summary>
public sealed class PokedexEntryPage : ContentPage
{
    public PokedexEntryPage(IReadOnlyList<DexLine> list, int index, string? formSlug = null, Func<int, HashSet<int>>? knownMoves = null, string? startVersion = null)
    {
        NavigationPage.SetHasNavigationBar(this, false);
        SafeAreaEdges = SafeAreaEdges.None; // go all the way under the status bar
        BackgroundColor = Color.FromArgb("#E5435F");
        var view = new PokedexEntryView(list, index, formSlug, startVersion) { OpenComparison = species => _ = Navigation.PushAsync(new ComparisonPage(species)), OpenLocation = (species, version) => _ = Navigation.PushAsync(new MapsPage(IPlatformApplication.Current!.Services.GetRequiredService<ISpriteService>(), species, version, true)), OpenMoves = (id, name, species) => _ = Navigation.PushAsync(new PokedexMovesPage(id, name, species, knownMoves)), Close = () => _ = Navigation.PopAsync() };
        var sheet = new Grid { IsVisible = false, SafeAreaEdges = SafeAreaEdges.None };
        view.OpenAbility = name =>
        {
            var plain = name.Replace(" (Talent caché)", "");
            var id = Array.IndexOf(PKHeX.Core.GameInfo.GetStrings("fr").abilitylist, plain);
            if (id <= 0) return;
            DexSheet.Show(sheet, plain, () => DexAbilities.DescriptionAsync(id),
            [
                ("Chercher dans le Pokédex", () => BoxFinder.AbilityInDex?.Invoke(id)),
                ("Chercher dans mes boîtes", () => BoxFinder.InBoxes?.Invoke(pk => pk.Ability == id, plain)),
            ]);
        };
        Content = new Grid { SafeAreaEdges = SafeAreaEdges.None, Children = { view, sheet } };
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

    private readonly IReadOnlyList<DexLine> _list;
    private int _index;
    private int _form;
    private readonly Dictionary<int, DexDetail> _details = [];
    private readonly HashSet<int> _asked = [];
    private readonly HashSet<int> _failed = [];
    private bool _shiny;
    private string _lang = "fr";
    private string? _version;
    private readonly string? _startVersion;
    private bool _picker;
    private bool _female;
    private string? _pendingSlug;
    private float _offset;
    private bool _animating;

    private readonly Dictionary<string, SKImage> _images = [];
    private readonly HashSet<string> _loading = [];
    private readonly Dictionary<string, SKImage> _art = [];
    private readonly HashSet<string> _artLoading = [];
    private readonly List<(SKRect Rect, Action Tap)> _hits = [];
    private readonly List<(SKRect Rect, Action Tap)> _fixed = [];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly List<(long T, float Y)> _samples = [];
    private IDispatcherTimer? _timer;
    private IDispatcherTimer? _slide;
    private float _scroll, _velocity, _contentH = 4600f;
    private long _lastTick;
    private SKPoint _press, _finger;
    private bool _down, _moved, _vertical, _horizontal;

    public PokedexEntryView(IReadOnlyList<DexLine> list, int index, string? formSlug = null, string? startVersion = null)
    {
        _list = list;
        _startVersion = startVersion;
        _version = startVersion;
        _pendingSlug = string.IsNullOrEmpty(formSlug) ? null : formSlug;
        _index = Math.Clamp(index, 0, Math.Max(0, list.Count - 1));
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
        Ensure(_index);
    }

    public Action? Close { get; set; }

    public Action<int, string, int>? OpenMoves { get; set; }
    public Action<int, string?>? OpenLocation { get; set; }

    public Action<int>? OpenComparison { get; set; }

    public Action<string>? OpenAbility { get; set; }

    private string? _activeVersion;

    private DexLine Entry => _list[_index];

    private DexDetail? Detail => _details.GetValueOrDefault(Entry.Number);

    private float K => CanvasSize.Width > 0 ? CanvasSize.Width / DesignW : 1f;

    private float ViewH => CanvasSize.Height / K;

    private float MaxScroll => Math.Max(0f, _contentH + Inset + 200f - ViewH);

    /// <summary>Loads the online details of a species once (the neighbours too, so swiping shows them at once).</summary>
    private void Ensure(int index)
    {
        for (var i = index - 1; i <= index + 1; i++)
        {
            if (i < 0 || i >= _list.Count) continue;
            Load(_list[i].Number);
        }
        InvalidateSurface();
    }

    private static IEnumerable<int> Flatten(EvoNode node)
    {
        yield return node.Species;
        foreach (var child in node.Next)
            foreach (var species in Flatten(child)) yield return species;
    }

    private void Load(int species)
    {
        {
            if (!_asked.Add(species)) return;
            _ = Task.Run(async () =>
            {
                var detail = await DexInfo.GetAsync(species).ConfigureAwait(false);
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (detail is not null)
                    {
                        _details[species] = detail;
                        if (_pendingSlug is not null && Entry.Number == species)
                        {
                            var at = detail.Forms.FindIndex(f => f.Slug == _pendingSlug);
                            if (at >= 0) _form = at;
                            _pendingSlug = null;
                        }
                        foreach (var related in Flatten(detail.Evolution)) Load(related);
                    }
                    else { _failed.Add(species); _asked.Remove(species); }
                    InvalidateSurface();
                });
            });
        }
    }

    private void Select(int index)
    {
        _index = index;
        _form = 0;
        _shiny = false;
        _female = false;
        _version = _startVersion;
        _picker = false;
        Ensure(index);
    }

    private void Open(int species)
    {
        for (var i = 0; i < _list.Count; i++)
        {
            if (_list[i].Number != species) continue;
            Select(i);
            _scroll = 0f;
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

    private readonly HashSet<string> _artMissing = [];

    private static string ArtKey(int pokemonId, bool shiny, bool female, string? custom, bool onlyCustom) =>
        $"{pokemonId}{(female ? "f" : "")}{(shiny ? "s" : "")}{(onlyCustom ? "o" : "")}{(custom is not null && !shiny ? "c" + custom : "")}";

    private SKImage? Artwork(int pokemonId, bool shiny, bool female = false, string? custom = null, bool onlyCustom = false)
    {
        var key = ArtKey(pokemonId, shiny, female, custom, onlyCustom);
        if (_art.TryGetValue(key, out var image)) return image;
        if (!_artLoading.Add(key)) return null;
        _ = Task.Run(async () =>
        {
            SKImage? loaded = null;
            try
            {
                if (custom is not null && !shiny)
                {
                    try
                    {
                        await using var own = await FileSystem.OpenAppPackageFileAsync($"rotomphone/dexart/{custom}.png");
                        using var memory = new MemoryStream();
                        await own.CopyToAsync(memory);
                        using var ownBitmap = SKBitmap.Decode(memory.ToArray());
                        if (ownBitmap is not null) loaded = SKImage.FromBitmap(ownBitmap);
                    }
                    catch (Exception)
                    {
                        // no picture of yours for this one: use the online artwork
                    }
                }
                if (loaded is null && !onlyCustom && await DexArt.GetAsync(pokemonId, shiny, female) is { } path)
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
                else _artMissing.Add(key);
                _artLoading.Remove(key);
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
        _fixed.Clear();

        if (Img(Pok + "pokedex_pattern_background.webp") is { } back)
        {
            var h = back.Height * (e.Info.Width / (float)back.Width);
            for (var y = -(_scroll * k % h); y < e.Info.Height; y += h)
                canvas.DrawImage(back, new SKRect(0, y, e.Info.Width, y + h), Smooth);
        }

        canvas.Save();
        canvas.Scale(k);
        canvas.Save();
        canvas.Translate(_offset, Inset - _scroll);
        _contentH = DrawPage(canvas, Entry, Detail, _failed.Contains(Entry.Number), true);
        canvas.Restore();

        if (_offset != 0f)
        {
            var side = _offset < 0f ? 1 : -1;
            var other = _index + side;
            if (other >= 0 && other < _list.Count)
            {
                canvas.Save();
                canvas.Translate(_offset + side * DesignW, Inset - _scroll);
                DrawPage(canvas, _list[other], _details.GetValueOrDefault(_list[other].Number), false, false);
                canvas.Restore();
            }
        }

        // The exit button never moves.
        var exit = new SKRect(469f, ViewH - 157f - 40f, 609f, ViewH - 40f);
        if (Img("rotomphone/shell/menu_close_button.png") is { } close) canvas.DrawImage(close, exit, Smooth);
        _fixed.Add((exit, () => Close?.Invoke()));
        canvas.Restore();
    }

    private float DrawPage(SKCanvas canvas, DexLine entry, DexDetail? detail, bool failed, bool live)
    {
        var forms = FormsFor(entry, detail);
        var formIndex = live && forms is not null ? Math.Clamp(_form, 0, forms.Count - 1) : 0;
        var form = forms?[formIndex];
        var shiny = live && _shiny;
        var type1 = form?.Type1 ?? entry.Type1;
        var type2 = form?.Type2 ?? entry.Type2;
        var stats = form?.Stats is { Length: 6 } fs ? fs : entry.Stats;
        var pokemonId = form?.PokemonId ?? entry.Number;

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

        void Hit(SKRect rect, Action tap)
        {
            if (live) _hits.Add((rect, tap));
        }

        void Section(string title, float at)
        {
            canvas.DrawRect(new SKRect(40f, at + 4f, 1040f, at + 68f), soft);
            canvas.DrawRect(new SKRect(160f, at + 4f, 920f, at + 68f), band);
            Text(title, 540f, at + 54f, 40f, white);
        }

        // Header: number, name, sex, shiny star.
        canvas.DrawRoundRect(new SKRect(20f, 113f, 1060f, 213f), 14f, 14f, band);
        Text($"N° {entry.Number:0000}", 65f, 177f, 38f, white, SKTextAlign.Left);
        Text(entry.NameFr, 540f, 177f, 54f, white);
        var rate = detail?.GenderRate ?? -1;
        var femaleForm = forms?.FindIndex(x => x.Slug.EndsWith("-female", StringComparison.Ordinal)) ?? -1;
        var maleForm = forms?.FindIndex(x => x.Slug.EndsWith("-male", StringComparison.Ordinal)) ?? -1;
        var hasDifference = DexTable.Current?.GenderDifference.Contains(entry.Number) == true;
        var isFemale = form is not null && form.Slug.EndsWith("-female", StringComparison.Ordinal) || live && _female && femaleForm < 0 && hasDifference;
        if (detail is not null && rate != -1)
        {
            if (rate == 0) Draw("rotomphone/shell/icon_gender_male.png", new SKRect(759f, 122f, 841f, 204f));
            else if (rate == 8) Draw("rotomphone/shell/icon_gender_female.png", new SKRect(759f, 122f, 841f, 204f));
            else
            {
                // The big symbol is the sex being shown.
                Draw("rotomphone/shell/icon_gender_male.png", isFemale ? new SKRect(759f, 137f, 810f, 188f) : new SKRect(759f, 122f, 841f, 204f));
                Draw("rotomphone/shell/icon_gender_female.png", isFemale ? new SKRect(877f, 122f, 959f, 204f) : new SKRect(877f, 137f, 928f, 188f));
                Hit(new SKRect(750f, 115f, 850f, 210f), () => PickSex(false, maleForm));
                Hit(new SKRect(870f, 115f, 965f, 210f), () => PickSex(true, femaleForm));
            }
        }
        var star = new SKRect(970f, 123f, 1050f, 203f);
        Draw(Pok + (shiny ? "icon_shiny_on.png" : "icon_shiny_off.png"), star);
        Hit(star, () => { _shiny = !_shiny; InvalidateSurface(); });

        // Picture, with the arrows and the name of the form when there are several.
        canvas.DrawRoundRect(new SKRect(20f, 232f, 1060f, 833f), 24f, 24f, glass);
        var homeFemale = isFemale && (form is null || !form.Slug.EndsWith("-female", StringComparison.Ordinal));
        var custom = homeFemale ? $"{entry.Number:0000}_female" : form?.Slug;
        var noArt = form?.NoArt == true && !homeFemale;
        if (Artwork(pokemonId, shiny, homeFemale, custom, noArt) is { } art)
        {
            var scale = Math.Min(512f / art.Width, 512f / art.Height);
            var w = art.Width * scale;
            var h = art.Height * scale;
            canvas.DrawImage(art, new SKRect(540f - w / 2f, 488f - h / 2f, 540f + w / 2f, 488f + h / 2f), Smooth);
        }
        else if (_artMissing.Contains(ArtKey(pokemonId, shiny, homeFemale, custom, noArt))) Text("Artwork introuvable", 540f, 500f, 42f, white);
        if (forms is { Count: > 1 })
        {
            var count = forms.Count;
            var left = new SKRect(112f, 501f, 176f, 565f);
            var right = new SKRect(968f, 501f, 1032f, 565f);
            Draw(Pok + "arrow_left.png", left);
            Draw(Pok + "arrow_right.png", right);
            Hit(new SKRect(90f, 480f, 200f, 590f), () => { _form = (formIndex + count - 1) % count; InvalidateSurface(); });
            Hit(new SKRect(950f, 480f, 1050f, 590f), () => { _form = (formIndex + 1) % count; InvalidateSurface(); });
            canvas.DrawRoundRect(new SKRect(20f, 743f, 220f, 803f), 14f, 14f, band);
            Text($"{formIndex + 1}/{count}", 120f, 787f, 34f, white);
            Text(forms[formIndex].Label, 540f, 790f, 36f, white);
        }

        // Types.
        var types = type1 == type2 ? new[] { type1 } : new[] { type1, type2 };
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
        var genus = detail is not null && detail.Genus.TryGetValue(_lang, out var gg) && gg.Length > 0 ? gg : "Pokédex";
        Text(genus, 540f, 1018f, 38f, white);
        canvas.DrawLine(40f, 1395f, 1040f, 1395f, line);
        canvas.DrawLine(539f, 1395f, 539f, 1493f, line);

        var other = _lang == "fr" ? "en" : "fr";
        var gamesOfForm = GamesOf(form?.Slug);
        bool HasText(string version) =>
            detail is not null && (gamesOfForm is null || gamesOfForm.Contains(version))
            && (detail.Texts.GetValueOrDefault(_lang)?.ContainsKey(version) == true || detail.Texts.GetValueOrDefault(other)?.ContainsKey(version) == true);
        var available = Games.Where(g => HasText(g.Version)).ToList();
        var current = live && _version is not null ? Games.FirstOrDefault(g => g.Version == _version) : default;
        if (current.Version is null && available.Count > 0) current = available[^1];
        _activeVersion = current.Version;
        string body;
        if (detail is null) body = failed ? "Texte indisponible hors connexion. Il sera enregistré dès que le téléphone sera en ligne." : "Chargement…";
        else if (current.Version is null) body = "Pas de texte pour ce Pokémon.";
        else
        {
            var mine = detail.Texts.GetValueOrDefault(_lang)?.GetValueOrDefault(current.Version);
            if (mine is not null) body = mine;
            else
            {
                var foreign = detail.Texts.GetValueOrDefault(other)?.GetValueOrDefault(current.Version) ?? "";
                body = foreign.Length == 0 ? "" : foreign + (_lang == "fr" ? " (texte en anglais : pas de texte français pour ce jeu)" : " (texte en français)");
            }
        }
        font.Size = 34f;
        var lineY = 1161f;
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
        Draw(Pok + "icon_swap.png", new SKRect(358f, 1409f, 425f, 1476f));
        Hit(new SKRect(160f, 1400f, 440f, 1486f), () => { _lang = _lang == "fr" ? "en" : "fr"; InvalidateSurface(); });
        if (current.Version is not null)
        {
            Draw($"{Pok}stamp_{current.Stamp}.png", new SKRect(697f, 1411f, 761f, 1475f));
            Draw(Pok + "icon_swap.png", new SKRect(856f, 1409f, 923f, 1476f));
            Hit(new SKRect(680f, 1400f, 940f, 1486f), () => { _picker = true; InvalidateSurface(); });
        }

        // Height and weight.
        canvas.DrawRoundRect(new SKRect(255f, 1533f, 485f, 1593f), 28f, 28f, pale);
        Draw(Pok + "icon_height.png", new SKRect(190f, 1540f, 225f, 1585f));
        Text("/", 540f, 1578f, 44f, white);
        Draw(Pok + "icon_weight.png", new SKRect(603f, 1544f, 641f, 1582f));
        Hit(new SKRect(180f, 1525f, 500f, 1600f), () => OpenComparison?.Invoke(entry.Number));
        if (detail is not null)
        {
            var height = form?.HeightM ?? detail.HeightM;
            var weight = form?.WeightKg ?? detail.WeightKg;
            Text($"{height:0.0} m".Replace('.', ','), 370f, 1578f, 38f, ink);
            Text($"{weight:0.0} kg".Replace('.', ','), 789f, 1578f, 38f, white);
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
            var species = entry.NameFr;
            if (icon == "icon_moves.png") Hit(rect, () => OpenMoves?.Invoke(pokemonId, species, entry.Number));
            else Hit(rect, () => OpenLocation?.Invoke(entry.Number, _activeVersion));
        }

        // Abilities: the normal ones, then the hidden one last.
        Section("Talent(s)", 1707f);
        var y = 1805f;
        var abilityNames = new List<string>();
        if (form is not null && form.Abilities.Count > 0)
        {
            abilityNames.AddRange(form.Abilities.Distinct());
            if (form.Hidden.Length > 0 && !abilityNames.Contains(form.Hidden)) abilityNames.Add(form.Hidden + " (Talent caché)");
        }
        else
        {
            foreach (var id in entry.Abilities)
            {
                var name = id < French.abilitylist.Length ? French.abilitylist[id] : "?";
                abilityNames.Add(id == entry.Hidden ? name + " (Talent caché)" : name);
            }
        }
        foreach (var name in abilityNames)
        {
            canvas.DrawRoundRect(new SKRect(180f, y, 900f, y + 80f), 40f, 40f, pale);
            Text(name, 540f, y + 54f, 38f, ink);
            var abilityName = name;
            Hit(new SKRect(180f, y, 900f, y + 80f), () => OpenAbility?.Invoke(abilityName));
            y += 124f;
        }

        // Stats: 15 segments of 17 points, yellow then orange for the strong ones.
        y += 10f;
        canvas.DrawLine(61f, y, 1019f, y, line);
        y += 48f;
        string[] statNames = ["PV", "Attaque", "Défense", "Atq. Spé.", "Déf. Spé.", "Vitesse"];
        using var statLabel = new SKPaint { Color = SKColor.Parse("#F7798F"), IsAntialias = true };
        using var segYellow = new SKPaint { Color = SKColor.Parse("#F9E65B"), IsAntialias = true };
        using var segOrange = new SKPaint { Color = SKColor.Parse("#F7B731"), IsAntialias = true };
        using var segOff = new SKPaint { Color = SKColor.Parse("#A99BB0"), IsAntialias = true };
        for (var s = 0; s < 6; s++)
        {
            Text(statNames[s], 340f, y + 54f, 36f, statLabel, SKTextAlign.Right);
            var filled = Math.Clamp((int)Math.Ceiling(stats[s] / 17f), 1, 15);
            for (var seg = 0; seg < 15; seg++)
            {
                var paint = seg >= filled ? segOff : seg >= 5 ? segOrange : segYellow;
                canvas.DrawRoundRect(new SKRect(382f + seg * 38f, y + 33f, 414f + seg * 38f, y + 43f), 5f, 5f, paint);
            }
            Text(stats[s].ToString(), 1020f, y + 54f, 30f, white, SKTextAlign.Right);
            y += 74.5f;
        }
        Text($"Total {stats.Sum()}", 540f, y + 36f, 32f, white);
        y += 60f;

        // Resistances and weaknesses.
        canvas.DrawLine(61f, y, 1019f, y, line);
        var mult = Effectiveness(type1, type2);
        var weak = mult.Where(m => m.Value > 1f).OrderByDescending(m => m.Value).ToList();
        var resist = mult.Where(m => m.Value < 1f).OrderBy(m => m.Value).ToList();
        Text("Résistances", 281f, y + 62f, 40f, white);
        Text("Faiblesses", 798f, y + 62f, 40f, white);
        var rows = Math.Max(1, Math.Max(weak.Count, resist.Count));
        canvas.DrawLine(540f, y + 33f, 540f, y + 120f + rows * 66f, line);
        void Column(List<KeyValuePair<int, float>> items, float left)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var top = y + 90f + i * 66f;
                var kind = items[i].Value switch { 0f => "x0", 0.25f => "x025", 0.5f => "x05", 4f => "x4", _ => "x2" };
                Draw($"{Pok}mult_{TypeFiles[items[i].Key]}_{kind}.png", new SKRect(left, top, left + 255f, top + 55f));
            }
        }
        Column(resist, 154f);
        Column(weak, 671f);
        y += 120f + rows * 66f;
        canvas.DrawLine(61f, y, 1019f, y, line);
        y += 24f;

        // Evolutions.
        Section("Evolution", y);
        y += 95f;
        y = DrawEvolution(canvas, font, white, y, entry.Number, detail, failed, live, form is null ? null : RegionOf(form.Slug));

        // Forms: only the other ones.
        var others = forms is null ? [] : Enumerable.Range(0, forms.Count).Where(i => i != formIndex).ToList();
        if (forms is not null && others.Count > 0)
        {
            y += 30f;
            Section("Formes", y);
            y += 95f;
            for (var n = 0; n < others.Count; n++)
            {
                var i = others[n];
                var cell = new SKRect(52f + n % 3 * 363f, y + n / 3 * 300f, 302f + n % 3 * 363f, y + n / 3 * 300f + 250f);
                var formNoArt = forms[i].NoArt;
                if (Artwork(forms[i].PokemonId, shiny, false, forms[i].Slug, formNoArt) is not { } fa)
                {
                    if (_artMissing.Contains(ArtKey(forms[i].PokemonId, shiny, false, forms[i].Slug, formNoArt))) Text("Artwork introuvable", cell.MidX, cell.MidY + 10f, 26f, white);
                }
                else
                {
                    var scale = Math.Min(cell.Width / fa.Width, cell.Height / fa.Height);
                    var w = fa.Width * scale;
                    var h = fa.Height * scale;
                    canvas.DrawImage(fa, new SKRect(cell.MidX - w / 2f, cell.MidY - h / 2f, cell.MidX + w / 2f, cell.MidY + h / 2f), Smooth);
                }
                Text(forms[i].Label, cell.MidX, cell.Bottom + 34f, 26f, white);
                var pick = i;
                Hit(cell, () => { _form = pick; _scroll = 0f; InvalidateSurface(); });
            }
            y += (others.Count + 2) / 3 * 300f;
        }
        y += 60f;

        // The game picker, over everything: every game, the ones without text greyed out.
        if (live && _picker)
        {
            var panel = new SKRect(425f, 896f, 1033f, 896f + 30f + (Games.Length + 4) / 5 * 120f);
            using var dim = new SKPaint { Color = SKColors.Black.WithAlpha(90) };
            canvas.DrawRect(new SKRect(0f, 0f, DesignW, Math.Max(y, panel.Bottom + 60f)), dim);
            Hit(new SKRect(0f, 0f, DesignW, Math.Max(y, panel.Bottom + 60f)), () => { _picker = false; InvalidateSurface(); });
            using var gray = new SKPaint { Color = SKColor.Parse("#6E6E6E").WithAlpha(240), IsAntialias = true };
            canvas.DrawRoundRect(panel, 22f, 22f, gray);
            Hit(panel, () => { });
            for (var i = 0; i < Games.Length; i++)
            {
                var r = new SKRect(449f + i % 5 * 117f, 910f + i / 5 * 120f, 549f + i % 5 * 117f, 1010f + i / 5 * 120f);
                var game = Games[i];
                var has = HasText(game.Version);
                Draw($"{Pok}stamp_{game.Stamp}.png", r, has ? 1f : 0.25f);
                if (has) Hit(r, () => { _version = game.Version; _picker = false; InvalidateSurface(); });
            }
        }
        return y;
    }

    // ── Evolution tree ───────────────────────────────────────────────────────

    private sealed record EvoView(int Species, int ArtId, string Slug, string Condition, List<EvoView> Next);

    private static readonly string[] Regions = ["alola", "galar", "hisui", "paldea"];

    private static string? RegionOf(string slug) =>
        Regions.FirstOrDefault(r => slug.EndsWith("-" + r, StringComparison.Ordinal) || slug.Contains("-" + r + "-"));

    private static string RegionName(string region) => region switch { "alola" => "Alola", "galar" => "Galar", "hisui" => "Hisui", _ => "Paldea" };

    private DexForm? RegionalForm(int species, string region) =>
        _details.GetValueOrDefault(species)?.Forms?.FirstOrDefault(f => RegionOf(f.Slug) == region);

    /// <summary>
    /// The evolution line as it applies to the form on screen. A regional form follows its regional line (Alolan Raichu after Pikachu);
    /// the normal form also shows the regional evolutions its species can reach (Pikachu can become Alolan Raichu in Alola).
    /// </summary>
    private EvoView Tree(EvoNode node, string? region, string condition)
    {
        var regionalHere = region is null ? null : RegionalForm(node.Species, region);
        var view = new EvoView(node.Species, regionalHere?.PokemonId ?? node.Species, regionalHere?.Slug ?? "", condition, []);
        foreach (var child in node.Next)
        {
            view.Next.Add(Tree(child, region, EvoRules.For(child.Species, _activeVersion, child.Condition)));
            if (region is not null) continue;
            foreach (var r in Regions)
            {
                if (RegionalForm(child.Species, r) is null || RegionalForm(node.Species, r) is not null) continue;
                view.Next.Add(Tree(child, r, $"{EvoRules.For(child.Species, _activeVersion, child.Condition)} ({RegionName(r)})"));
            }
        }
        return view;
    }

    private float DrawEvolution(SKCanvas canvas, SKFont font, SKPaint white, float top, int current, DexDetail? detail, bool failed, bool live, string? region)
    {
        if (detail is null)
        {
            font.Size = 32f;
            canvas.DrawText(failed ? "Indisponible hors connexion" : "Chargement…", 540f, top + 100f, SKTextAlign.Center, font, white);
            return top + 160f;
        }
        var root = Tree(detail.Evolution, region, "");
        if (root.Next.Count == 0)
        {
            font.Size = 32f;
            canvas.DrawText("Ce Pokémon n'évolue pas.", 540f, top + 100f, SKTextAlign.Center, font, white);
            return top + 160f;
        }

        const float Cell = 182f, Pitch = 215f;
        float[] cols = [50f, 451f, 852f];
        var rows = new Dictionary<EvoView, int>();
        var next = 0;
        void Place(EvoView node)
        {
            if (node.Next.Count == 0) { rows[node] = next++; return; }
            foreach (var c in node.Next) Place(c);
            rows[node] = rows[node.Next[0]];
        }
        Place(root);

        using var label = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var ring = new SKPaint { Color = SKColors.White.WithAlpha(200), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 4f };
        var right = Img(Pok + "evo_arrow_right.png");
        var corner = Img(Pok + "evo_arrow_corner.png");

        void Walk(EvoView node, int depth)
        {
            var colX = cols[Math.Min(depth, 2)];
            var rowY = top + rows[node] * Pitch;
            var rect = new SKRect(colX, rowY, colX + Cell, rowY + Cell);
            var species = node.Species;
            if (Artwork(node.ArtId, false, false, node.ArtId == species ? null : node.Slug) is { } art)
            {
                var scale = Math.Min(Cell / art.Width, Cell / art.Height);
                var w = art.Width * scale;
                var h = art.Height * scale;
                canvas.DrawImage(art, new SKRect(rect.MidX - w / 2f, rect.MidY - h / 2f, rect.MidX + w / 2f, rect.MidY + h / 2f), Smooth);
            }
            if (species != current) { if (live) _hits.Add((rect, () => Open(species))); }
            else canvas.DrawRoundRect(new SKRect(rect.Left - 4f, rect.Top - 4f, rect.Right + 4f, rect.Bottom + 4f), 22f, 22f, ring);

            var childX = cols[Math.Min(depth + 1, 2)];
            var gapLeft = colX + Cell;
            var gapW = childX - gapLeft;
            var fromY = rowY + Cell / 2f;
            foreach (var child in node.Next)
            {
                var toY = top + rows[child] * Pitch + Cell / 2f;
                if (Math.Abs(toY - fromY) < 1f)
                {
                    if (right is not null) canvas.DrawImage(right, new SKRect(gapLeft + (gapW - 75f) / 2f, toY - 33.5f, gapLeft + (gapW + 75f) / 2f, toY + 33.5f), Smooth);
                }
                else if (corner is not null)
                {
                    // Your corner arrow: the top part, then the dotted column repeated down to the row of the child, then the bottom part.
                    var x0 = gapLeft + (gapW - 107f) / 2f;
                    var topTo = fromY - 42.5f;
                    canvas.DrawImage(corner, new SKRect(0f, 0f, 107f, 76f), new SKRect(x0, topTo, x0 + 107f, topTo + 76f), Smooth, null);
                    var bottomFrom = toY - 48.5f;
                    var middleTop = topTo + 76f;
                    canvas.Save();
                    canvas.ClipRect(new SKRect(x0, middleTop, x0 + 107f, bottomFrom));
                    for (var yy = middleTop; yy < bottomFrom; yy += 16f)
                        canvas.DrawImage(corner, new SKRect(0f, 76f, 107f, 92f), new SKRect(x0, yy, x0 + 107f, yy + 16f), Smooth, null);
                    canvas.Restore();
                    canvas.DrawImage(corner, new SKRect(0f, 250f, 107f, 342f), new SKRect(x0, bottomFrom, x0 + 107f, bottomFrom + 92f), Smooth, null);
                }
                font.Size = 26f;
                canvas.DrawText(child.Condition, gapLeft + gapW / 2f, toY + 62f, SKTextAlign.Center, font, label);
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
        if (_animating) return;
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
                if (_horizontal)
                {
                    var raw = (e.Location.X - _press.X) / K;
                    var blocked = (raw > 0 && _index == 0) || (raw < 0 && _index >= _list.Count - 1);
                    _offset = blocked ? raw * 0.25f : raw;
                    InvalidateSurface();
                }
                else if (_vertical)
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
                if (_horizontal)
                {
                    var side = _offset < -240f && _index < _list.Count - 1 ? 1 : _offset > 240f && _index > 0 ? -1 : 0;
                    if (cancelled) side = 0;
                    Slide(side);
                }
                else if (_vertical)
                {
                    if (!cancelled) StartFling();
                }
                else if (!cancelled && !_moved)
                {
                    var x = e.Location.X / K;
                    var screenY = e.Location.Y / K;
                    var y = screenY + _scroll - Inset;
                    var done = false;
                    for (var i = _fixed.Count - 1; i >= 0 && !done; i--)
                    {
                        if (!_fixed[i].Rect.Contains(x, screenY)) continue;
                        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch (Exception) { /* no vibrator */ }
                        _fixed[i].Tap();
                        done = true;
                    }
                    for (var i = _hits.Count - 1; i >= 0 && !done; i--)
                    {
                        if (!_hits[i].Rect.Contains(x, y)) continue;
                        try { HapticFeedback.Default.Perform(HapticFeedbackType.Click); } catch (Exception) { /* no vibrator */ }
                        _hits[i].Tap();
                        done = true;
                    }
                }
                break;
            }
        }
    }

    /// <summary>Finishes a swipe: the pages slide the rest of the way (or back) so the neighbour follows the finger.</summary>
    private void Slide(int side)
    {
        var from = _offset;
        var to = side == 0 ? 0f : -side * DesignW;
        _animating = true;
        var start = _clock.ElapsedMilliseconds;
        const float Duration = 230f;
        _slide ??= Dispatcher.CreateTimer();
        _slide.Interval = TimeSpan.FromMilliseconds(16);
        void Tick(object? s, EventArgs a)
        {
            var t = Math.Min(1f, (_clock.ElapsedMilliseconds - start) / Duration);
            var eased = 1f - (1f - t) * (1f - t) * (1f - t);
            _offset = from + (to - from) * eased;
            if (t >= 1f)
            {
                _slide!.Stop();
                _slide.Tick -= Tick;
                if (side != 0) Select(_index + side);
                _offset = 0f;
                _animating = false;
            }
            InvalidateSurface();
        }
        _slide.Tick += Tick;
        _slide.Start();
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

    private readonly Dictionary<int, List<DexForm>> _formCache = [];
    private bool _formCacheTable;

    private static readonly string[] TypeNamesFr =
    [
        "Normal", "Combat", "Vol", "Poison", "Sol", "Roche", "Insecte", "Spectre", "Acier",
        "Feu", "Eau", "Plante", "Électrik", "Psy", "Glace", "Dragon", "Ténèbres", "Fée",
    ];

    /// <summary>The forms of a species: the ones with their own data from PokeAPI, then the cosmetic ones (Arceus and Silvally types, Unown letters...), which show "Artwork introuvable" until a picture exists.</summary>
    private List<DexForm>? FormsFor(DexLine entry, DexDetail? detail)
    {
        if (detail is null) return null;
        var table = DexTable.Current;
        if (_formCacheTable != (table is not null))
        {
            _formCache.Clear();
            _formCacheTable = table is not null;
        }
        if (_formCache.TryGetValue(entry.Number, out var cached)) return cached.Count > 0 ? cached : null;
        var list = new List<DexForm>(detail.Forms ?? []);
        if (table is not null && table.Cosmetic.TryGetValue(entry.Number, out var extra))
        {
            var baseForm = list.Count > 0 ? list[0] : null;
            foreach (var (slug, formId, nameFr) in extra)
            {
                if (list.Any(f => f.Slug == slug)) continue;
                var typeIndex = Array.IndexOf(TypeFiles, formId);
                var typed = entry.Number is 493 or 773 && typeIndex >= 0;
                var label = nameFr
                    ?? (typed ? "Type " + TypeNamesFr[typeIndex]
                    : formId == "exclamation" ? "!" : formId == "question" ? "?" : formId.Length == 1 ? formId.ToUpperInvariant()
                    : char.ToUpperInvariant(formId[0]) + formId[1..].Replace('-', ' '));
                list.Add(new DexForm(slug, entry.Number, label, typed ? typeIndex : baseForm?.Type1 ?? entry.Type1, typed ? typeIndex : baseForm?.Type2 ?? entry.Type2,
                    baseForm?.Stats ?? entry.Stats, baseForm?.HeightM ?? detail.HeightM, baseForm?.WeightKg ?? detail.WeightKg,
                    baseForm?.Abilities ?? [], baseForm?.Hidden ?? "", true));
            }
        }
        _formCache[entry.Number] = list;
        return list.Count > 0 ? list : null;
    }

    private void PickSex(bool female, int target)
    {
        var forms = FormsFor(Entry, Detail);
        var onFemaleForm = forms is not null && _form < forms.Count && forms[_form].Slug.EndsWith("-female", StringComparison.Ordinal);
        if (target >= 0) _form = target;
        else if (!female && onFemaleForm) _form = 0;
        _female = female;
        InvalidateSurface();
    }

    private static HashSet<string>? GamesOf(string? slug)
    {
        if (slug is null) return null;
        if (slug.Contains("-mega") || slug.EndsWith("-primal", StringComparison.Ordinal))
            return ["x", "y", "omega-ruby", "alpha-sapphire", "sun", "moon", "ultra-sun", "ultra-moon", "lets-go-pikachu", "lets-go-eevee", "legends-za"];
        if (slug.Contains("-gmax")) return ["sword", "shield"];
        if (slug.Contains("-alola")) return ["sun", "moon", "ultra-sun", "ultra-moon"];
        if (slug.Contains("-galar")) return ["sword", "shield"];
        if (slug.Contains("-hisui")) return ["legends-arceus"];
        if (slug.Contains("-paldea")) return ["scarlet", "violet"];
        return null;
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

    private static Dictionary<int, float> Effectiveness(int type1, int type2)
    {
        var result = new Dictionary<int, float>();
        for (var defend = 0; defend < 18; defend++) result[defend] = 1f;
        var name = TypeFiles;
        foreach (var owned in type1 == type2 ? new[] { type1 } : new[] { type1, type2 })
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

}
