using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>The Pokémon summary screen of the design (Figma "Pokemon Summery"): opens when a Pokémon is tapped in the boxes or on the home screen. Swipe to the next or previous Pokémon of the boxes.</summary>
public sealed class PokemonSummaryPage : ContentPage
{
    public PokemonSummaryPage(IReadOnlyList<BankEntry> entries, int index, Func<BankEntry, Task<MonSummary?>> load, ISpriteService sprites)
    {
        NavigationPage.SetHasNavigationBar(this, false);
        BackgroundColor = Color.FromArgb("#CFEAF3");
        Content = new PokemonSummaryView(entries, index, load, sprites) { Close = () => _ = Navigation.PopAsync() };
    }
}

/// <summary>Skia drawing of the summary, in the design units of the 1080-wide Figma frame (5011 high).</summary>
public sealed class PokemonSummaryView : SKCanvasView
{
    private const float DesignW = 1080f, DesignH = 5011f;
    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private static readonly SKColor Teal = SKColor.Parse("#63C1D9");
    private static readonly SKColor Ink = SKColor.Parse("#000300");
    private static readonly SKColor Soft = SKColor.Parse("#A9DCEB");
    private static readonly PKHeX.Core.GameStrings French = PKHeX.Core.GameInfo.GetStrings("fr");

    private static readonly string[] TypeFiles =
    [
        "normal", "fighting", "flying", "poison", "ground", "rock", "bug", "ghost", "steel",
        "fire", "water", "grass", "electric", "psychic", "ice", "dragon", "dark", "fairy",
    ];

    // The colour behind the model and on the move buttons, by type (PKHeX order).
    private static readonly string[] TypeColors =
    [
        "#A8A878", "#D2554A", "#8FA8E8", "#A55AC2", "#D8B25A", "#B8A058", "#9CB82C", "#735A98", "#8A9AAE",
        "#F08030", "#4A8FE0", "#5BB347", "#F2C830", "#F25A8A", "#6CD0E0", "#6A3CE8", "#5A4A48", "#EE90C8",
    ];

    // PKHeX ball number → picture name (1 = Master … 37).
    private static readonly string[] Balls =
    [
        "poke", "master", "ultra", "great", "poke", "safari", "net", "dive", "nest", "repeat", "timer", "luxury", "premier",
        "dusk", "heal", "quick", "cherish", "fast", "level", "lure", "heavy", "love", "friend", "moon", "sport", "dream",
        "beast", "strange", "la_poke", "la_great", "la_ultra", "la_feather", "la_wing", "la_jet", "la_heavy", "la_leaden", "la_gigaton", "la_origin",
    ];

    private const string Sum = "rotomphone/summary/summary_";

    private static readonly HashSet<string> RibbonKeys =
    [
        "alert", "alola_champion", "artist", "battle_champion", "battle_memory", "battle_royal_master", "battle_tree_great", "battle_tree_master",
        "beauty_master", "best_friends", "birthday", "careless", "champion", "classic", "cleverness_master", "contest_memory", "contest_star",
        "coolness_master", "country", "cuteness_master", "downcast", "earth", "effort", "event", "footprint", "galar_champion", "gorgeous",
        "gorgeous_royal", "hisui", "hoenn_champion", "kalos_champion", "legend", "master_rank", "national_champion", "national",
        "once_in_a_lifetime", "paldea_champion", "partner", "premier", "record", "regional_champion", "relax", "royal", "shock",
        "sinnoh_champion", "skillful_battler", "smile", "snooze", "souvenir", "special", "toughness_master", "tower_master", "training",
        "twinkling_star", "wishing", "world_champion", "world",
    ];

    private static readonly string[] MarkKeys =
    [
        "absent_minded", "alpha", "angry", "blizzard", "calmness", "charismatic", "cloudy", "crafty", "curry", "dawn", "destiny", "dry", "dusk",
        "ferocious", "fishing", "flustered", "gourmand", "humble", "intellectual", "intense", "itemfinder", "jittery", "joyful", "jumbo", "kindly",
        "lunchtime", "mightiest", "mini", "misty", "partner", "peeved", "prideful", "pumped_up", "rainy", "rare", "rowdy", "sandstorm", "scowling",
        "sleepy_time", "slump", "smiley", "snowy", "stormy", "teary", "thorny", "titan", "uncommon", "unsure", "upbeat", "vigor", "zero_energy", "zoned_out",
    ];

    // Language number (PKHeX) → label picture.
    private static string LangFile(int language) => language switch
    {
        1 => "jpn", 2 => "eng", 3 => "fra", 4 => "ita", 5 => "ger", 7 => "spa", 8 => "kor", 9 => "chs", 10 => "cht", _ => "unknown",
    };

    // Origin game (PKHeX game number, or the name for the newest games) → origin-mark picture.
    private static string? OriginMark(int version, string name)
    {
        if (name.Contains("Z-A", StringComparison.OrdinalIgnoreCase)) return "legendsza";
        return version switch
        {
            35 or 36 or 37 or 38 or 39 or 40 or 41 => "1g2g",
            4 or 5 => "frlgremake",
            24 or 25 or 26 or 27 => "6g",
            30 or 31 or 32 or 33 => "7g",
            34 => "pogo",
            42 or 43 => "letsgo",
            44 or 45 => "8g",
            48 or 49 => "dpremake",
            47 => "legendsa",
            50 or 51 => "9g",
            _ => null,
        };
    }

