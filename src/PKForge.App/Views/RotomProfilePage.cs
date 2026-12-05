using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The Rotom Phone profile, built from the Figma frame "03 Profile" (1080 design units wide, scrolling).
/// From the top: the trainer card with the team of six, then one block per region with its games,
/// its Pokédex count and its badges. Everything is drawn on one canvas that scrolls by dragging.
/// </summary>
public sealed class RotomProfilePage : ContentPage
{
    private const float DesignW = 1080f;
    private const string TeamKey = "rotom_team_v1";
    private const int HoldMs = 600;


    private readonly IBankService _bank;
    private readonly ISpriteService _sprites;
    private readonly TrainerProfileStore _profiles;
    private readonly SaveLibrary _library;
    private readonly SKCanvasView _canvas;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    private ProfileData _data = new("Dresseur", "Dresseur", 0, 0, new Dictionary<string, int>(), 0, [], []);
    private IReadOnlyList<BankEntry> _all = [];
    private readonly Guid?[] _team = new Guid?[6];
    // The games drawn on the last frame (design units), so a tap on one opens its saves.
    private readonly List<(SKRect Rect, string Region, string Game)> _gameHits = [];
    private readonly List<(SKRect Rect, string Region, int Index, bool Owned)> _badgeHits = [];
    private (SKRect Rect, string Region, int Index, bool Owned)? _badge;
    private SKRect _exitRect;
    private int _cardSlot;

    // Scrolling
    private float _scale = 1f, _scrollY, _viewH;
    private bool _touching, _dragging;
    private SKPoint _pressPoint;
    private float _pressScroll, _lastY, _velocity;
    private long _lastMove;
    private int _pressSlot = -1;
    private bool _holdFired;
    private IDispatcherTimer? _flingTimer, _holdTimer;

    // Cached pictures: the team Pokémon at the current size.
    private readonly Dictionary<Guid, (SKBitmap Source, SKImage Image, int Size)> _teamImages = new();

