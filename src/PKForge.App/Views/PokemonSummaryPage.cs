using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>The Pokémon summary screen of the design (Figma "Pokemon Summery"): opens when a Pokémon is tapped in the boxes or on the home screen. Swipe to the next or previous Pokémon of the boxes.</summary>
public sealed class PokemonSummaryPage : ContentPage
{
    public PokemonSummaryPage(IReadOnlyList<BankEntry> entries, int index, Func<BankEntry, Task<MonSummary?>> load, ISpriteService sprites, Action<SummarySearch> search)
    {
        NavigationPage.SetHasNavigationBar(this, false);
        BackgroundColor = Color.FromArgb("#CFEAF3");
        Content = new PokemonSummaryView(entries, index, load, sprites)
        {
            Close = () => _ = Navigation.PopAsync(),
            Search = request => { _ = Navigation.PopAsync(); search(request); },
            Prompt = question => DisplayPromptAsync("Catégorie", question, "OK", "Annuler", "Nom", 24),
        };
    }
}

/// <summary>Skia drawing of the summary, in the design units of the 1080-wide Figma frame (5011 high).</summary>
public sealed class PokemonSummaryView : SKCanvasView
{
    private const float DesignW = 1080f, DesignH = 5011f;
    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    private static readonly SKColor Teal = SKColor.Parse("#63C1D9");
    private static readonly SKColor Ink = SKColor.Parse("#000300");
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
        "excited", "ferocious", "fishing", "flustered", "gourmand", "humble", "intellectual", "intense", "itemfinder", "jittery", "joyful", "jumbo", "kindly",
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

    private static readonly HashSet<int> MegaSpecies =
    [
        3, 6, 9, 15, 18, 36, 65, 71, 80, 94, 115, 121, 127, 130, 142, 149, 150, 154, 160, 181, 208, 212, 214, 227, 229, 248, 254, 257, 260, 282, 302, 303, 306, 308, 310,
        319, 323, 334, 354, 359, 362, 373, 376, 380, 381, 428, 445, 448, 460, 475, 478, 500, 530, 531, 545, 560, 604, 609, 652, 655, 658, 668, 670, 687, 689, 691, 701, 718, 719, 780, 870,
    ];

    private static readonly HashSet<int> GmaxSpecies =
        [3, 6, 9, 12, 25, 52, 68, 94, 99, 131, 133, 143, 569, 809, 812, 815, 818, 823, 826, 834, 839, 841, 842, 844, 849, 851, 858, 861, 869, 879, 884, 892];

    private static readonly string[] StatLabels = ["PV", "Attaque", "Défense", "Atq. Spé", "Déf. Spé.", "Vitesse"];

    private sealed class Card
    {
        public MonSummary? Mon;
        public SKImage? Art;
        public SKImage? Item;
        public bool Asked;
        public BankEntry? Entry;
    }

    private readonly IReadOnlyList<BankEntry> _entries;
    private readonly Func<BankEntry, Task<MonSummary?>> _load;
    private readonly ISpriteService _sprites;
    private readonly Dictionary<int, Card> _cards = [];
    private readonly Dictionary<SKBitmap, SKImage> _frames = [];
    private readonly Dictionary<SKBitmap, SKImage> _icons = [];
    private SKImage? _frozen;
    private int _transformed;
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
    private SKRect _anchor;
    private Sheet? _panel;
    private float _panelT;
    private int _panelDir;
    private IDispatcherTimer? _panelTimer;
    private int _menuSlot = -1;
    private bool _menuPalette;
    private BankEntry? _menuEntry;
    private readonly SummaryNotes _notes = SummaryNotes.Shared;

    private sealed record Sheet(string Kind, string Title, int Type, string Category, string Power, string Accuracy, string PP, string Text, int Id);

    private static readonly string[] PaletteColors =
        ["#E4453B", "#F58A2E", "#F7C531", "#7BC043", "#2FB67C", "#37B6D6", "#3F7FE0", "#7D5BD6", "#D65BB4", "#8B6B4A", "#7C8A94", "#2B2B33"];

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

    /// <summary>Asks the shell to show the Pokémon that have a move, a talent or a category in the boxes.</summary>
    public Action<SummarySearch>? Search { get; set; }

    /// <summary>Asks the user for a name (the page shows the prompt).</summary>
    public Func<string, Task<string?>>? Prompt { get; set; }

    private Card? CurrentCard => _cards.TryGetValue(_index, out var c) ? c : null;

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
            if (!_cards.TryGetValue(i, out var card)) _cards[i] = card = new Card { Entry = _entries[i] };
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
        _fixed.Clear();
        _spriteMoving = false;
        var frozen = _panel is not null && _frozen is not null && _frozen.Width == e.Info.Width && _frozen.Height == e.Info.Height;
        if (_panel is null) { _frozen?.Dispose(); _frozen = null; }
        // While the panel slides up the page behind it is a picture, so the animation stays smooth.
        if (frozen) canvas.DrawImage(_frozen, 0f, 0f);
        else _hits.Clear();
        canvas.Save();
        canvas.Scale(k);
        canvas.Save();
        canvas.Translate(_offset, -_scroll);
        if (!frozen && _cards.TryGetValue(_index, out var current)) DrawPage(canvas, current, true);
        canvas.Restore();
        if (!frozen && _offset != 0f)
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
        if (_panel is not null && !frozen) _frozen = e.Surface.Snapshot();