    // Origin game (PKHeX game number) → the game's stamp.
    private static string? StampOf(int version, string name)
    {
        if (name.Contains("Z-A", StringComparison.OrdinalIgnoreCase)) return "rotomphone/pokedex/stamp_legends_za.png";
        if (version == 34) return $"{Sum}stamp_go.png";
        var stamp = version switch
        {
            1 => "saphir", 2 => "rubis", 3 => "emeraude", 4 => "rouge_feu", 5 => "vert_feuille", 7 => "heart_gold", 8 => "soul_silver",
            10 => "diamant", 11 => "perle", 12 => "platine", 20 => "blanc", 21 => "noir", 22 => "blanc2", 23 => "noir2",
            24 => "x", 25 => "y", 26 => "saphir_alpha", 27 => "rubis_omega", 30 => "soleil", 31 => "lune", 32 => "ultra_soleil", 33 => "ultra_lune",
            35 => "rouge", 36 => "vert", 37 => "bleu", 38 => "jaune", 39 => "or", 40 => "argent", 41 => "cristal",
            42 => "letsgo_pikachu", 43 => "letsgo_evolie", 44 => "epee", 45 => "bouclier", 47 => "legends_arceus",
            48 => "diamant_etincelant", 49 => "perle_scintillante", 50 => "ecarlate", 51 => "violet", _ => null,
        };
        return stamp is null ? null : $"rotomphone/pokedex/stamp_{stamp}.png";
    }

    private static string Letters(string text)
    {
        var result = new System.Text.StringBuilder();
        foreach (var c in text) if (char.IsLetter(c)) result.Append(char.ToLowerInvariant(c));
        return result.ToString();
    }

    // The picture of a ribbon or mark from its name ("Kalos Champion Ribbon", "Lunchtime Mark"), or null when none was drawn.
    private static string? AwardFile(string name)
    {
        var plain = Letters(name);
        if (plain.EndsWith("mark", StringComparison.Ordinal))
        {
            var key = plain[..^4];
            return MarkKeys.FirstOrDefault(k => Letters(k) == key) is { } m ? $"{Sum}mark_{m}.png" : null;
        }
        if (plain.EndsWith("ribbon", StringComparison.Ordinal)) plain = plain[..^6];
        return RibbonKeys.FirstOrDefault(k => Letters(k) == plain) is { } r ? $"{Sum}ribbon_{r}_ribbon.png" : null;
    }

    private static readonly string[] StatLabels = ["PV", "Attaque", "Défense", "Atq. Spé", "Déf. Spé.", "Vitesse"];

    private sealed class Card
    {
        public MonSummary? Mon;
        public SKImage? Art;
        public SKImage? Item;
        public bool Asked;
    }

    private readonly IReadOnlyList<BankEntry> _entries;
    private readonly Func<BankEntry, Task<MonSummary?>> _load;
    private readonly ISpriteService _sprites;
    private readonly Dictionary<int, Card> _cards = [];
    private readonly Dictionary<SKBitmap, SKImage> _frames = [];
    private int _index;
    private float _offset;
    private bool _animating, _horizontal, _vertical;
    private IDispatcherTimer? _slide;
    private IDispatcherTimer? _tick;
    private long _elapsed;
    private bool _spriteMoving;
    private readonly Dictionary<string, SKImage> _images = [];
    private readonly HashSet<string> _loading = [];
    private readonly List<(SKRect Rect, Action Tap)> _hits = [];
    private readonly List<(SKRect Rect, Action Tap)> _fixed = [];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly List<(long T, float Y)> _samples = [];
    private IDispatcherTimer? _timer;
    private float _scroll, _velocity;
    private long _lastTick;
    private SKPoint _press, _finger;
    private bool _down, _moved;
    private string? _popup;

    public PokemonSummaryView(IReadOnlyList<BankEntry> entries, int index, Func<BankEntry, Task<MonSummary?>> load, ISpriteService sprites)
    {
        _entries = entries;
        _load = load;
        _sprites = sprites;
        _index = Math.Clamp(index, 0, Math.Max(0, entries.Count - 1));
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
        Loaded += (_, _) => StartTicking();
        Unloaded += (_, _) => { _tick?.Stop(); _tick = null; };
        Ensure(_index);
    }

    public Action? Close { get; set; }

    private float K => CanvasSize.Width > 0 ? CanvasSize.Width / DesignW : 1f;

    private float ViewH => CanvasSize.Height / K;

    private float MaxScroll => Math.Max(0f, DesignH - ViewH);

    // The animated model moves, so the page repaints about 25 times a second while one is on screen.
    private void StartTicking()
    {
        if (_tick is not null) return;
        _tick = Dispatcher.CreateTimer();
        _tick.Interval = TimeSpan.FromMilliseconds(40);
        _tick.Tick += (_, _) =>
        {
            _elapsed += 40;
            if (_spriteMoving) InvalidateSurface();
        };
        _tick.Start();
    }

    /// <summary>Loads a Pokémon of the boxes (and its neighbours, so a swipe shows them at once).</summary>
    private void Ensure(int index)
    {
        for (var i = index - 1; i <= index + 1; i++)
        {
            if (i < 0 || i >= _entries.Count) continue;
            if (!_cards.TryGetValue(i, out var card)) _cards[i] = card = new Card();
            if (card.Asked) continue;
            card.Asked = true;
            var slot = i;
            _ = LoadCardAsync(card, _entries[slot]);
        }
    }