    public RotomProfilePage(IBankService bank, ISpriteService sprites, TrainerProfileStore profiles, SaveLibrary library)
    {
        _library = library;
        _bank = bank;
        _sprites = sprites;
        _profiles = profiles;
        BackgroundColor = Color.FromArgb("#6DB3CD");
        SafeAreaEdges = SafeAreaEdges.None;
        NavigationPage.SetHasNavigationBar(this, false);

        _canvas = new SKCanvasView { EnableTouchEvents = true };
        _canvas.PaintSurface += OnPaint;
        _canvas.Touch += OnTouch;
        Content = _canvas;

        _ = RotomAssets.WarmAsync(ProfileCatalog.AssetNames().Concat(RotomAssets.TypeNames.Select(n => $"rotomphone/summary/summary_bg_{n}.png"))).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface));
        _ = RotomFont.WarmAsync().ContinueWith(_ => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface));
    }

    // ── Lifecycle and data ───────────────────────────────────────────────────

    protected override void OnAppearing()
    {
        base.OnAppearing();
        LoadTeam();
        Refresh();
    }

    protected override void OnDisappearing()
    {
        _flingTimer?.Stop();
        _holdTimer?.Stop();
        base.OnDisappearing();
    }

    /// <summary>Numbers that need no reading are shown at once; the origin-based counts follow from a background pass.</summary>
    private void Refresh()
    {
        _all = _bank.GetAll();
        var name = _profiles.Profiles.FirstOrDefault()?.DisplayName is { Length: > 0 } n ? n : "Dresseur";
        _data = ProfileStats.Quick(_all, name);
        _canvas.InvalidateSurface();

        var all = _all;
        _ = Task.Run(() => ProfileStats.Deep(_bank, all, name, _library)).ContinueWith(t =>
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (t.Status != TaskStatus.RanToCompletion) return;
                _data = t.Result;
                _canvas.InvalidateSurface();
            }));
    }

    private void LoadTeam()
    {
        Array.Clear(_team);
        try
        {
            var parts = Preferences.Default.Get(TeamKey, "").Split(',');
            for (var i = 0; i < _team.Length && i < parts.Length; i++)
                if (Guid.TryParse(parts[i], out var id)) _team[i] = id;
        }
        catch (Exception) { /* no saved team */ }
    }

    private void SaveTeam()
    {
        try { Preferences.Default.Set(TeamKey, string.Join(',', _team.Select(id => id?.ToString("N") ?? "-"))); }
        catch (Exception) { /* the team just is not remembered */ }
    }

    private BankEntry? TeamEntry(int slot) =>
        _team[slot] is { } id ? _all.FirstOrDefault(e => e.Id == id) : null;

    private async Task PickForSlotAsync(int slot)
    {
        var picker = new TeamPickPage(_bank, _sprites, entry =>
        {
            // A Pokémon sits in one slot only: choosing it again moves it here.
            for (var i = 0; i < _team.Length; i++)
                if (_team[i] == entry.Id) _team[i] = null;
            _team[slot] = entry.Id;
            SaveTeam();
        });
        await Navigation.PushAsync(picker);
    }

    // ── Painting ─────────────────────────────────────────────────────────────

    private static SKFont Font(float size, bool bold = true) =>
        new(RotomFont.Face, size) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = bold };

    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.None);

    // The pictures are sent four times bigger than they are drawn, so they are shrunk with mip-maps to stay clean.
    private static readonly SKSamplingOptions Shrink = new(SKFilterMode.Linear, SKMipmapMode.Linear);

    private static readonly SKColorFilter Grey = SKColorFilter.CreateColorMatrix(
    [
        0.33f, 0.59f, 0.11f, 0f, 0f,
        0.33f, 0.59f, 0.11f, 0f, 0f,
        0.33f, 0.59f, 0.11f, 0f, 0f,
        0f, 0f, 0f, 1f, 0f,
    ]);

    private static readonly SKColor Ink2 = SKColor.Parse("#22313B");

    // Where the Figma frame puts each socle (the light-blue block of a region) and its badge rows (x, y from the socle top, width, height).
    private static readonly (string Id, float Top, string[] Regions)[] Socles =
    [
        ("kanto", 1767f, ["kanto"]), ("johto", 2127f, ["johto"]), ("hoenn", 2487f, ["hoenn"]), ("sinnoh", 2847f, ["sinnoh", "hisui"]),
        ("unys", 3315f, ["unys"]), ("kalos", 3675f, ["kalos"]), ("alola", 4035f, ["alola"]), ("galar", 4395f, ["galar"]),
        ("paldea", 4819f, ["paldea"]), ("go", 5327f, []),
    ];

    private static readonly Dictionary<string, (float X, float Y, float W, float H)[]> BadgeRows = new()
    {
        ["kanto"] = [(155f, 227f, 773f, 80f)],
        ["johto"] = [(155f, 231f, 773f, 73f)],
        ["hoenn"] = [(158f, 237f, 767f, 60f)],
        ["sinnoh"] = [(158f, 345f, 767f, 61f)],
        ["unys"] = [(141f, 232f, 800f, 71f)],
        ["kalos"] = [(173f, 235f, 736f, 64f)],
        ["alola"] = [(145f, 218f, 792f, 102f)],
        ["galar"] = [(155f, 248f, 773f, 109f)],
        ["paldea"] = [(173f, 226f, 736f, 64f), (333f, 308f, 448f, 64f), (333f, 390f, 448f, 64f)],
    };

    private const float ContentH = 5760f;

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        float w = e.Info.Width, h = e.Info.Height;
        if (w <= 0 || h <= 0) return;
        _scale = w / DesignW;
        _viewH = h;
        _scrollY = Math.Clamp(_scrollY, 0f, MaxScroll());

        c.Clear(SKColor.Parse("#6DB3CD"));
        _gameHits.Clear();
        _badgeHits.Clear();

        c.Save();
        c.Translate(0, -_scrollY);
        c.Scale(_scale);
        Draw(c, "profile_background", new SKRect(0f, 0f, DesignW, 5700f));
        DrawCard(c);
        Draw(c, "progress_shape", new SKRect(41f, 1643f, 1040f, 5592f));
        foreach (var socle in Socles) DrawSocle(c, socle.Id, socle.Top, socle.Regions);
        DrawBadgeWindow(c);

        c.Restore();

        // The exit button stays at the bottom of the screen whatever the scroll.
        var bw = 120f * _scale;
        var bh = 120f * _scale * 157f / 140f;
        var exit = new SKRect(w / 2f - bw / 2f, h - bh - 24f * _scale, w / 2f + bw / 2f, h - 24f * _scale);
        if (RotomAssets.Get("rotomphone/shell/menu_close_button.png") is { } close) c.DrawImage(close, exit, Smooth);
        _exitRect = exit;
    }

    private float MaxScroll() => Math.Max(0f, ContentH * _scale - _viewH);

    private void Draw(SKCanvas c, string name, SKRect rect, bool grey = false, float alpha = 1f)
    {
        var file = name.StartsWith("profile_", StringComparison.Ordinal) ? name : $"profile_{name}";
        DrawImage(c, RotomAssets.Get($"rotomphone/profile/{file}.png"), rect, grey, alpha);
    }

    // The artwork is sent four times bigger than it is drawn; each picture is shrunk once to the size it is shown at,
    // so scrolling only copies small ready-made pictures.
    private readonly Dictionary<(SKImage, int, int), SKImage> _scaled = new();

    private SKImage Sized(SKImage image, SKRect rect)
    {
        var w = Math.Max(1, (int)MathF.Round(rect.Width * _scale));
        var h = Math.Max(1, (int)MathF.Round(rect.Height * _scale));
        if (image.Width <= w * 1.15f && image.Height <= h * 1.15f) return image;
        var key = (image, w, h);
        if (_scaled.TryGetValue(key, out var known)) return known;
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (surface is null) return image;
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.DrawImage(image, new SKRect(0, 0, w, h), Shrink);
        return _scaled[key] = surface.Snapshot();
    }

    private void DrawImage(SKCanvas c, SKImage? image, SKRect rect, bool grey = false, float alpha = 1f)
    {
        if (image is null) return;
        var ready = Sized(image, rect);
        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(alpha * 255)), ColorFilter = grey ? Grey : null };
        c.DrawImage(ready, rect, Smooth, paint);
    }

    private static void DrawFit(SKCanvas c, SKImage? image, SKRect box, bool bottomAlign)
    {
        if (image is null) return;
        var fit = Math.Min(box.Width / image.Width, box.Height / image.Height);
        var w = image.Width * fit;
        var h = image.Height * fit;
        var left = box.MidX - w / 2f;
        var top = bottomAlign ? box.Bottom - h : box.MidY - h / 2f;
        c.DrawImage(image, new SKRect(left, top, left + w, top + h), Smooth);
    }

    /// <summary>Text centred vertically on <paramref name="centreY"/>.</summary>
    private static void DrawText(SKCanvas c, string text, float x, float centreY, SKFont font, SKColor color, SKTextAlign align)
    {
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        var m = font.Metrics;
        c.DrawText(text, x, centreY - (m.Ascent + m.Descent) / 2f, align, font, paint);
    }

    private static void DrawOutlined(SKCanvas c, string text, float x, float centreY, float size, SKColor fill, SKColor edge, float maxWidth)
    {
        using var font = Font(FitSize(text, maxWidth, size, 22));
        var m = font.Metrics;
        var y = centreY - (m.Ascent + m.Descent) / 2f;
        using var outline = new SKPaint { Color = edge, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 8f, StrokeJoin = SKStrokeJoin.Round };
        c.DrawText(text, x, y, SKTextAlign.Left, font, outline);
        using var paint = new SKPaint { Color = fill, IsAntialias = true };
        c.DrawText(text, x, y, SKTextAlign.Left, font, paint);
    }

    /// <summary>The largest size (down to a minimum) at which the text fits the width.</summary>
    private static float FitSize(string text, float width, float size, float min)
    {
        using var font = Font(size);
        while (size > min && font.MeasureText(text) > width)
        {
            size -= 1f;
            font.Size = size;
        }
        return size;
    }

    private BankEntry? CardEntry()
    {
        for (var i = 0; i < 6; i++)
        {
            var entry = TeamEntry((_cardSlot + i) % 6);
            if (entry is not null) return entry;
        }
        return null;
    }

    private static readonly SKRect CardTap = new(216f, 60f, 920f, 911f);

    private void DrawCard(SKCanvas c)
    {
        var entry = CardEntry();
        // The picture window shows the type background of the chosen team Pokémon.
        var window = new SKRect(53f, 54f, 1027f, 962f);
        c.Save();
        c.ClipRect(window);
        var type = entry is { Info.Species: > 0 and <= 1025 } ? Math.Clamp(DexCatalog.All[entry.Info.Species - 1].Type1, 0, 17) : 0;
        if (RotomAssets.Get($"rotomphone/summary/summary_bg_{RotomAssets.TypeNames[type]}.png") is { } back)
        {
            var scale = Math.Max(window.Width / back.Width, window.Height / back.Height);
            var bw = back.Width * scale;
            var bh = back.Height * scale;
            c.DrawImage(back, new SKRect(window.MidX - bw / 2f, window.Top, window.MidX + bw / 2f, window.Top + bh), Smooth);
        }
        else
        {
            using var plain = new SKPaint { Color = SKColor.Parse("#9ADDDA") };
            c.DrawRect(window, plain);
        }

        using (var shade = new SKPaint { Color = SKColors.Black.WithAlpha(55), IsAntialias = true })
        {
            c.DrawOval(new SKRect(120f, 655f, 530f, 730f), shade);
            c.DrawOval(new SKRect(573f, 833f, 890f, 911f), shade);
        }
        if (entry is not null && CardImage(entry) is { } monImage) DrawFit(c, monImage, new SKRect(70f, 280f, 580f, 700f), true);
        Draw(c, "trainer_default", new SKRect(540f, 199f, 918f, 909f));
        c.Restore();

        Draw(c, "card_shape", new SKRect(41f, 42f, 1040f, 1590f));

        var orange = SKColor.Parse("#FF9A4D");
        DrawOutlined(c, _data.Name, 96f, 160f, 84f, orange, SKColors.White, 440f);
        var nick = entry is null ? "" : string.IsNullOrWhiteSpace(entry.Info.Nickname) ? DexName(entry.Info.Species) : entry.Info.Nickname;
        if (nick.Length > 0) DrawOutlined(c, $"et {nick}", 96f, 232f, 52f, SKColors.White, orange, 440f);

        (float Y, string Text)[] values = [(1056f, _data.Name), (1112f, _data.Title), (1194f, $"{_data.NationalCaught}/{ProfileCatalog.NationalTotal}")];
        foreach (var (y, text) in values)
        {
            using var font = Font(FitSize(text, 480f, 40f, 20));
            DrawText(c, text, 463f, y, font, Ink2, SKTextAlign.Left);
        }

        for (var i = 0; i < 6; i++) DrawTeamSlot(c, i);
    }

    private static string DexName(int species) => species is >= 1 and <= 1025 ? DexCatalog.All[species - 1].NameFr : "";

    private static SKRect SlotRect(int slot) => new(137f + 158f * slot - 75f, 1365f, 137f + 158f * slot + 75f, 1515f);

    private void DrawTeamSlot(SKCanvas c, int slot)
    {
        var rect = SlotRect(slot);
        var entry = TeamEntry(slot);
        var image = entry is null ? null : TeamImage(entry);
        if (image is not null)
        {
            c.DrawImage(image, rect, Smooth);
            return;
        }
        if (entry is not null) return; // the picture is still loading
        using var plus = new SKPaint
        {
            Color = SKColor.Parse("#9FC3D2"), IsAntialias = true, StrokeWidth = 8f, StrokeCap = SKStrokeCap.Round, Style = SKPaintStyle.Stroke,
        };
        c.DrawLine(rect.MidX - 20, rect.MidY, rect.MidX + 20, rect.MidY, plus);
        c.DrawLine(rect.MidX, rect.MidY - 20, rect.MidX, rect.MidY + 20, plus);
    }

    private readonly Dictionary<SKBitmap, SKImage> _cardImages = [];

    /// <summary>The HOME picture of the Pokémon beside the trainer (kept as an image so it is not rebuilt every frame).</summary>
    private SKImage? CardImage(BankEntry entry)
    {
        var look = entry.Info.Look;
        var bitmap = _sprites.GetHome(look);
        if (bitmap is null)
        {
            if (!_sprites.HomeUnavailable(look)) _sprites.WarmHome(look, () => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface));
            else bitmap = _sprites.GetSprite(look);
        }
        if (bitmap is null) return null;
        if (_cardImages.TryGetValue(bitmap, out var known)) return known;
        if (_cardImages.Count > 8) _cardImages.Clear();
        return _cardImages[bitmap] = SKImage.FromBitmap(bitmap);
    }

    /// <summary>The Pokémon's picture scaled once to its slot (a big picture shrunk every frame would make scrolling stutter).</summary>
    private SKImage? TeamImage(BankEntry entry)
    {
        var look = entry.Info.Look;
        var bitmap = _sprites.GetHome(look);
        if (bitmap is null)
        {
            if (!_sprites.HomeUnavailable(look)) _sprites.WarmHome(look, () => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface));
            else bitmap = _sprites.GetSprite(look);
        }
        if (bitmap is null) return null;
        var size = Math.Max(1, (int)MathF.Ceiling(150f * _scale));
        if (_teamImages.TryGetValue(entry.Id, out var known) && ReferenceEquals(known.Source, bitmap) && known.Size == size) return known.Image;

        using var source = SKImage.FromBitmap(bitmap);
        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (source is null || surface is null) return null;
        var fit = Math.Min(size / (float)source.Width, size / (float)source.Height);
        var w = source.Width * fit;
        var h = source.Height * fit;
        surface.Canvas.Clear(SKColors.Transparent);
        // Home art is smooth; the small pixel sprite stays crisp.
        var sampling = bitmap.Width <= 128 ? new SKSamplingOptions(SKFilterMode.Nearest) : Smooth;
        surface.Canvas.DrawImage(source, new SKRect((size - w) / 2f, size - h, (size + w) / 2f, size), sampling);
        var image = surface.Snapshot();
        if (_teamImages.TryGetValue(entry.Id, out var old)) old.Image.Dispose();
        _teamImages[entry.Id] = (bitmap, image, size);
        return image;
    }

    private void DrawSocle(SKCanvas c, string id, float top, string[] regionIds)
    {
        Draw(c, $"socle_{id}", new SKRect(58f, top, 1023f, top + SocleHeight(id)));

        // The games: dimmed until a save of that game has been imported.
        (string, ProfileGame)[] games = id == "go"
            ? new[] { ("go", new ProfileGame("go", [])) }
            : regionIds.SelectMany(r => ProfileCatalog.Regions.First(x => x.Id == r).Games.Select(g => (r, g))).ToArray();
        var x = 540f - (games.Length * 110f - 9f) / 2f;
        foreach (var (regionId, game) in games)
        {
            var owned = _data.OwnedGames.Contains($"{regionId}/{game.Id}");
            var rect = new SKRect(x, top + 8f, x + 101f, top + 105f);
            if (id != "go") _gameHits.Add((rect, regionId, game.Id));
            DrawImage(c, RotomAssets.Get(ProfileCatalog.GameAsset(regionId, game.Id)), rect, false, owned ? 1f : 0.4f);
            x += 110f;
        }

        // The Pokédex counts with their grey bar that fills as the Pokédex does.
        var line = top + 110f;
        if (id == "go") DrawStat(c, "Pokédex de Go", _data.GoCaught, ProfileCatalog.NationalTotal, line);
        else
            foreach (var regionId in regionIds)
            {
                var region = ProfileCatalog.Regions.First(r => r.Id == regionId);
                var caught = _data.RegionCaught.TryGetValue(regionId, out var n) ? n : 0;
                DrawStat(c, region.Title, caught, ProfileCatalog.Total(regionId), line);
                line += 108f;
            }

        if (!BadgeRows.TryGetValue(id, out var rows)) return;
        var region0 = ProfileCatalog.Regions.First(r => r.Id == id);
        var keys = region0.Badges;
        string Asset(string key) => ProfileCatalog.BadgeAsset(id, key);

        if (id == "galar")
        {
            // The two games do not share every badge: one line for Sword, one for Shield.
            string[] sword = ["4_1", "5", "6_1", "7", "8"], shield = ["4_2", "5", "6_2", "7", "8"];
            var rowSword = new SKRect(240f, top + 205f, 840f, top + 285f);
            var rowShield = new SKRect(240f, top + 300f, 840f, top + 380f);
            DrawBadgeRow(c, "galar", sword, sword.Select(f => $"rotomphone/profile/profile_badge_galar_{f}.png").ToArray(), 0, rowSword, false);
            DrawBadgeRow(c, "galar", shield, shield.Select(f => $"rotomphone/profile/profile_badge_galar_{f}.png").ToArray(), 10, rowShield, false);
            return;
        }

        int[] sizes = id == "paldea" ? [8, 5, 5] : [keys.Length];
        var index = 0;
        for (var r = 0; r < rows.Length; r++)
        {
            var row = rows[r];
            var part = keys.Skip(index).Take(sizes[r]).ToArray();
            DrawBadgeRow(c, id, part, part.Select(Asset).ToArray(), index, new SKRect(row.X, top + row.Y, row.X + row.W, top + row.Y + row.H), id == "alola");
            index += sizes[r];
        }
    }

    private static float SocleHeight(string id) => id switch { "sinnoh" => 444f, "galar" => 400f, "paldea" => 484f, "go" => 232f, _ => 336f };

    private static void DrawStat(SKCanvas c, string title, int caught, int total, float pillTop)
    {
        var centre = pillTop + 49.5f;
        using (var font = Font(FitSize(title, 420f, 38f, 22))) DrawText(c, title, 158f, centre, font, Ink2, SKTextAlign.Left);
        using (var font = Font(38f)) DrawText(c, $"{caught}/{total}", 929f, centre, font, Ink2, SKTextAlign.Right);
        var y = pillTop + 82f;
        using var back = new SKPaint { Color = SKColor.Parse("#C9D3D8"), IsAntialias = true, StrokeWidth = 7f, StrokeCap = SKStrokeCap.Round, Style = SKPaintStyle.Stroke };
        c.DrawLine(162f, y, 922f, y, back);
        if (total <= 0 || caught <= 0) return;
        using var fill = new SKPaint { Color = SKColor.Parse("#E9563B"), IsAntialias = true, StrokeWidth = 7f, StrokeCap = SKStrokeCap.Round, Style = SKPaintStyle.Stroke };
        c.DrawLine(162f, y, 162f + 760f * Math.Min(1f, caught / (float)total), y, fill);
    }

    private bool BadgeOwned(string region, string badge) => _data.OwnedBadges.Contains($"{region}/{badge}");

    /// <summary>One line of badges, spread over the Figma row at the row's height (Alola's crystals overlap in a zigzag).</summary>
    private void DrawBadgeRow(SKCanvas c, string region, string[] keys, string[] assets, int firstIndex, SKRect row, bool zigzag)
    {
        if (keys.Length == 0) return;
        var images = assets.Select(a => RotomAssets.Get(a)).ToArray();
        var tallest = images.Where(i => i is not null).Select(i => (float)i!.Height).DefaultIfEmpty(1f).Max();
        var scale = row.Height / tallest;
        var widths = images.Select(i => i is null ? row.Height : i.Width * scale).ToArray();
        float gap;
        if (zigzag) gap = (row.Width - widths[0]) / Math.Max(1, keys.Length - 1) - widths[0];
        else gap = keys.Length > 1 ? (row.Width - widths.Sum()) / (keys.Length - 1) : 0f;
        var x = row.Left;
        for (var i = 0; i < keys.Length; i++)
        {
            var h = images[i] is null ? row.Height : images[i]!.Height * scale;
            var top = row.Top + (row.Height - h) / 2f + (zigzag && i % 2 == 1 ? 28f : 0f);
            var rect = new SKRect(x, top, x + widths[i], top + h);
            var owned = BadgeOwned(region, keys[i]);
            DrawImage(c, images[i], rect, !owned);
            _badgeHits.Add((rect, region, firstIndex + i, owned));
            x += widths[i] + gap;
        }
    }

    // The French names of the Kanto badges and their gym leaders; the other regions get theirs with the leader pictures.
    private static readonly string[] KantoBadges =
        ["Badge Roche", "Badge Cascade", "Badge Foudre", "Badge Prisme", "Badge Âme", "Badge Marais", "Badge Volcan", "Badge Terre"];

    private static readonly string[] KantoLeaders =
        ["Pierre", "Ondine", "Major Bob", "Erika", "Koga", "Morgane", "Auguste", "Giovanni"];

    private void DrawBadgeWindow(SKCanvas c)
    {
        if (_badge is not { } shown) return;
        var anchor = shown.Rect;
        var left = Math.Clamp(anchor.MidX - 237f, 20f, DesignW - 474f - 20f);
        var above = anchor.Top - 149f - 14f >= 0f;
        var top = above ? anchor.Top - 149f - 14f : anchor.Bottom + 14f;
        Draw(c, "badge_window", new SKRect(left, top, left + 474f, top + 149f));
        var title = shown.Region == "kanto" ? KantoBadges[Math.Clamp(shown.Index, 0, 7)] : $"Badge n° {shown.Index + 1}";
        var text = shown.Region == "kanto" ? $"Champion d’arène : {KantoLeaders[Math.Clamp(shown.Index, 0, 7)]}" : "Description à venir.";
        using (var font = Font(FitSize(title, 250f, 30f, 18))) DrawText(c, title, left + 237f, top + 26f, font, Ink2, SKTextAlign.Center);
        var lines = new List<string>();
        using (var font = Font(22f, false))
        {
            var line = "";
            foreach (var word in text.Split(' '))
            {
                var test = line.Length == 0 ? word : $"{line} {word}";
                if (font.MeasureText(test) > 270f && line.Length > 0) { lines.Add(line); line = word; }
                else line = test;
            }
            if (line.Length > 0) lines.Add(line);
            for (var i = 0; i < Math.Min(3, lines.Count); i++) DrawText(c, lines[i], left + 15f, top + 64f + i * 28f, font, Ink2, SKTextAlign.Left);
        }
        if (!shown.Owned) DrawText(c, "Pas encore obtenu", left + 237f, top + 134f, Font(20f, false), SKColor.Parse("#7A8A93"), SKTextAlign.Center);
    }

    // ── Touch: drag to scroll, tap a team slot to choose, hold to empty it ──

    private int SlotAt(SKPoint p)
    {
        var x = p.X / _scale;
        var y = (p.Y + _scrollY) / _scale;
        for (var i = 0; i < 6; i++)
            if (SlotRect(i).Contains(x, y)) return i;
        return -1;
    }

    private SKPoint ToDesign(SKPoint p) => new(p.X / _scale, (p.Y + _scrollY) / _scale);

    private bool ExitAt(SKPoint p) => _exitRect.Contains(p);

    private bool CardAt(SKPoint p) => CardTap.Contains(ToDesign(p));

    private (SKRect Rect, string Region, int Index, bool Owned)? BadgeAt(SKPoint p)
    {
        var point = ToDesign(p);
        foreach (var hit in _badgeHits)
            if (hit.Rect.Contains(point)) return hit;
        return null;
    }

    private (string Region, string Game)? GameAt(SKPoint p)
    {
        var point = new SKPoint(p.X / _scale, (p.Y + _scrollY) / _scale);
        foreach (var (rect, region, game) in _gameHits)
            if (rect.Contains(point)) return (region, game);
        return null;
    }

    private async Task OpenGameAsync(string region, string game)
    {
        var services = IPlatformApplication.Current?.Services ?? throw new InvalidOperationException("MAUI services are unavailable.");
        await Navigation.PushAsync(ActivatorUtilities.CreateInstance<RotomGamePage>(services, new ProfileGameRef(region, game)));
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        switch (args.ActionType)
        {
            case SKTouchAction.Pressed:
                args.Handled = true;
                _flingTimer?.Stop();
                _touching = true;
                _dragging = false;
                _holdFired = false;
                _pressPoint = args.Location;
                _pressScroll = _scrollY;
                _lastY = args.Location.Y;
                _velocity = 0f;
                _lastMove = _clock.ElapsedMilliseconds;
                _pressSlot = ExitAt(args.Location) ? -1 : SlotAt(args.Location);
                if (_pressSlot >= 0 && TeamEntry(_pressSlot) is not null) StartHoldTimer();
                break;
            case SKTouchAction.Moved:
                args.Handled = true;
                if (!_touching) break;
                var dy = args.Location.Y - _pressPoint.Y;
                if (!_dragging && (Math.Abs(dy) > 14f * Math.Max(1f, _scale) || Math.Abs(args.Location.X - _pressPoint.X) > 40f))
                {
                    _dragging = true;
                    _holdTimer?.Stop();
                }
                if (_dragging)
                {
                    var now = _clock.ElapsedMilliseconds;
                    var elapsed = Math.Max(1, now - _lastMove);
                    _velocity = (_lastY - args.Location.Y) / elapsed * 1000f;
                    _lastY = args.Location.Y;
                    _lastMove = now;
                    _scrollY = Math.Clamp(_pressScroll - dy, 0f, MaxScroll());
                    _canvas.InvalidateSurface();
                }
                break;
            case SKTouchAction.Released:
                args.Handled = true;
                _holdTimer?.Stop();
                _touching = false;
                if (_dragging)
                {
                    if (_clock.ElapsedMilliseconds - _lastMove > 90) _velocity = 0f;
                    StartFling();
                }
                else if (!_holdFired && ExitAt(args.Location)) _ = Navigation.PopAsync();
                else if (!_holdFired && _pressSlot >= 0) _ = PickForSlotAsync(_pressSlot);
                else if (!_holdFired && BadgeAt(args.Location) is { } badge) _badge = _badge is { } open && open.Index == badge.Index && open.Region == badge.Region ? null : badge;
                else if (!_holdFired && CardAt(args.Location)) _cardSlot = (_cardSlot + 1) % 6;
                else if (_badge is not null) _badge = null;
                else if (!_holdFired && GameAt(args.Location) is { } game) _ = OpenGameAsync(game.Region, game.Game);
                break;
            case SKTouchAction.Cancelled:
                _holdTimer?.Stop();
                _touching = false;
                break;
        }
    }

    private void StartFling()
    {
        if (Math.Abs(_velocity) < 80f) return;
        _flingTimer ??= Dispatcher.CreateTimer();
        _flingTimer.Interval = TimeSpan.FromMilliseconds(16);
        _flingTimer.Tick -= OnFling;
        _flingTimer.Tick += OnFling;
        _flingTimer.Start();
    }

    private void OnFling(object? sender, EventArgs e)
    {
        _scrollY = Math.Clamp(_scrollY + _velocity * 0.016f, 0f, MaxScroll());
        _velocity *= 0.94f;
        _canvas.InvalidateSurface();
        if (Math.Abs(_velocity) < 40f || _scrollY <= 0f || _scrollY >= MaxScroll()) _flingTimer?.Stop();
    }

    private void StartHoldTimer()
    {
        _holdTimer ??= Dispatcher.CreateTimer();
        _holdTimer.Interval = TimeSpan.FromMilliseconds(HoldMs);
        _holdTimer.IsRepeating = false;
        _holdTimer.Tick -= OnHold;
        _holdTimer.Tick += OnHold;
        _holdTimer.Start();
    }

    private void OnHold(object? sender, EventArgs e)
    {
        _holdTimer?.Stop();
        if (_dragging || _pressSlot < 0 || _team[_pressSlot] is null) return;
        _holdFired = true;
        try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); } catch (Exception) { /* no vibrator */ }
        _team[_pressSlot] = null;
        SaveTeam();
        _canvas.InvalidateSurface();
    }
}