        canvas.Save();
        canvas.Scale(k);
        DrawOverlays(canvas);
        canvas.Restore();
    }

    private static void Line(SKCanvas canvas, string text, float x, float cy, float size, SKColor color, SKTextAlign align = SKTextAlign.Left, float maxWidth = 0f)
    {
        using var font = new SKFont(RotomFont.Face, size) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
        if (maxWidth > 0f)
            while (font.MeasureText(text) > maxWidth && font.Size > 14f) font.Size -= 1f;
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawText(text, x, cy + font.Size * 0.34f, align, font, paint);
    }

    private void Pop(string text, SKRect anchor)
    {
        _popup = text;
        _anchor = anchor;
        InvalidateSurface();
    }

    private void DrawOverlays(SKCanvas canvas)
    {
        if (_panel is { } sheet) { DrawSheet(canvas, sheet); return; }
        if (_menuSlot >= 0) { DrawMenu(canvas); return; }
        if (_popup is not null) { DrawPopup(canvas); return; }
        var exit = new SKRect(470f, ViewH - 157f - 30f, 610f, ViewH - 30f);
        if (Img("rotomphone/shell/menu_close_button.png") is { } close) canvas.DrawImage(close, exit, Smooth);
        _fixed.Add((exit, () => Close?.Invoke()));
    }

    // The black bubble sits next to the thing that was tapped.
    private void DrawPopup(SKCanvas canvas)
    {
        using var shade = new SKPaint { Color = SKColors.Black.WithAlpha(215), IsAntialias = true };
        using var font = new SKFont(RotomFont.Face, 34f) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
        var lines = Wrap(_popup ?? "", font, 640f).Take(7).ToList();
        if (lines.Count == 0) { _popup = null; return; }
        var width = Math.Min(720f, Math.Max(260f, lines.Max(l => font.MeasureText(l)) + 70f));
        var height = 52f + lines.Count * 44f;
        var anchor = new SKRect(_anchor.Left, _anchor.Top - _scroll, _anchor.Right, _anchor.Bottom - _scroll);
        var above = anchor.Top - height - 26f >= 30f;
        var top = Math.Clamp(above ? anchor.Top - height - 22f : anchor.Bottom + 22f, 20f, Math.Max(20f, ViewH - height - 20f));
        var left = Math.Clamp(anchor.MidX - width / 2f, 24f, DesignW - width - 24f);
        var box = new SKRect(left, top, left + width, top + height);
        canvas.DrawRoundRect(box, 26f, 26f, shade);
        using var arrow = new SKPath();
        var ax = Math.Clamp(anchor.MidX, box.Left + 40f, box.Right - 40f);
        if (above) { arrow.MoveTo(ax - 18f, box.Bottom - 1f); arrow.LineTo(ax + 18f, box.Bottom - 1f); arrow.LineTo(ax, box.Bottom + 18f); }
        else { arrow.MoveTo(ax - 18f, box.Top + 1f); arrow.LineTo(ax + 18f, box.Top + 1f); arrow.LineTo(ax, box.Top - 18f); }
        arrow.Close();
        canvas.DrawPath(arrow, shade);
        for (var i = 0; i < lines.Count; i++) Line(canvas, lines[i], box.Left + 35f, box.Top + 48f + i * 44f, 34f, SKColors.White);
        _fixed.Add((new SKRect(0f, 0f, DesignW, ViewH), () => { _popup = null; InvalidateSurface(); }));
    }

    private void OpenPanel(Sheet sheet)
    {
        _popup = null;
        _panel = sheet;
        _panelDir = 1;
        _frozen?.Dispose();
        _frozen = null;
        StartPanelTimer();
        _ = TranslatePanelAsync(sheet);
    }

    // The descriptions come in French as soon as the table is there (the English text shows until then).
    private async Task TranslatePanelAsync(Sheet sheet)
    {
        try
        {
            var french = sheet.Kind == "move" ? await FrenchTexts.MoveAsync(sheet.Id) : await FrenchTexts.AbilityAsync(sheet.Id);
            if (french is { Length: > 0 } && _panel == sheet)
            {
                _panel = sheet with { Text = french };
                MainThread.BeginInvokeOnMainThread(InvalidateSurface);
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("summary", $"Translating a description failed: {error.Message}");
        }
    }

    private async Task ShowItemAsync(string name, string englishName, string english, SKRect anchor)
    {
        Pop($"{name} : {english}", anchor);
        try
        {
            var french = await FrenchTexts.ItemAsync(englishName);
            if (french is { Length: > 0 } && _popup is not null && _popup.StartsWith(name, StringComparison.Ordinal))
                MainThread.BeginInvokeOnMainThread(() => Pop($"{name} : {french}", anchor));
        }
        catch (Exception error)
        {
            AppLog.Warn("summary", $"Translating an item failed: {error.Message}");
        }
    }

    private void ClosePanel()
    {
        _panelDir = -1;
        StartPanelTimer();
    }

    private void StartPanelTimer()
    {
        _panelTimer ??= Dispatcher.CreateTimer();
        _panelTimer.Interval = TimeSpan.FromMilliseconds(16);
        _panelTimer.Tick -= OnPanelTick;
        _panelTimer.Tick += OnPanelTick;
        if (!_panelTimer.IsRunning) _panelTimer.Start();
    }

    private void OnPanelTick(object? sender, EventArgs e)
    {
        _panelT = Math.Clamp(_panelT + _panelDir * 0.08f, 0f, 1f);
        if ((_panelDir > 0 && _panelT >= 1f) || (_panelDir < 0 && _panelT <= 0f))
        {
            _panelTimer?.Stop();
            if (_panelDir < 0) _panel = null;
        }
        InvalidateSurface();
    }

    // The panel that slides up from the bottom to describe a move or a talent.
    private void DrawSheet(SKCanvas canvas, Sheet sheet)
    {
        const float S = 1080f / 1088f;
        var eased = 1f - MathF.Pow(1f - _panelT, 3f);
        var isMove = sheet.Kind == "move";
        var height = isMove ? 1080f : 640f;
        var top = ViewH - height * eased;
        using var dim = new SKPaint { Color = SKColors.Black.WithAlpha((byte)(130 * eased)) };
        canvas.DrawRect(new SKRect(0f, 0f, DesignW, ViewH), dim);
        _fixed.Add((new SKRect(0f, 0f, DesignW, ViewH), ClosePanel));
        _fixed.Add((new SKRect(0f, top, DesignW, ViewH), () => { }));
        float X(float v) => v * S;
        float Y(float v) => top + v * S;
        var panel = Img($"{Sum}attack_description.png");
        if (panel is not null)
        {
            if (isMove) canvas.DrawImage(panel, new SKRect(0f, top, DesignW, top + 1080f), Smooth);
            else
            {
                using var white = new SKPaint { Color = SKColors.White };
                canvas.DrawRect(new SKRect(0f, top, DesignW, ViewH + 2f), white);
                canvas.DrawImage(panel, new SKRect(0f, 0f, 1088f, 150f), new SKRect(0f, top, DesignW, top + 150f * S), Smooth);
            }
        }
        Line(canvas, sheet.Title, 48f, Y(78f), 56f, SKColors.White, SKTextAlign.Left, 820f);
        _fixed.Add((new SKRect(X(975f), Y(40f), X(1052f), Y(118f)), ClosePanel));
        using var descFont = new SKFont(RotomFont.Face, 34f) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = true };
        if (isMove)
        {
            if (Img($"rotomphone/pokedex/type_pill_{TypeFiles[Math.Clamp(sheet.Type, 0, 17)]}.png") is { } pill)
                canvas.DrawImage(pill, new SKRect(X(440f) - 117f, Y(258f) - 23.5f, X(440f) + 117f, Y(258f) + 23.5f), Smooth);
            Line(canvas, sheet.Category, X(945f), Y(258f), 36f, Teal, SKTextAlign.Center, 190f);
            var lines = Wrap(sheet.Text, descFont, 930f).Take(5).ToList();
            for (var i = 0; i < lines.Count; i++) Line(canvas, lines[i], X(80f), Y(354f + i * 40f), 34f, Ink);
            Line(canvas, sheet.Power, X(322f), Y(609f), 36f, Ink, SKTextAlign.Center, 75f);
            Line(canvas, sheet.Accuracy, X(662f), Y(609f), 36f, Ink, SKTextAlign.Center, 80f);
            Line(canvas, sheet.PP, X(978f), Y(609f), 36f, Ink, SKTextAlign.Center, 110f);
            var button = new SKRect(X(44f), Y(731f), X(1044f), Y(851f));
            _fixed.Add((button, () => Search?.Invoke(new SummarySearch("move", sheet.Id, ""))));
        }
        else
        {
            var box = new SKRect(44f, top + 190f, 1036f, top + 420f);
            using var fill = new SKPaint { Color = SKColor.Parse("#EDEFEA"), IsAntialias = true };
            canvas.DrawRoundRect(box, 8f, 8f, fill);
            var lines = Wrap(sheet.Text, descFont, 930f).Take(5).ToList();
            for (var i = 0; i < lines.Count; i++) Line(canvas, lines[i], 80f, box.Top + 36f + i * 42f, 34f, Ink);
            var button = new SKRect(44f, top + 470f, 1036f, top + 590f);
            using var ring = new SKPaint { Color = Teal, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5f };
            canvas.DrawRoundRect(button, 60f, 60f, ring);
            Line(canvas, "Chercher un Pokémon", button.MidX, button.MidY, 46f, Teal, SKTextAlign.Center, 800f);
            _fixed.Add((button, () => Search?.Invoke(new SummarySearch("ability", sheet.Id, ""))));
        }
    }

    private void OpenMenu(BankEntry? entry, int slot)
    {
        if (entry is null) return;
        _popup = null;
        _menuEntry = entry;
        _menuSlot = slot;
        _menuPalette = false;
        InvalidateSurface();
    }

    private void CloseMenu()
    {
        _menuSlot = -1;
        _menuPalette = false;
        InvalidateSurface();
    }

    private async Task CreateCategoryAsync(string color)
    {
        var entry = _menuEntry;
        var slot = _menuSlot;
        if (entry is null || slot < 0 || Prompt is null) return;
        try
        {
            var name = await Prompt("Nom de la catégorie (une même couleur peut servir à plusieurs catégories)");
            if (string.IsNullOrWhiteSpace(name)) return;
            var category = _notes.AddCategory(name.Trim(), color);
            _notes.SetTag(entry.Id, slot, category.Id);
            CloseMenu();
        }
        catch (Exception error)
        {
            AppLog.Warn("summary", $"Creating a category failed: {error.Message}");
        }
    }

    // The colour menu: pick a category for one of the five colour slots, make a new one (colour + name), or find its Pokémon.
    private void DrawMenu(SKCanvas canvas)
    {
        const float S = 1080f / 1088f;
        var entry = _menuEntry;
        if (entry is null) { _menuSlot = -1; return; }
        var slot = _menuSlot;
        var categories = _notes.Categories.Take(7).ToList();
        var bodyHeight = _menuPalette ? 728f : (categories.Count + 2) * 104f + 40f;
        var height = 150f * S + bodyHeight;
        var top = ViewH - height;
        using var dim = new SKPaint { Color = SKColors.Black.WithAlpha(130) };
        canvas.DrawRect(new SKRect(0f, 0f, DesignW, ViewH), dim);
        _fixed.Add((new SKRect(0f, 0f, DesignW, ViewH), CloseMenu));
        _fixed.Add((new SKRect(0f, top, DesignW, ViewH), () => { }));
        using var white = new SKPaint { Color = SKColors.White };
        canvas.DrawRect(new SKRect(0f, top, DesignW, ViewH + 2f), white);
        if (Img($"{Sum}attack_description.png") is { } panel)
            canvas.DrawImage(panel, new SKRect(0f, 0f, 1088f, 150f), new SKRect(0f, top, DesignW, top + 150f * S), Smooth);
        Line(canvas, _menuPalette ? "Choisir une couleur" : "Catégories", 48f, top + 78f * S, 56f, SKColors.White);
        _fixed.Add((new SKRect(S * 975f, top + S * 40f, S * 1052f, top + S * 118f), CloseMenu));
        var y0 = top + 150f * S + 20f;
        using var paint = new SKPaint { IsAntialias = true };
        if (_menuPalette)
        {
            for (var i = 0; i < PaletteColors.Length; i++)
            {
                var swatch = new SKRect(104f + i % 4 * 224f, y0 + i / 4 * 224f, 304f + i % 4 * 224f, y0 + i / 4 * 224f + 200f);
                paint.Style = SKPaintStyle.Fill;
                paint.Color = SKColor.Parse(PaletteColors[i]);
                canvas.DrawRoundRect(swatch, 30f, 30f, paint);
                var color = PaletteColors[i];
                _fixed.Add((swatch, () => _ = CreateCategoryAsync(color)));
            }
            return;
        }
        var current = _notes.TagsOf(entry.Id)[Math.Clamp(slot, 0, SummaryNotes.Slots - 1)];
        var row = 0;
        var none = new SKRect(44f, y0 + row * 104f, 1036f, y0 + row * 104f + 96f);
        Line(canvas, "Aucune couleur", 140f, none.MidY, 38f, Ink);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = 4f;
        paint.Color = SKColor.Parse("#B6DEE9");
        canvas.DrawCircle(80f, none.MidY, 30f, paint);
        _fixed.Add((none, () => { _notes.SetTag(entry.Id, slot, ""); CloseMenu(); }));
        foreach (var category in categories)
        {
            row++;
            var rect = new SKRect(44f, y0 + row * 104f, 1036f, y0 + row * 104f + 96f);
            paint.Style = SKPaintStyle.Fill;
            paint.Color = SKColor.Parse(category.Color);
            canvas.DrawCircle(80f, rect.MidY, 30f, paint);
            if (category.Id == current)
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = 5f;
                paint.Color = Teal;
                canvas.DrawCircle(80f, rect.MidY, 38f, paint);
            }
            Line(canvas, category.Name, 140f, rect.MidY, 38f, Ink, SKTextAlign.Left, 560f);
            var find = new SKRect(790f, rect.MidY - 32f, 1036f, rect.MidY + 32f);
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = 4f;
            paint.Color = Teal;
            canvas.DrawRoundRect(find, 32f, 32f, paint);
            Line(canvas, "Chercher", find.MidX, find.MidY, 32f, Teal, SKTextAlign.Center, 220f);
            var id = category.Id;
            _fixed.Add((new SKRect(44f, rect.Top, 780f, rect.Bottom), () => { _notes.SetTag(entry.Id, slot, id); CloseMenu(); }));
            _fixed.Add((find, () => Search?.Invoke(new SummarySearch("category", 0, id))));
        }
        row++;
        var add = new SKRect(44f, y0 + row * 104f, 1036f, y0 + row * 104f + 96f);
        Line(canvas, "+ Nouvelle catégorie", 540f, add.MidY, 40f, Teal, SKTextAlign.Center);
        _fixed.Add((add, () => { _menuPalette = true; InvalidateSurface(); }));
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

        var type1 = mon.Types.Count > 0 ? mon.Types[0] : 0;
        var type2 = mon.Types.Count > 1 ? mon.Types[1] : type1;

        // ── Top: the model on the background of its first type, with the header on it.
        var tint = SKColor.Parse(TypeColors[Math.Clamp(type1, 0, 17)]);
        // Behind everything, the whole page height in the type's tint, so the gaps beside the white background show it.
        using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, DesignH), [tint.WithAlpha(255), Lighten(tint)], SKShaderTileMode.Clamp))
        {
            paint.Shader = shader;
            canvas.DrawRect(new SKRect(0, 0, DesignW, DesignH), paint);
            paint.Shader = null;
        }
        Draw($"{Sum}bg_{TypeFiles[Math.Clamp(type1, 0, 17)]}.png", new SKRect(0f, 0f, 1080f, 807f));
        // The page's own background goes over the type background (it has two bumps at its top that must show).
        Draw($"{Sum}page_background.png", new SKRect(6f, 719f, 1074f, 5011f));
        DrawModel(canvas, card, mon, live);
        var ball = Balls[Math.Clamp(mon.Ball, 0, Balls.Length - 1)];
        Draw($"rotomphone/balls/ball_{ball}.png", new SKRect(32f, 67f, 97f, 132f));
        var name = mon.DisplayName;
        Text(name, 108f, 72f, 40f, SKColors.White, SKTextAlign.Left, 290f);
        font.Size = 40f;
        var nameEnd = 108f + Math.Min(290f, font.MeasureText(name));
        if (mon.Gender is 0 or 1) Draw(mon.Gender == 0 ? "rotomphone/shell/icon_gender_male.png" : "rotomphone/shell/icon_gender_female.png", new SKRect(nameEnd + 16f, 78f, nameEnd + 62f, 124f));
        Text($"N. {mon.Level}", 505f, 80f, 40f, SKColors.White, SKTextAlign.Left, 120f);
        Draw($"{Sum}lang_{LangFile(mon.Met?.Language ?? 0)}.png", new SKRect(675f, 73f, 795f, 123f));
        var stamp = StampOf(mon.Met?.Version ?? 0, mon.Met?.VersionName ?? "");
        var visited = Journey(mon);
        // Top: the last stop of its journey.
        if (visited.Count > 0) Draw(visited[^1].Stamp, new SKRect(800f, 62f, 880f, 142f));
        Draw($"{Sum}star_off.png", new SKRect(930f, 52f, 1019f, 137f));

        var cosmetics = mon.Cosmetics;
        var megaKind = MegaSpecies.Contains(mon.Species);
        var gmaxKind = GmaxSpecies.Contains(mon.Species);
        if (!megaKind && !gmaxKind) Draw($"{Sum}gimmick_none.png", new SKRect(29f, 728f, 99f, 798f));
        if (megaKind)
        {
            var ready = CanMega(mon);
            var on = _transformed == 1 && card == CurrentCard;
            var rect = new SKRect(29f, 728f, 99f, 798f);
            Draw($"{Sum}form_mega_{(on ? "on" : "off")}.png", rect, ready ? 1f : 0.35f);
            if (ready) Hit(rect, () =>
            {
                _transformed = _transformed == 1 ? 0 : 1;
                if (_transformed == 1 && card.Entry is { } megaEntry) _notes.AddForm(megaEntry.Id, MegaForm(mon) == 2 ? "megay" : "megax");
                InvalidateSurface();
            });
        }
        if (gmaxKind)
        {
            var ready = cosmetics is { CanGigantamax: true };
            var on = _transformed == 2 && card == CurrentCard;
            var rect = new SKRect(120f, 728f, 190f, 798f);
            Draw($"{Sum}form_gmax_{(on ? "on" : "off")}.png", rect, ready ? 1f : 0.35f);
            if (ready) Hit(rect, () =>
            {
                _transformed = _transformed == 2 ? 0 : 2;
                if (_transformed == 2 && card.Entry is { } gmaxEntry) _notes.AddForm(gmaxEntry.Id, "gmax");
                InvalidateSurface();
            });
        }
        // Right: the game it originates from.
        if (stamp is not null) Draw(stamp, new SKRect(965f, 718f, 1055f, 808f));

        // ── Number, name and types.
        Draw($"{Sum}shape_numname.png", new SKRect(13f, 839f, 584f, 957f));
        Text($"N° {mon.Species:0000}", 97f, 876f, 32f, Ink, SKTextAlign.Center, 150f);
        var species = mon.Species is >= 1 and <= 1025 ? DexCatalog.All[mon.Species - 1].NameFr : mon.SpeciesName;
        Text(species, 435f, 876f, 32f, Ink, SKTextAlign.Center, 270f);
        // The small icon of the Pokémon in the square between the number and the name.
        if (_sprites.GetSprite(mon.Look) is { } icon)
        {
            if (!_icons.TryGetValue(icon, out var iconImage))
            {
                if (_icons.Count > 60) _icons.Clear();
                _icons[icon] = iconImage = SKImage.FromBitmap(icon);
            }
            var side = Math.Min(86f / iconImage.Width, 86f / iconImage.Height);
            var iw = iconImage.Width * side;
            var ih = iconImage.Height * side;
            canvas.DrawImage(iconImage, new SKRect(231f - iw / 2f, 898f - ih / 2f, 231f + iw / 2f, 898f + ih / 2f), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
        }
        else _sprites.Warm(mon.Look, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
        var typeX = type1 == type2 ? new[] { 710f } : new[] { 591f, 829f };
        var typeList = type1 == type2 ? new[] { type1 } : new[] { type1, type2 };
        for (var i = 0; i < typeList.Length; i++)
            Draw($"rotomphone/pokedex/type_pill_{TypeFiles[Math.Clamp(typeList[i], 0, 17)]}.png", new SKRect(typeX[i], 866f, typeX[i] + 235f, 913f));

        // ── Pokérus, shiny and origin marks, then the marking shapes and the colour boxes.
        if (mon.Pokerus is { Supported: true } rus && rus.Status != PokerusStatus.Susceptible)
            Draw($"{Sum}pkrs_{(rus.Status == PokerusStatus.Infectious ? "infected" : "cured")}.png", new SKRect(63f, 1006f, 123f, 1066f));
        if (mon.IsShiny) Draw($"{Sum}shiny_stars.png", new SKRect(133f, 1006f, 193f, 1066f));
        if (OriginMark(mon.Met?.Version ?? 0, mon.Met?.VersionName ?? "") is { } originMark) Draw($"{Sum}region_{originMark}.png", new SKRect(203f, 1006f, 263f, 1066f));
        Draw($"{Sum}shape_markings.png", new SKRect(312f, 982f, 644f, 1078f));
        var marks = mon.Markings;
        string[] shapes = ["circle", "triangle", "square", "heart", "star", "diamond"];
        float[] markX = [48f, 94f, 143f, 191f, 239f, 285f];
        var fileMask = 0;
        for (var i = 0; i < 6; i++) if (i < marks.Count && marks[i].Value > 0) fileMask |= 1 << i;
        var entryId = card.Entry?.Id;
        var mask = entryId is { } markId ? _notes.MarksOf(markId, fileMask) : fileMask;
        for (var i = 0; i < 6; i++)
        {
            var cx = 312f + markX[i];
            if ((mask & (1 << i)) != 0) Draw($"{Sum}mark_{shapes[i]}_on.png", new SKRect(cx - 22f, 1008f, cx + 22f, 1052f));
            var bit = 1 << i;
            Hit(new SKRect(cx - 24f, 988f, cx + 24f, 1072f), () =>
            {
                if (entryId is { } id) _notes.SetMarks(id, mask ^ bit);
                InvalidateSurface();
            });
        }
        Draw($"{Sum}shape_colors.png", new SKRect(675f, 982f, 1050f, 1074f));
        var tags = entryId is { } tagId ? _notes.TagsOf(tagId) : Enumerable.Repeat("", SummaryNotes.Slots).ToArray();
        for (var i = 0; i < 5; i++)
        {
            var square = new SKRect(718f + i * 60f, 1003f, 767f + i * 60f, 1052f);
            if (_notes.Find(tags[i]) is { } category) Fill(square, SKColor.Parse(category.Color), 6f);
            var slot = i;
            Hit(new SKRect(square.Left - 5f, 984f, square.Right + 5f, 1072f), () => OpenMenu(card.Entry, slot));
        }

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
        Draw($"{Sum}shape_stats.png", new SKRect(29f, 1570f, 588f, 1917f));
        Text("Base", 161f, 1565f, 30f, Teal);
        Text("IV", 405f, 1565f, 30f, Teal, SKTextAlign.Center);
        Text("EV", 469f, 1565f, 30f, Teal, SKTextAlign.Center);
        Text("Stats", 511f, 1565f, 30f, Teal);
        for (var i = 0; i < 6; i++)
        {
            var top = 1606f + i * 51.3f;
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
        Draw($"{Sum}shape_attacks.png", new SKRect(659f, 1131f, 1066f, 1655f));
        for (var i = 0; i < 4; i++)
        {
            var top = 1192f + i * 112f;
            var rect = new SKRect(672f, top, 1055f, top + 96f);
            var move = i < mon.Moves.Count && mon.Moves[i].Id > 0 ? mon.Moves[i] : null;
            if (move is null)
            {
                continue;
            }
            Draw($"{Sum}movebutton_{TypeFiles[Math.Clamp(move.Type, 0, 17)]}.png", new SKRect(669f, top - 5f, 1058f, top + 102f));
            var moveName = move.Id < French.movelist.Length && French.movelist[move.Id].Length > 0 ? French.movelist[move.Id] : move.Name;
            Text(moveName, 870f, top + 12f, 32f, SKColor.Parse("#F2F9FA"), SKTextAlign.Center, 330f);
            Text($"PP {move.PP}/{move.MaxPP}", 956f, top + 54f, 30f, SKColor.Parse("#F2F9FA"), SKTextAlign.Center);
            var category = move.Category switch { MoveCategory.Physical => "Physique", MoveCategory.Special => "Spéciale", _ => "Statut" };
            var sheet = new Sheet("move", moveName, move.Type, category, move.Power > 0 ? move.Power.ToString() : "—",
                move.Accuracy > 0 ? move.Accuracy.ToString() : "—", move.MaxPP.ToString(), move.Effect.Length > 0 ? move.Effect : "Pas de description.", move.Id);
            Hit(rect, () => OpenPanel(sheet));
        }

        // ── Held item.
        var item = mon.HeldItem > 0 && mon.HeldItem < French.itemlist.Length ? French.itemlist[mon.HeldItem] : null;
        var itemRect = new SKRect(708f, 1731f, 1017f, 1831f);
        Draw($"{Sum}shape_item.png", itemRect);
        if (card.Item is { } itemIcon) canvas.DrawImage(itemIcon, new SKRect(834f, 1722f, 890f, 1778f), Smooth);
        Text(item ?? "Aucun objet", 862f, 1781f, 28f, Ink, SKTextAlign.Center, 270f);
        if (item is not null && mon.HeldItemEffect is { Length: > 0 } itemEffect) Hit(itemRect, () => _ = ShowItemAsync(item, mon.HeldItemName ?? "", itemEffect, itemRect));

        // ── Ability and nature (same shape).
        Text("Talent", 292f, 1946f, 34f, Teal, SKTextAlign.Center);
        Text("Nature", 788f, 1946f, 34f, Teal, SKTextAlign.Center);
        var ability = mon.Ability is { } a && a > 0 && a < French.abilitylist.Length ? French.abilitylist[a] : mon.AbilityName;
        Draw($"{Sum}shape_ability.png", new SKRect(62f, 1990f, 530f, 2077f));
        Text(ability ?? "—", 292f, 2013f, 34f, Ink, SKTextAlign.Center, 420f);
        var abilitySheet = new Sheet("ability", ability ?? "Talent", 0, "", "", "", "", mon.AbilityEffect is { Length: > 0 } ae ? ae : "Pas de description.", mon.Ability ?? 0);
        if (ability is not null) Hit(new SKRect(62f, 1990f, 522f, 2069f), () => OpenPanel(abilitySheet));
        var nature = mon.Nature is { } n && n >= 0 && n < French.natures.Length ? French.natures[n] : mon.NatureName;
        Draw($"{Sum}shape_ability.png", new SKRect(558f, 1990f, 1026f, 2077f));
        Text(nature ?? "—", 788f, 2013f, 34f, Ink, SKTextAlign.Center, 420f);

        // ── Happiness: five stars filling with the friendship value.
        Text("Bonheur", 531f, 2082f, 34f, Teal, SKTextAlign.Center);
        var filled = Math.Clamp(mon.Friendship / 255f, 0f, 1f) * 5f;
        Draw($"{Sum}shape_happiness.png", new SKRect(398f, 2120f, 675f, 2210f));
        for (var i = 0; i < 5; i++) DrawStar(canvas, paint, 448.5f + i * 41f, 2159.5f, 20f, Math.Clamp(filled - i, 0f, 1f));
        Hit(new SKRect(398f, 2120f, 667f, 2202f), () => Pop($"Bonheur : {mon.Friendship} / 255", new SKRect(398f, 2120f, 667f, 2202f)));

        // ── Trainer: D.O., name, ID and secret ID.
        Draw($"{Sum}shape_trainer.png", new SKRect(44f, 2227f, 1031f, 2306f));
        (string Label, string Value, float LabelX, float ValueX, float W)[] cells =
        [
            ("D.O.", mon.OriginalTrainer, 110f, 273.5f, 165f),
            ("N° ID", mon.TrainerId?.ToString("000000") ?? "—", 444f, 604.5f, 145f),
            ("N° SID", mon.SecretId?.ToString("000000") ?? "—", 765f, 934.5f, 165f),
        ];
        if (mon.TrainerId is { } trainerId) Hit(new SKRect(371f, 2227f, 692f, 2306f), () => Search?.Invoke(new SummarySearch("tid", trainerId, "")));
        if (mon.SecretId is { } secretId) Hit(new SKRect(692f, 2227f, 1031f, 2306f), () => Search?.Invoke(new SummarySearch("sid", secretId, "")));
        foreach (var c in cells)
        {
            Text(c.Label, c.LabelX, 2250f, 32f, Ink, SKTextAlign.Center, 100f);
            Text(c.Value, c.ValueX, 2250f, 34f, SKColors.White, SKTextAlign.Center, c.W);
        }

        // ── Height and weight, with the XXL / XXS logo when the Pokémon is much bigger or smaller than usual.
        var sizeValue = cosmetics is { SupportsScale: true } sc ? sc.Scale : cosmetics is { SupportsSize: true } sz ? sz.HeightScalar : -1;
        if (sizeValue >= 241) Draw($"{Sum}size_xxl.png", new SKRect(118f, 2360f, 249f, 2406f));
        else if (sizeValue is >= 0 and <= 14) Draw($"{Sum}size_xxs.png", new SKRect(118f, 2360f, 249f, 2406f));
        string heightText = "—", weightText = "—";
        if (sizeValue >= 0 && DexTable.Current is { } sizes && sizes.Height.TryGetValue(mon.Species, out var baseHeight) && sizes.Weight.TryGetValue(mon.Species, out var baseWeight))
        {
            var factor = 0.75f + sizeValue / 255f * 0.5f;
            heightText = $"{baseHeight * factor:0.0#} m".Replace('.', ',');
            weightText = $"{baseWeight * factor * factor:0.0#} kg".Replace('.', ',');
        }
        Fill(new SKRect(330f, 2366f, 361f, 2410f), Teal, 4f);
        Fill(new SKRect(618f, 2382f, 644f, 2405f), Teal, 8f);
        Fill(new SKRect(622f, 2368f, 640f, 2382f), Teal, 6f);
        Text(heightText, 398f, 2371f, 32f, Ink, SKTextAlign.Left, 130f);
        Text("/", 537f, 2371f, 32f, SKColor.Parse("#A9DCEB"), SKTextAlign.Center);
        Text(weightText, 681f, 2371f, 32f, Ink, SKTextAlign.Left, 150f);

        // ── Trainer memo, on the map of the game it comes from.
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
        Draw($"{Sum}shape_memo.png", new SKRect(41f, 2468f, 1040f, 3109f));
        if (mon.Met is { } eggMet && (eggMet.WasEgg || eggMet.IsEgg)) Draw($"{Sum}egg_badge.png", new SKRect(852f, 2841f, 1080f, 3003f));

        // ── Games visited: the game it came from, and Bank / Home.
        Draw($"{Sum}shape_section_bar_game_visited.png", new SKRect(40f, 3226f, 1041f, 3286f));
        for (var i = 0; i < visited.Count; i++)
        {
            var stampRect = new SKRect(45f + i * 121f, 3323f, 145f + i * 121f, 3423f);
            Draw(visited[i].Stamp, stampRect);
            var label = visited[i].Label;
            Hit(stampRect, () => Pop(label, stampRect));
        }
        if (visited.Count == 0) Text(mon.Met is { VersionName.Length: > 0 } mv ? mv.VersionName : "Origine inconnue", 540f, 3350f, 34f, SKColor.Parse("#7FB4C4"), SKTextAlign.Center);

        // ── Ribbons and marks, seven to a line.
        Draw($"{Sum}shape_section_bar_ruban.png", new SKRect(40f, 3758f, 1041f, 3818f));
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
            Hit(cell, () => Pop(label, cell));
        }

        // ── Gimmicks.
        Draw($"{Sum}shape_section_gimmicks.png", new SKRect(40f, 4257f, 1041f, 4317f));
        void GimmickPill(SKRect rect)
        {
            Fill(rect, SKColor.Parse("#F2F9FA"), 44f);
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = 3f;
            paint.Color = SKColor.Parse("#BFE3EE");
            canvas.DrawRoundRect(rect, 44f, 44f, paint);
            paint.Style = SKPaintStyle.Fill;
        }
        Text("Niveau Dynamax", 44f, 4349f, 32f, Teal, SKTextAlign.Left, 440f);
        GimmickPill(new SKRect(40f, 4387f, 500f, 4476f));
        if (cosmetics is { SupportsDynamax: true } dyna)
        {
            Text($"{dyna.DynamaxLevel}/10", 130f, 4410f, 34f, Ink, SKTextAlign.Center);
            for (var i = 0; i < 10; i++)
            {
                var pip = new SKRect(220f + i * 25f, 4403f, 241f + i * 25f, 4460f);
                if (i < dyna.DynamaxLevel)
                {
                    using var pipShader = SKShader.CreateLinearGradient(new SKPoint(0f, pip.Top), new SKPoint(0f, pip.Bottom), [SKColor.Parse("#E66F82"), SKColor.Parse("#5B2A6B")], SKShaderTileMode.Clamp);
                    paint.Shader = pipShader;
                    canvas.DrawRoundRect(pip, 9f, 9f, paint);
                    paint.Shader = null;
                }
                else
                {
                    paint.Style = SKPaintStyle.Stroke;
                    paint.StrokeWidth = 2f;
                    paint.Color = SKColor.Parse("#BFE3EE");
                    canvas.DrawRoundRect(pip, 9f, 9f, paint);
                    paint.Style = SKPaintStyle.Fill;
                }
            }
        }
        else Text("—", 270f, 4410f, 34f, Teal, SKTextAlign.Center);
        Text("Puissance Cachée", 562f, 4349f, 32f, Teal, SKTextAlign.Left, 440f);
        GimmickPill(new SKRect(558f, 4387f, 1018f, 4476f));
        if (mon.HiddenPowerType is { } hp && hp is >= 0 and < 18)
            Draw($"rotomphone/pokedex/type_pill_{TypeFiles[hp]}.png", new SKRect(670.5f, 4407.5f, 905.5f, 4454.5f));
        Text("Type Téracristal", 44f, 4515f, 32f, Teal, SKTextAlign.Left, 440f);
        GimmickPill(new SKRect(40f, 4553f, 500f, 4642f));
        if (mon.TeraType is { } tera && tera is >= 0 and < 18) Draw($"{Sum}tera_{TypeFiles[tera]}.png", new SKRect(240f, 4567.5f, 300f, 4627.5f));
        else Text("—", 270f, 4576f, 34f, Teal, SKTextAlign.Center);
    }

    // The model: the animated one when there is one (tap: its cry), else the HOME render.
    private void DrawModel(SKCanvas canvas, Card card, MonSummary mon, bool live)
    {
        SKImage? image = null;
        var animated = false;
        DrawBackForms(canvas, card, mon);
        var look = _transformed == 1 && card == CurrentCard ? mon.Look with { Form = MegaForm(mon) } : mon.Look;
        if (_sprites.TryGetShowdown(look, out var sprite))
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
        else _sprites.WarmShowdown(look, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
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
                    var cryLook = mon.Look;
                    _ = Task.Run(() => cries.PlayAsync(cryLook));
                }
            }));
    }

    // Behind the model, faint, the special forms this Pokémon has already taken (Mega on the right, a second Mega on the left, Gigamax in the middle), like Pokémon GO.
    private void DrawBackForms(SKCanvas canvas, Card card, MonSummary mon)
    {
        if (card.Entry is not { } entry) return;
        var known = _notes.FormsOf(entry.Id);
        if (known.Count == 0) return;
        var megas = known.Where(k => k.StartsWith("mega", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        var slots = new List<(int Form, float X)>();
        if (megas.Count == 1) slots.Add((megas[0] == "megay" ? 2 : 1, 800f));
        else if (megas.Count >= 2) { slots.Add((1, 810f)); slots.Add((2, 270f)); }
        canvas.Save();
        canvas.ClipRect(new SKRect(0f, 0f, DesignW, 722f));
        using var faint = new SKPaint { Color = SKColors.White.WithAlpha(105), IsAntialias = true };
        foreach (var (form, x) in slots)
        {
            var look = mon.Look with { Form = form };
            var bitmap = _sprites.GetHome(look);
            if (bitmap is null)
            {
                if (!_sprites.HomeUnavailable(look)) _sprites.WarmHome(look, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
                continue;
            }
            if (!_icons.TryGetValue(bitmap, out var image))
            {
                if (_icons.Count > 60) _icons.Clear();
                _icons[bitmap] = image = SKImage.FromBitmap(bitmap);
            }
            var scale = Math.Min(660f / image.Width, 660f / image.Height);
            var w = image.Width * scale;
            var h = image.Height * scale;
            canvas.DrawImage(image, new SKRect(x - w / 2f, 735f - h, x + w / 2f, 735f), Smooth, faint);
        }
        canvas.Restore();
    }

    private static int MegaForm(MonSummary mon) => mon.HeldItemName is { } stone && stone.EndsWith("ite Y", StringComparison.OrdinalIgnoreCase) ? 2 : 1;

    // A Mega Evolution is never saved in the file (the Pokémon goes back to its normal form), so the button lights up
    // when the Pokémon holds its own Mega Stone (the stone's name starts like the species and ends in "ite") or is stored in a Mega form.
    private static bool CanMega(MonSummary mon)
    {
        if (mon.FormName.Contains("Mega", StringComparison.OrdinalIgnoreCase)) return true;
        var stone = mon.HeldItemName;
        var species = mon.SpeciesName;
        if (stone is not { Length: > 5 } || species.Length < 5) return false;
        var stem = species[..5];
        if (!stone.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) return false;
        return stone.EndsWith("ite", StringComparison.OrdinalIgnoreCase) || stone.EndsWith("ite X", StringComparison.OrdinalIgnoreCase) || stone.EndsWith("ite Y", StringComparison.OrdinalIgnoreCase);
    }

    // The game a Pokémon comes from, as a generation (0 = unknown).
    private static int GameGen(int version, string name)
    {
        if (name.Contains("Z-A", StringComparison.OrdinalIgnoreCase)) return 9;
        return version switch
        {
            35 or 36 or 37 or 38 => 1,
            39 or 40 or 41 => 2,
            1 or 2 or 3 or 4 or 5 => 3,
            7 or 8 or 10 or 11 or 12 => 4,
            20 or 21 or 22 or 23 => 5,
            24 or 25 or 26 or 27 => 6,
            30 or 31 or 32 or 33 or 34 or 42 or 43 => 7,
            44 or 45 or 47 or 48 or 49 => 8,
            50 or 51 => 9,
            _ => 0,
        };
    }

    // Where the Pokémon has been: its game of origin, then the Bank and HOME when its file shows it went through them.
    private static List<(string Stamp, string Label)> Journey(MonSummary mon)
    {
        var list = new List<(string Stamp, string Label)>();
        var version = mon.Met?.Version ?? 0;
        var name = mon.Met?.VersionName ?? "";
        if (StampOf(version, name) is { } origin) list.Add((origin, $"Jeu d'origine : {name}"));
        var originGen = GameGen(version, name);
        var formatGen = mon.Format.FirstOrDefault(char.IsDigit) is var digit && digit != '\0' ? digit - '0' : 0;
        if (originGen is >= 1 and <= 6 && formatGen >= 7) list.Add(($"{Sum}stamp_bank.png", "Passé par Pokémon Bank"));
        if (originGen > 0 && formatGen >= 8 && originGen < formatGen) list.Add(($"{Sum}stamp_home.png", "Passé par Pokémon HOME"));
        return list;
    }

    // The map behind the memo: the region of the game the Pokémon comes from.
    private static string MapOf(MonSummary mon)
    {
        var version = mon.Met?.Version ?? 0;
        var name = mon.Met?.VersionName ?? "";
        var place = mon.Met?.MetLocationName ?? "";
        if (name.Contains("Z-A", StringComparison.OrdinalIgnoreCase)) return "kalos";
        switch (version)
        {
            case 35 or 36 or 37 or 38 or 4 or 5 or 42 or 43: return "kanto";
            case 39 or 40 or 41 or 7 or 8: return "johto";
            case 1 or 2 or 3 or 26 or 27: return "hoenn";
            case 10 or 11 or 12 or 48 or 49: return "sinnoh";
            case 20 or 21 or 22 or 23: return "unys";
            case 24 or 25: return "kalos";
            case 30 or 31 or 32 or 33: return "alola";
            case 44 or 45: return "galar";
            case 47: return "hisui";
            case 50 or 51:
                if (place.Contains("Kitakami", StringComparison.OrdinalIgnoreCase) || place.Contains("Septentria", StringComparison.OrdinalIgnoreCase)) return "septentria";
                if (place.Contains("Blueberry", StringComparison.OrdinalIgnoreCase) || place.Contains("Myrtille", StringComparison.OrdinalIgnoreCase)) return "myrtille";
                return "paldea";
            default: return "unknown";
        }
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
                if (!_down || _panel is not null || _menuSlot >= 0) break;
                var dx = (e.Location.X - _press.X) / dp;
                var dy = (e.Location.Y - _press.Y) / dp;
                var previous = _finger;
                _finger = e.Location;
                if (!_moved && (Math.Abs(dx) > 10f || Math.Abs(dy) > 10f))
                {
                    _moved = true;
                    if (Math.Abs(dx) > Math.Abs(dy)) { _horizontal = true; _popup = null; } else _vertical = true;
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
                    _transformed = 0;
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

/// <summary>What the user asked the summary to find in the boxes: Kind is "move", "ability" or "category".</summary>
public sealed record SummarySearch(string Kind, int Id, string Category);