    private async Task LoadCardAsync(Card card, BankEntry entry)
    {
        try
        {
            card.Mon = await _load(entry);
            MainThread.BeginInvokeOnMainThread(InvalidateSurface);
            if (card.Mon is not { } mon) return;
            if (await DexArt.GetAsync(mon.Species, mon.IsShiny, mon.Gender == 1, true) is { } path)
            {
                using var bitmap = SKBitmap.Decode(path);
                if (bitmap is not null) card.Art = SKImage.FromBitmap(bitmap);
            }
            if (mon.HeldItemName is { Length: > 0 } itemName && await ItemArt.GetAsync(itemName) is { } itemPath)
            {
                using var bitmap = SKBitmap.Decode(itemPath);
                if (bitmap is not null) card.Item = SKImage.FromBitmap(bitmap);
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("summary", $"Loading a Pokémon failed: {error.Message}");
        }
        MainThread.BeginInvokeOnMainThread(InvalidateSurface);
    }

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
                AppLog.Warn("summary", $"Image {path} missing: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (loaded is not null) _images[path] = loaded;
                InvalidateSurface();
            });
        });
        return null;
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        var k = e.Info.Width / DesignW;
        canvas.Clear(SKColor.Parse("#D4EEF6"));
        _hits.Clear();
        _fixed.Clear();
        _spriteMoving = false;
        canvas.Save();
        canvas.Scale(k);
        canvas.Save();
        canvas.Translate(_offset, -_scroll);
        if (_cards.TryGetValue(_index, out var current)) DrawPage(canvas, current, true);
        canvas.Restore();
        if (_offset != 0f)
        {
            var side = _offset < 0f ? 1 : -1;
            if (_cards.TryGetValue(_index + side, out var other))
            {
                canvas.Save();
                canvas.Translate(_offset + side * DesignW, -_scroll);
                DrawPage(canvas, other, false);
                canvas.Restore();
            }
        }
        canvas.Restore();

        // The popup (item, talent, nature, ribbon…) stays on screen and closes on a tap.
        canvas.Save();
        canvas.Scale(k);
        if (_popup is not null)
        {
            using var shade = new SKPaint { Color = SKColors.Black.WithAlpha(150), IsAntialias = true };
            using var font = new SKFont(RotomFont.Face, 36f) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
            using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
            var lines = Wrap(_popup, font, 840f).Take(6).ToList();
            var height = 70f + lines.Count * 46f;
            var box = new SKRect(80f, ViewH - 260f - height, 1000f, ViewH - 260f);
            canvas.DrawRoundRect(box, 28f, 28f, shade);
            var y = box.Top + 66f;
            foreach (var line in lines)
            {
                canvas.DrawText(line, box.Left + 40f, y, SKTextAlign.Left, font, white);
                y += 46f;
            }
            _fixed.Add((new SKRect(0f, 0f, DesignW, ViewH), () => { _popup = null; InvalidateSurface(); }));
        }
        else
        {
            var exit = new SKRect(470f, ViewH - 157f - 30f, 610f, ViewH - 30f);
            if (Img("rotomphone/shell/menu_close_button.png") is { } close) canvas.DrawImage(close, exit, Smooth);
            _fixed.Add((exit, () => Close?.Invoke()));
        }
        canvas.Restore();
    }

    private void DrawPage(SKCanvas canvas, Card card, bool live)
    {
        if (card.Mon is not { } mon)
        {
            using var wait = new SKFont(RotomFont.Face, 44f) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
            using var ink = new SKPaint { Color = SKColor.Parse("#7FB4C4"), IsAntialias = true };
            canvas.DrawText(card.Asked ? "Chargement…" : "", 540f, 900f, SKTextAlign.Center, wait, ink);
            return;
        }
        using var font = new SKFont(RotomFont.Face, 40f) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
        using var paint = new SKPaint { IsAntialias = true };

        void Fill(SKRect rect, SKColor color, float radius = 0f)
        {
            paint.Style = SKPaintStyle.Fill;
            paint.Color = color;
            if (radius > 0f) canvas.DrawRoundRect(rect, radius, radius, paint);
            else canvas.DrawRect(rect, paint);
        }

        void Stroke(SKRect rect, SKColor color, float width, float radius)
        {
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = width;
            paint.Color = color;
            canvas.DrawRoundRect(rect, radius, radius, paint);
            paint.Style = SKPaintStyle.Fill;
        }

        // Text whose top edge is at "top", like the design's text boxes.
        void Text(string text, float x, float top, float size, SKColor color, SKTextAlign align = SKTextAlign.Left, float maxWidth = 0f)
        {
            font.Size = size;
            if (maxWidth > 0f)
                while (font.MeasureText(text) > maxWidth && font.Size > 14f) font.Size -= 1f;
            paint.Color = color;
            canvas.DrawText(text, x, top + font.Size * 0.82f, align, font, paint);
        }

        void Draw(string path, SKRect rect, float alpha = 1f)
        {
            if (Img(path) is not { } image) return;
            using var p = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * alpha)) };
            canvas.DrawImage(image, rect, Smooth, p);
        }

        void Hit(SKRect rect, Action tap) { if (live) _hits.Add((rect, tap)); }

        void Bar(string title, float top)
        {
            Fill(new SKRect(40f, top, 1041f, top + 60f), Soft);
            Text(title, 540f, top + 9f, 38f, Teal, SKTextAlign.Center);
        }

        void Pill(SKRect rect, string text, float size = 32f, SKColor? color = null)
        {
            Fill(rect, SKColors.White.WithAlpha(235), rect.Height / 2f);
            Stroke(rect, SKColor.Parse("#BFE3EE"), 3f, rect.Height / 2f);
            Text(text, rect.MidX, rect.Top + (rect.Height - size) / 2f - 2f, size, color ?? Ink, SKTextAlign.Center, rect.Width - 30f);
        }

        var type1 = mon.Types.Count > 0 ? mon.Types[0] : 0;
        var type2 = mon.Types.Count > 1 ? mon.Types[1] : type1;

        // ── Top: the model on the background of its first type, with the header on it.
        var tint = SKColor.Parse(TypeColors[Math.Clamp(type1, 0, 17)]);
        using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 790f), [tint.WithAlpha(255), Lighten(tint)], SKShaderTileMode.Clamp))
        {
            paint.Shader = shader;
            canvas.DrawRect(new SKRect(0, 0, DesignW, 807f), paint);
            paint.Shader = null;
        }
        Draw($"{Sum}bg_{TypeFiles[Math.Clamp(type1, 0, 17)]}.png", new SKRect(0f, 0f, 1080f, 807f));
        // The page's own background goes over the type background (it has two bumps at its top that must show).
        Draw($"{Sum}page_background.png", new SKRect(6f, 719f, 1074f, 5011f));
        DrawModel(canvas, card, mon, live);
        var ball = Balls[Math.Clamp(mon.Ball, 0, Balls.Length - 1)];
        Draw($"rotomphone/balls/ball_{ball}.png", new SKRect(32f, 67f, 97f, 132f));
        var name = mon.DisplayName;
        Text(name, 108f, 62f, 52f, SKColors.White, SKTextAlign.Left, 330f);
        font.Size = 52f;
        var nameEnd = 108f + Math.Min(330f, font.MeasureText(name));
        if (mon.Gender is 0 or 1) Draw(mon.Gender == 0 ? "rotomphone/shell/icon_gender_male.png" : "rotomphone/shell/icon_gender_female.png", new SKRect(nameEnd + 16f, 78f, nameEnd + 62f, 124f));
        Text($"N. {mon.Level}", 505f, 64f, 48f, SKColors.White);
        Draw($"{Sum}lang_{LangFile(mon.Met?.Language ?? 0)}.png", new SKRect(675f, 73f, 795f, 123f));
        var stamp = StampOf(mon.Met?.Version ?? 0, mon.Met?.VersionName ?? "");
        // Top: the last game it came from (for now the game it was met in).
        if (stamp is not null) Draw(stamp, new SKRect(800f, 62f, 880f, 142f));
        Draw($"{Sum}star_off.png", new SKRect(930f, 52f, 1019f, 137f));

        // Mega / Giga buttons: greyed until the forms the Pokémon has been through are recorded.
        Draw($"{Sum}form_mega_off.png", new SKRect(29f, 728f, 99f, 798f));
        Draw($"{Sum}form_gmax_off.png", new SKRect(120f, 728f, 190f, 798f));
        // Right: the game it originates from.
        if (stamp is not null) Draw(stamp, new SKRect(965f, 718f, 1055f, 808f));

        // ── Number, name and types.
        Fill(new SKRect(17f, 839f, 580f, 941f), SKColors.White.WithAlpha(235), 22f);
        Text($"N° {mon.Species:0000}", 120f, 868f, 40f, Ink, SKTextAlign.Right, 190f);
        var species = mon.Species is >= 1 and <= 1025 ? DexCatalog.All[mon.Species - 1].NameFr : mon.SpeciesName;
        Text(species, 335f, 868f, 40f, Ink, SKTextAlign.Left, 230f);
        var typeX = type1 == type2 ? new[] { 710f } : new[] { 591f, 829f };
        var typeList = type1 == type2 ? new[] { type1 } : new[] { type1, type2 };
        for (var i = 0; i < typeList.Length; i++)
            Draw($"rotomphone/pokedex/type_pill_{TypeFiles[Math.Clamp(typeList[i], 0, 17)]}.png", new SKRect(typeX[i], 866f, typeX[i] + 235f, 913f));

        // ── Pokérus, shiny and origin marks, then the marking shapes and the colour boxes.
        if (mon.Pokerus is { Supported: true } rus && rus.Status != PokerusStatus.Susceptible)
            Draw($"{Sum}pkrs_{(rus.Status == PokerusStatus.Infectious ? "infected" : "cured")}.png", new SKRect(63f, 1006f, 123f, 1066f));
        if (mon.IsShiny) Draw("rotomphone/shell/icon_shiny_star.png", new SKRect(133f, 1006f, 193f, 1066f));
        if (OriginMark(mon.Met?.Version ?? 0, mon.Met?.VersionName ?? "") is { } originMark) Draw($"{Sum}region_{originMark}.png", new SKRect(203f, 1006f, 263f, 1066f));
        Fill(new SKRect(312f, 982f, 644f, 1078f), SKColor.Parse("#B6DEE9"), 48f);
        var marks = mon.Markings;
        string[] shapes = ["circle", "triangle", "square", "heart", "star", "diamond"];
        for (var i = 0; i < 6; i++)
        {
            var on = i < marks.Count && marks[i].Value > 0;
            Draw($"{Sum}mark_{shapes[i]}_{(on ? "on" : "off")}.png", new SKRect(326f + i * 51f, 1006f, 326f + i * 51f + 44f, 1050f));
        }
        Fill(new SKRect(675f, 982f, 1050f, 1074f), SKColor.Parse("#B6DEE9"), 46f);
        for (var i = 0; i < 5; i++) Fill(new SKRect(718f + i * 60f, 1003f, 767f + i * 60f, 1052f), SKColor.Parse("#F2F9FA"), 6f);

        // ── Stats: hexagon.
        var up = mon.NatureUp;
        var down = mon.NatureDown;
        (string Label, float X, float Top, SKTextAlign Align, int Stat, float VX, float VTop, SKTextAlign VAlign)[] hex =
        [
            ("PV", 299f, 1174f, SKTextAlign.Left, 0, 337f, 1137f, SKTextAlign.Right),
            ("Attaque", 436f, 1239f, SKTextAlign.Left, 1, 432f, 1192f, SKTextAlign.Left),
            ("Défense", 436f, 1403f, SKTextAlign.Left, 2, 432f, 1447f, SKTextAlign.Left),
            ("Vitesse", 263f, 1468f, SKTextAlign.Left, 5, 340f, 1504f, SKTextAlign.Right),
            ("Déf. Spé.", 72f, 1403f, SKTextAlign.Left, 4, 198f, 1447f, SKTextAlign.Right),
            ("Atq. Spé.", 71f, 1239f, SKTextAlign.Left, 3, 198f, 1196f, SKTextAlign.Right),
        ];
        foreach (var h in hex)
        {
            var color = h.Stat == up ? SKColor.Parse("#E66F82") : h.Stat == down ? SKColor.Parse("#6FB0E6") : Teal;
            Text(h.Label, h.X, h.Top, 34f, color, h.Align);
            Text(Stat(mon.Stats, h.Stat).ToString(), h.VX, h.VTop, 34f, Ink, h.VAlign);
        }
        DrawHexagon(canvas, paint, mon);

        // ── Stats: table.
        Fill(new SKRect(29f, 1570f, 588f, 1917f), SKColors.White.WithAlpha(215), 18f);
        Text("Base", 161f, 1565f, 30f, Teal);
        Text("IV", 405f, 1565f, 30f, Teal, SKTextAlign.Center);
        Text("EV", 469f, 1565f, 30f, Teal, SKTextAlign.Center);
        Text("Stats", 511f, 1565f, 30f, Teal);
        for (var i = 0; i < 6; i++)
        {
            var top = 1606f + i * 51.3f;
            if (i > 0) { paint.Color = SKColor.Parse("#BFE3EE"); canvas.DrawRect(new SKRect(30f, top - 1f, 588f, top + 1f), paint); }
            Text(StatLabels[i], 42f, top + 1f, 30f, Teal);
            var baseValue = Stat(mon.BaseStats, i);
            Text(baseValue.ToString(), 212f, top, 30f, Ink, SKTextAlign.Right);
            Fill(new SKRect(236f, top + 25f, 365.5f, top + 36.8f), SKColor.Parse("#14121D"), 6f);
            Fill(new SKRect(237f, top + 26f, 237f + 128.5f * Math.Clamp(baseValue / 255f, 0f, 1f), top + 35.8f), SKColor.Parse("#54BD7A"), 5f);
            Text(Stat(mon.IVs, i).ToString(), 423f, top, 30f, Ink, SKTextAlign.Right);
            Text(Stat(mon.EVs, i).ToString(), 494f, top, 30f, Ink, SKTextAlign.Right);
            Text(Stat(mon.Stats, i).ToString(), 566f, top, 30f, Ink, SKTextAlign.Right);
        }

        // ── Moves.
        Text("Capacités", 866f, 1131f, 32f, Teal, SKTextAlign.Center);
        for (var i = 0; i < 4; i++)
        {
            var top = 1192f + i * 112f;
            var rect = new SKRect(672f, top, 1055f, top + 96f);
            var move = i < mon.Moves.Count && mon.Moves[i].Id > 0 ? mon.Moves[i] : null;
            if (move is null)
            {
                Fill(rect, SKColors.White.WithAlpha(120), 40f);
                continue;
            }
            Draw($"{Sum}movebutton_{TypeFiles[Math.Clamp(move.Type, 0, 17)]}.png", new SKRect(669f, top - 5f, 1058f, top + 102f));
            var moveName = move.Id < French.movelist.Length && French.movelist[move.Id].Length > 0 ? French.movelist[move.Id] : move.Name;
            Text(moveName, 870f, top + 12f, 32f, SKColor.Parse("#F2F9FA"), SKTextAlign.Center, 330f);
            Text($"PP {move.PP}/{move.MaxPP}", 956f, top + 54f, 30f, SKColor.Parse("#F2F9FA"), SKTextAlign.Center);
            var text = move.Effect;
            if (text.Length > 0) Hit(rect, () => { _popup = $"{moveName} : {text}"; InvalidateSurface(); });
        }

        // ── Held item.
        var item = mon.HeldItem > 0 && mon.HeldItem < French.itemlist.Length ? French.itemlist[mon.HeldItem] : null;
        Pill(new SKRect(708f, 1731f, 1017f, 1831f), "", 32f);
        if (card.Item is { } itemIcon) canvas.DrawImage(itemIcon, new SKRect(722f, 1741f, 792f, 1821f), Smooth);
        Text(item ?? "Aucun objet", 905f, 1766f, 30f, Ink, SKTextAlign.Center, 190f);
        if (item is not null && mon.HeldItemEffect is { Length: > 0 } itemEffect) Hit(new SKRect(708f, 1731f, 1017f, 1831f), () => { _popup = $"{item} : {itemEffect}"; InvalidateSurface(); });

        // ── Ability and nature.
        Text("Talent", 292f, 1930f, 34f, Teal, SKTextAlign.Center);
        Text("Nature", 788f, 1930f, 34f, Teal, SKTextAlign.Center);
        var ability = mon.Ability is { } a && a > 0 && a < French.abilitylist.Length ? French.abilitylist[a] : mon.AbilityName;
        Pill(new SKRect(62f, 1990f, 522f, 2069f), ability ?? "—", 34f);
        if (mon.AbilityEffect is { Length: > 0 } abilityEffect) Hit(new SKRect(62f, 1990f, 522f, 2069f), () => { _popup = $"{ability} : {abilityEffect}"; InvalidateSurface(); });
        var nature = mon.Nature is { } n && n >= 0 && n < French.natures.Length ? French.natures[n] : mon.NatureName;
        Pill(new SKRect(558f, 1990f, 1018f, 2069f), nature ?? "—", 34f);

        // ── Happiness: five stars filling with the friendship value.
        Text("Bonheur", 531f, 2060f, 34f, Teal, SKTextAlign.Center);
        var filled = Math.Clamp(mon.Friendship / 255f, 0f, 1f) * 5f;
        Fill(new SKRect(398f, 2105f, 664f, 2185f), SKColors.White.WithAlpha(220), 40f);
        for (var i = 0; i < 5; i++) DrawStar(canvas, paint, 436f + i * 52f, 2145f, 22f, Math.Clamp(filled - i, 0f, 1f));
        Hit(new SKRect(398f, 2105f, 664f, 2185f), () => { _popup = $"Bonheur : {mon.Friendship} / 255"; InvalidateSurface(); });

        // ── Trainer: D.O., name, ID and secret ID.
        var cells = new (string Label, string Value, float X, float W)[]
        {
            ("D.O.", mon.OriginalTrainer, 44f, 330f),
            ("N° ID", mon.TrainerId?.ToString("000000") ?? "—", 428f, 270f),
            ("N° SID", mon.SecretId?.ToString("000000") ?? "—", 738f, 300f),
        };
        foreach (var c in cells)
        {
            Fill(new SKRect(c.X, 2227f, c.X + 120f, 2306f), SKColors.White.WithAlpha(235), 38f);
            Text(c.Label, c.X + 60f, 2250f, 34f, Ink, SKTextAlign.Center, 100f);
            Fill(new SKRect(c.X + 110f, 2227f, c.X + c.W, 2306f), Teal, 38f);
            Text(c.Value, c.X + 110f + (c.W - 110f) / 2f, 2250f, 34f, SKColors.White, SKTextAlign.Center, c.W - 130f);
        }

        // ── Trainer memo, on the map of the region it was met in.
        Text("Mémo Dresseur", 540f, 2475f, 36f, Teal, SKTextAlign.Center);
        var memo = new SKRect(61f, 2548f, 1025f, 3096f);
        Fill(memo, SKColors.White.WithAlpha(230), 6f);
        Draw($"{Sum}map_{MapOf(mon)}.png", memo);
        Fill(memo, SKColors.Black.WithAlpha(110));
        float memoY = 2575f;
        font.Size = 38f;
        foreach (var line in Wrap(MemoText(mon), font, 900f).Take(11))
        {
            Text(line, 90f, memoY, 38f, SKColors.White);
            memoY += 46f;
        }
        Draw($"{Sum}memo_corner_tl.png", new SKRect(41f, 2468f, 93f, 2520f));
        canvas.Save(); canvas.Scale(-1f, 1f, 540f, 0f);
        Draw($"{Sum}memo_corner_tl.png", new SKRect(41f, 2468f, 93f, 2520f));
        canvas.Restore();
        canvas.Save(); canvas.Scale(1f, -1f, 0f, 2788f);
        Draw($"{Sum}memo_corner_tl.png", new SKRect(41f, 2468f, 93f, 2520f));
        canvas.Restore();
        canvas.Save(); canvas.Scale(-1f, -1f, 540f, 2788f);
        Draw($"{Sum}memo_corner_tl.png", new SKRect(41f, 2468f, 93f, 2520f));
        canvas.Restore();
        if (mon.Met is { } eggMet && (eggMet.WasEgg || eggMet.IsEgg)) Draw($"{Sum}egg_badge.png", new SKRect(852f, 2841f, 1080f, 3003f));

        // ── Games visited: the game it came from, and Bank / Home.
        Bar("Jeux Visité", 3226f);
        var visited = new List<string>();
        if (stamp is not null) visited.Add(stamp);
        for (var i = 0; i < visited.Count; i++) Draw(visited[i], new SKRect(45f + i * 121f, 3323f, 145f + i * 121f, 3423f));
        if (visited.Count == 0) Text(mon.Met is { VersionName.Length: > 0 } mv ? mv.VersionName : "Origine inconnue", 540f, 3350f, 34f, SKColor.Parse("#7FB4C4"), SKTextAlign.Center);

        // ── Ribbons and marks, seven to a line.
        Bar("Rubans & Emblèmes", 3758f);
        var ribbons = mon.RibbonNames;
        if (ribbons.Count == 0) Text("Aucun ruban", 540f, 3860f, 34f, SKColor.Parse("#7FB4C4"), SKTextAlign.Center);
        for (var i = 0; i < ribbons.Count; i++)
        {
            var label = ribbons[i];
            var cell = new SKRect(138f + i % 7 * 112f, 3852f + i / 7 * 112f, 138f + i % 7 * 112f + 100f, 3852f + i / 7 * 112f + 100f);
            if (AwardFile(label) is { } file) Draw(file, cell);
            else
            {
                Fill(cell, SKColors.White.WithAlpha(200), 20f);
                Text(label.Length > 8 ? label[..8] : label, cell.MidX, cell.MidY - 12f, 22f, Teal, SKTextAlign.Center, 90f);
            }
            Hit(cell, () => { _popup = label; InvalidateSurface(); });
        }

        // ── Gimmicks.
        Bar("Gimmicks", 4257f);
        Text("Puissance Cachée", 780f, 4330f, 32f, Teal, SKTextAlign.Center);
        if (mon.HiddenPowerType is { } hp && hp is >= 0 and < 18)
            Draw($"rotomphone/pokedex/type_pill_{TypeFiles[hp]}.png", new SKRect(660f, 4387f, 895f, 4434f));
        Text("Type Téracristal", 40f, 4330f, 32f, Teal);
        if (mon.TeraType is { } tera && tera is >= 0 and < 18) Draw($"{Sum}tera_{TypeFiles[tera]}.png", new SKRect(40f, 4380f, 100f, 4440f));
        else Text("—", 40f, 4390f, 34f, Teal);
    }

    // The model: the animated one when there is one (tap: its cry), else the HOME render.
    private void DrawModel(SKCanvas canvas, Card card, MonSummary mon, bool live)
    {
        SKImage? image = null;
        var animated = false;
        if (_sprites.TryGetShowdown(mon.Look, out var sprite))
        {
            if (sprite is not null)
            {
                var frame = sprite.FrameAt(_elapsed);
                if (!_frames.TryGetValue(frame, out image))
                {
                    if (_frames.Count > 400) _frames.Clear();
                    _frames[frame] = image = SKImage.FromBitmap(frame);
                }
                animated = true;
                if (live) _spriteMoving = true;
            }
            else image = card.Art;
        }
        else _sprites.WarmShowdown(mon.Look, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
        if (image is not null)
        {
            var scale = Math.Min(575f / image.Width, 575f / image.Height);
            var w = image.Width * scale;
            var h = image.Height * scale;
            canvas.DrawImage(image, new SKRect(540f - w / 2f, 700f - h, 540f + w / 2f, 700f), animated ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None) : Smooth);
        }
        if (live)
            _hits.Add((new SKRect(190f, 125f, 890f, 720f), () =>
            {
                if (IPlatformApplication.Current?.Services.GetService<CryService>() is { } cries)
                {
                    var look = mon.Look;
                    _ = Task.Run(() => cries.PlayAsync(look));
                }
            }));
    }

    // The region of the map behind the memo: where the Pokémon was met.
    private static string MapOf(MonSummary mon)
    {
        var game = (mon.Met?.VersionName ?? "") + " " + (mon.Met?.MetLocationName ?? "");
        string[] regions = ["Kanto", "Johto", "Hoenn", "Sinnoh", "Unova", "Kalos", "Alola", "Galar", "Paldea", "Hisui"];
        string[] files = ["kanto", "johto", "hoenn", "sinnoh", "unys", "kalos", "alola", "galar", "paldea", "hisui"];
        for (var i = 0; i < regions.Length; i++)
            if (game.Contains(regions[i], StringComparison.OrdinalIgnoreCase)) return files[i];
        if (game.Contains("Kitakami", StringComparison.OrdinalIgnoreCase) || game.Contains("Septentria", StringComparison.OrdinalIgnoreCase)) return "septentria";
        if (game.Contains("Blueberry", StringComparison.OrdinalIgnoreCase) || game.Contains("Myrtille", StringComparison.OrdinalIgnoreCase)) return "myrtille";
        return mon.Generation switch { 1 => "kanto", 2 => "johto", 3 => "hoenn", 4 => "sinnoh", 5 => "unys", 6 => "kalos", 7 => "alola", 8 => "galar", 9 => "paldea", _ => "unknown" };
    }

    private static string MemoText(MonSummary mon)
    {
        var parts = new List<string>();
        var nature = mon.Nature is { } n && n >= 0 && n < French.natures.Length ? French.natures[n] : null;
        if (nature is not null) parts.Add($"{nature} de nature.");
        if (mon.Met is { } met)
        {
            var date = DateTime.TryParse(met.MetDate, out var d) ? d.ToString("dd/MM/yyyy") : met.MetDate;
            var origin = met.WasEgg || met.IsEgg ? "Éclos d'un œuf" : "Rencontré";
            var when = date.Length > 0 ? $" le {date}" : "";
            var level = met.MetLevel > 0 ? $", au Niveau {met.MetLevel}" : "";
            var place = met.MetLocationName.Length > 0 ? $", {met.MetLocationName}" : "";
            parts.Add($"{origin}{when}{level}{place}.");
        }
        if (mon.Characteristic is { Length: > 0 } c) parts.Add(c + ".");
        return string.Join(" ", parts);
    }

    private static int Stat(IReadOnlyList<int> values, int index) => index < values.Count ? values[index] : 0;

    private static SKColor Lighten(SKColor c) => new((byte)(c.Red + (255 - c.Red) * 0.55), (byte)(c.Green + (255 - c.Green) * 0.55), (byte)(c.Blue + (255 - c.Blue) * 0.55));

    private static void DrawHexagon(SKCanvas canvas, SKPaint paint, MonSummary mon)
    {
        const float Cx = 318.5f, Cy = 1354.5f, R = 120.5f;
        int[] order = [0, 1, 2, 5, 4, 3]; // PV, Attaque, Défense, Vitesse, Déf. Spé., Atq. Spé. clockwise from the top
        SKPoint At(int i, float scale) => new(Cx + R * scale * MathF.Cos((-90f + i * 60f) * MathF.PI / 180f), Cy + R * scale * MathF.Sin((-90f + i * 60f) * MathF.PI / 180f));
        using var outline = new SKPath();
        for (var i = 0; i < 6; i++) { if (i == 0) outline.MoveTo(At(i, 1f)); else outline.LineTo(At(i, 1f)); }
        outline.Close();
        paint.Style = SKPaintStyle.Fill;
        paint.Color = SKColors.White.WithAlpha(150);
        canvas.DrawPath(outline, paint);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 3f;
        paint.Color = SKColor.Parse("#7FB4C4");
        canvas.DrawPath(outline, paint);
        for (var i = 0; i < 3; i++) canvas.DrawLine(At(i, 1f), At(i + 3, 1f), paint);
        using var shape = new SKPath();
        for (var i = 0; i < 6; i++)
        {
            var stat = Stat(mon.Stats, order[i]);
            var cap = order[i] == 0 ? 400f : 300f;
            var p = At(i, Math.Clamp(stat / cap, 0.08f, 1f));
            if (i == 0) shape.MoveTo(p); else shape.LineTo(p);
        }
        shape.Close();
        paint.Style = SKPaintStyle.Fill;
        paint.Color = SKColor.Parse("#4A8FE0").WithAlpha(215);
        canvas.DrawPath(shape, paint);
    }

    private static void DrawMark(SKCanvas canvas, SKPaint paint, int shape, float cx, float cy, SKColor color)
    {
        paint.Style = SKPaintStyle.Fill;
        paint.Color = color;
        switch (shape)
        {
            case 0: canvas.DrawCircle(cx, cy, 15f, paint); break;
            case 1:
            {
                using var p = new SKPath();
                p.MoveTo(cx, cy - 17f); p.LineTo(cx + 17f, cy + 14f); p.LineTo(cx - 17f, cy + 14f); p.Close();
                canvas.DrawPath(p, paint);
                break;
            }
            case 2: canvas.DrawRect(new SKRect(cx - 14f, cy - 14f, cx + 14f, cy + 14f), paint); break;
            case 3:
            {
                using var p = new SKPath();
                p.MoveTo(cx, cy + 15f);
                p.CubicTo(cx - 26f, cy - 2f, cx - 14f, cy - 22f, cx, cy - 8f);
                p.CubicTo(cx + 14f, cy - 22f, cx + 26f, cy - 2f, cx, cy + 15f);
                canvas.DrawPath(p, paint);
                break;
            }
            case 4: DrawStar(canvas, paint, cx, cy, 17f, 1f, color); break;
            default:
            {
                using var p = new SKPath();
                p.MoveTo(cx, cy - 17f); p.LineTo(cx + 13f, cy); p.LineTo(cx, cy + 17f); p.LineTo(cx - 13f, cy); p.Close();
                canvas.DrawPath(p, paint);
                break;
            }
        }
    }

    private static void DrawStar(SKCanvas canvas, SKPaint paint, float cx, float cy, float radius, float fill, SKColor? full = null)
    {
        using var path = new SKPath();
        for (var i = 0; i < 10; i++)
        {
            var r = i % 2 == 0 ? radius : radius * 0.45f;
            var angle = (-90f + i * 36f) * MathF.PI / 180f;
            var p = new SKPoint(cx + r * MathF.Cos(angle), cy + r * MathF.Sin(angle));
            if (i == 0) path.MoveTo(p); else path.LineTo(p);
        }
        path.Close();
        paint.Style = SKPaintStyle.Fill;
        paint.Color = SKColor.Parse("#C9D8DE");
        canvas.DrawPath(path, paint);
        if (fill <= 0f) return;
        canvas.Save();
        canvas.ClipRect(new SKRect(cx - radius, cy - radius, cx - radius + radius * 2f * fill, cy + radius));
        paint.Color = full ?? SKColor.Parse("#F7C531");
        canvas.DrawPath(path, paint);
        canvas.Restore();
    }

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

    // ── Touch: vertical scroll with a fling, swipe sideways to the next Pokémon, taps on the parts that open something.
    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        if (_animating) return;
        var dp = Width > 0 ? (float)(CanvasSize.Width / Width) : 1f;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _down = true;
                _moved = _horizontal = _vertical = false;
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
                    if (Math.Abs(dx) > Math.Abs(dy)) _horizontal = true; else _vertical = true;
                }
                if (_horizontal)
                {
                    var raw = (e.Location.X - _press.X) / K;
                    var blocked = (raw > 0 && _index == 0) || (raw < 0 && _index >= _entries.Count - 1);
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
                    var side = _offset < -240f && _index < _entries.Count - 1 ? 1 : _offset > 240f && _index > 0 ? -1 : 0;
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
                    var y = screenY + _scroll;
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
                if (side != 0)
                {
                    _index += side;
                    _scroll = 0f;
                    Ensure(_index);
                }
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
        var recent = _samples.Where(x => now - x.T < 120).ToList();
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
        if (_down) return;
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
