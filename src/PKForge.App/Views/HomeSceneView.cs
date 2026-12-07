using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The living part of the Accueil screen: the floor, the Pokémon (a random one of the Bank), the yellow info bubble
/// and the emotion bubble. It also answers the touches of the whole screen: taps, a long press on the Pokémon,
/// and horizontal drags, which it forwards so the three screens can still be swiped.
/// Positions are design units of the 1080 x 2400 Figma frame; the Pokémon and floor are anchored to the bottom,
/// the bubbles to the top (like the Rotom above them).
/// </summary>
public sealed class HomeSceneView : SKCanvasView
{
    private const float DesignW = 1080f, DesignH = 2400f;
    private const float PokemonPad = 70f;
    private const int BubbleMs = 10000;
    private const int HoldMs = 550;
    private const int EmotionMs = 2600;

    private static readonly SKRect PokemonBox = new(-57f, 774f, 1131f, 1962f);
    private static readonly SKColor Ink = SKColor.Parse("#2b2b2b");

    public static readonly string[] AssetNames = BuildAssetNames();

    private static string[] BuildAssetNames()
    {
        var list = new List<string>
        {
            "rotomphone/shell/bubble_info.png",
            "rotomphone/shell/icon_shiny_star.png", "rotomphone/shell/icon_gender_male.png", "rotomphone/shell/icon_gender_female.png",
        };
        foreach (var name in new[]
                 {
                     "angry", "dots_1", "dots_2", "dots_3", "exclamation", "heart", "note_1", "note_2",
                     "question", "smile_closed", "smile_open", "zzz",
                 })
            list.Add($"rotomphone/shell/emo_{name}.png");
        foreach (var type in RotomAssets.TypeNames) list.Add($"rotomphone/shell/home_type_{type}.png");
        return [.. list];
    }

    private enum Target { None, Profile, LeftArm, RightArm, Pokemon, Bubble }

    private sealed record BubbleInfo(
        string Number, string Name, IReadOnlyList<int> Types, string Nickname, int Level, int Gender, bool Shiny, int Ball, string Description);

    private readonly IBankService _bank;
    private readonly ISpriteService _sprites;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly Random _random = new();

    private BankEntry? _entry;
    private BubbleInfo? _bubble;
    private long _bubbleUntil;
    private float _bubbleAlpha;
    private bool _mouthOpen;
    private long _nextMouthToggle;

    private string? _emotion;
    private float _emotionScale = 1f;
    private long _emotionStart;

    private IDispatcherTimer? _fast;
    private IDispatcherTimer? _hold;

    private readonly Dictionary<SKBitmap, SKImage> _frames = [];
    private bool _animated;
    private IDispatcherTimer? _anim;
    private SKBitmap? _homeBitmap;
    private SKImage? _homeImage;
    private SKImage? _pokeCache;
    private SKBitmap? _pokeCacheSource;
    private float _pokeCacheScale;
    private SKRect _pokeDest = SKRect.Empty;
    private SKBitmap? _ballBitmap;
    private SKImage? _ballImage;

    // Touch
    private Target _target;
    private SKPoint _press;
    private bool _moved, _dragging, _holdFired;

    public HomeSceneView(IBankService bank, ISpriteService sprites)
    {
        _bank = bank;
        _sprites = sprites;
        EnableTouchEvents = true;
        PaintSurface += OnPaint;
        Touch += OnTouch;
    }

    /// <summary>The profile screen was tapped.</summary>
    public Action? OpenProfile { get; set; }

    /// <summary>A long press on the Pokémon: show its summary.</summary>
    public Action<BankEntry>? OpenSummary { get; set; }

    public Action? DragBegan { get; set; }

    /// <summary>The finger moved this far (in dp) since the drag began.</summary>
    public Action<double>? DragMoved { get; set; }

    public Action<double>? DragEnded { get; set; }

    /// <summary>The Rotom opens and closes its mouth while the yellow bubble is shown.</summary>
    public Action<bool>? MouthChanged { get; set; }

    /// <summary>Picks a Pokémon when there is none yet (or when it left the Bank). Called as the screen comes into view.</summary>
    public void Refresh()
    {
        try
        {
            var all = _bank.GetAll();
            if (all.Count == 0) { _entry = null; _bubble = null; }
            else if (_entry is null || all.All(e => e.Id != _entry.Id))
            {
                _entry = all[_random.Next(all.Count)];
                _bubble = null;
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("home", $"Could not read the Bank: {error.Message}");
        }
        StartAnimation();
        InvalidateSurface();
    }

    private void StartAnimation()
    {
        if (!_visible) return;
        _anim ??= Dispatcher.CreateTimer();
        _anim.Interval = TimeSpan.FromMilliseconds(50);
        _anim.Tick -= OnAnimTick;
        _anim.Tick += OnAnimTick;
        if (!_anim.IsRunning) _anim.Start();
    }

    private bool _visible = true;

    /// <summary>False while another of the three screens (or the menu) is shown: the Pokémon then stops moving, so nothing repaints.</summary>
    public void SetVisible(bool visible)
    {
        if (_visible == visible) return;
        _visible = visible;
        if (visible) StartAnimation();
        else _anim?.Stop();
    }

    private void OnAnimTick(object? sender, EventArgs e)
    {
        if (!_animated || !_visible) return;
        // Repaint only when the animation moved on to another picture.
        if (_looks is null) { InvalidateSurface(); return; }
        if (_sprites.TryGetShowdown(_looks.Value, out var sprite) && sprite is not null)
        {
            var frame = sprite.FrameAt(_clock.ElapsedMilliseconds);
            if (ReferenceEquals(frame, _lastFrame)) return;
            _lastFrame = frame;
        }
        InvalidateSurface();
    }

    private SpriteLook? _looks;
    private SKBitmap? _lastFrame;

    /// <summary>Stops the animations (the screen is not in view).</summary>
    public void Pause()
    {
        _anim?.Stop();
        _fast?.Stop();
        _hold?.Stop();
    }

    // ── Painting ─────────────────────────────────────────────────────────────

    private float PixelsPerDp => Width > 0 ? (float)(CanvasSize.Width / Width) : 1f;

    private static SKSamplingOptions Smooth => new(SKFilterMode.Linear, SKMipmapMode.None);

    private static void Picture(SKCanvas canvas, string name, SKRect dest, float alpha = 1f)
    {
        var image = RotomAssets.Get(name);
        if (image is null || alpha <= 0.001f) return;
        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(Math.Clamp(alpha, 0f, 1f) * 255)) };
        canvas.DrawImage(image, dest, Smooth, paint);
    }

    private static SKFont Font(float size) => new(RotomFont.Face, size) { Edging = SKFontEdging.Antialias, Subpixel = true };

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var k = e.Info.Width / DesignW;
        var bottom = e.Info.Height - DesignH * k;

        // Bottom-anchored: the floor and the Pokémon.
        canvas.Save();
        canvas.Translate(0f, bottom);
        canvas.Scale(k);
        DrawPokemon(canvas, k);
        canvas.Restore();

        // Top-anchored: the yellow bubble and the emotion.
        canvas.Save();
        canvas.Scale(k);
        DrawBubble(canvas);
        DrawEmotion(canvas);
        canvas.Restore();
    }

    private void DrawPokemon(SKCanvas c, float k)
    {
        _pokeDest = SKRect.Empty;
        if (_entry is null)
        {
            using var f = Font(44f);
            using var ink = new SKPaint { Color = SKColor.Parse("#5d8a89"), IsAntialias = true };
            c.DrawText("Ta Banque est vide", 540f, 1500f, SKTextAlign.Center, f, ink);
            using var f2 = Font(28f);
            c.DrawText("Ajoute des Pokémon pour les voir ici", 540f, 1556f, SKTextAlign.Center, f2, ink);
            return;
        }

        var look = _entry.Info.Look;

        // The animated model of the summary when this form has one (the Pokémon moves); else the HOME render.
        if (!_sprites.TryGetShowdown(look, out var animated))
        {
            _sprites.WarmShowdown(look, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
            return;
        }
        _animated = animated is not null;
        _looks = look;
        if (animated is not null)
        {
            var frame = animated.FrameAt(_clock.ElapsedMilliseconds);
            if (!_frames.TryGetValue(frame, out var frameImage))
            {
                if (_frames.Count > 400) _frames.Clear();
                _frames[frame] = frameImage = SKImage.FromBitmap(frame);
            }
            var fitA = Math.Min(PokemonBox.Width * 0.85f / frameImage.Width, PokemonBox.Height * 0.85f / frameImage.Height);
            var wa = frameImage.Width * fitA;
            var ha = frameImage.Height * fitA;
            var destA = new SKRect(PokemonBox.MidX - wa / 2f, PokemonBox.Bottom - ha, PokemonBox.MidX + wa / 2f, PokemonBox.Bottom);
            _pokeDest = destA;
            using (var floor = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 55) })
                c.DrawOval(new SKRect(destA.MidX - wa * 0.32f, destA.Bottom - 18f, destA.MidX + wa * 0.32f, destA.Bottom + 22f), floor);
            c.DrawImage(frameImage, destA, Smooth);
            return;
        }

        var bitmap = _sprites.GetHome(look);
        var pixelArt = false;
        if (bitmap is null)
        {
            if (!_sprites.HomeUnavailable(look)) _sprites.WarmHome(look, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
            else { bitmap = _sprites.GetSprite(look); pixelArt = true; }
        }
        if (bitmap is null) return;
        if (!ReferenceEquals(bitmap, _homeBitmap))
        {
            _homeImage?.Dispose();
            _homeImage = SKImage.FromBitmap(bitmap);
            _homeBitmap = bitmap;
        }
        var image = _homeImage;
        if (image is null) return;

        var fit = Math.Min(PokemonBox.Width / image.Width, PokemonBox.Height / image.Height);
        var w = image.Width * fit;
        var h = image.Height * fit;
        var dest = new SKRect(PokemonBox.MidX - w / 2f, PokemonBox.Bottom - h, PokemonBox.MidX + w / 2f, PokemonBox.Bottom);
        _pokeDest = dest;
        var sampling = pixelArt ? new SKSamplingOptions(SKFilterMode.Nearest) : Smooth;

        // The shadow, outline and picture are composed once; repainting then costs one draw.
        if (_pokeCache is null || !ReferenceEquals(_pokeCacheSource, bitmap) || Math.Abs(_pokeCacheScale - k) > 0.001f)
        {
            _pokeCache?.Dispose();
            _pokeCache = null;
            var width = (int)MathF.Ceiling((PokemonBox.Width + 2 * PokemonPad) * k);
            var height = (int)MathF.Ceiling((PokemonBox.Height + 2 * PokemonPad) * k);
            using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
            if (surface is not null)
            {
                var sc = surface.Canvas;
                sc.Clear(SKColors.Transparent);
                sc.Scale(k);
                sc.Translate(PokemonPad - PokemonBox.Left, PokemonPad - PokemonBox.Top);
                ComposePokemon(sc, image, dest, sampling);
                _pokeCache = surface.Snapshot();
                _pokeCacheSource = bitmap;
                _pokeCacheScale = k;
            }
        }
        if (_pokeCache is null) return;
        c.DrawImage(_pokeCache,
            new SKRect(PokemonBox.Left - PokemonPad, PokemonBox.Top - PokemonPad, PokemonBox.Right + PokemonPad, PokemonBox.Bottom + PokemonPad),
            Smooth);
    }

    private static void ComposePokemon(SKCanvas c, SKImage image, SKRect dest, SKSamplingOptions sampling)
    {
        using (var shadow = new SKPaint
        {
            ColorFilter = SKColorFilter.CreateBlendMode(new SKColor(0, 0, 0, 90), SKBlendMode.SrcIn),
            MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 14f),
        })
            c.DrawImage(image, new SKRect(dest.Left, dest.Top + 22f, dest.Right, dest.Bottom + 22f), sampling, shadow);

        using (var white = new SKPaint { ColorFilter = SKColorFilter.CreateBlendMode(SKColors.White, SKBlendMode.SrcIn) })
        {
            const float radius = 7f;
            for (var step = 0; step < 16; step++)
            {
                var angle = step * MathF.PI / 8f;
                var dx = MathF.Cos(angle) * radius;
                var dy = MathF.Sin(angle) * radius;
                c.DrawImage(image, new SKRect(dest.Left + dx, dest.Top + dy, dest.Right + dx, dest.Bottom + dy), sampling, white);
            }
        }
        c.DrawImage(image, dest, sampling);
    }

    private void DrawBubble(SKCanvas c)
    {
        var a = _bubbleAlpha;
        if (a <= 0.01f || _bubble is null) return;
        var b = _bubble;

        // The yellow picture is 453 x 408 (the bubble plus its shadow); its position is matched to the Figma export.
        Picture(c, "rotomphone/shell/bubble_info.png", new SKRect(28.5f, 477.2f, 28.5f + 453f, 477.2f + 408f), a);

        var alpha = (byte)(a * 255);
        using var dark = new SKPaint { Color = Ink.WithAlpha(alpha), IsAntialias = true };
        using var white = new SKPaint { Color = SKColors.White.WithAlpha(alpha), IsAntialias = true };

        // Positions measured on the Figma export (design units); text is bold like in the design.
        // The tab: number, types, species.
        Text(c, b.Number.Length > 0 ? $"No. {b.Number}" : "", 59.5f, 650.6f, 16f, 80f, white);
        var typeX = 155f;
        foreach (var type in b.Types.Take(2))
        {
            if (type < 1 || type > RotomAssets.TypeNames.Length) continue;
            Icon(c, $"rotomphone/shell/home_type_{RotomAssets.TypeNames[type - 1]}.png", typeX, 632f, 25f, 25f, a);
            typeX += 31f;
        }
        Text(c, b.Name, 84f, 678.9f, 20.5f, 120f, dark);

        // The row: ball in its round holder, nickname, shiny star, dash, level, gender.
        DrawBall(c, 77.2f, 733.8f, 40f, a);
        var nicknameWidth = Text(c, b.Nickname, 103f, 743f, 28f, b.Shiny ? 118f : 158f, dark);
        if (b.Shiny) Icon(c, "rotomphone/shell/icon_shiny_star.png", 103f + nicknameWidth + 8.5f, 714f, 31f, 34f, a);
        using (var line = new SKPaint { Color = Ink.WithAlpha(alpha), IsAntialias = true, StrokeWidth = 5f, StrokeCap = SKStrokeCap.Round })
            c.DrawLine(268f, 730.6f, 318f, 730.6f, line);
        Text(c, $"N. {b.Level}", 326f, 743f, 28f, 80f, dark);
        if (b.Gender == 0) Icon(c, "rotomphone/shell/icon_gender_male.png", 412f, 716f, 30f, 30f, a);
        else if (b.Gender == 1) Icon(c, "rotomphone/shell/icon_gender_female.png", 412f, 716f, 30f, 30f, a);

        // The description, on at most two lines (baselines 794 and 833).
        if (b.Description.Length > 0)
        {
            for (var size = 20.5f; size >= 13f; size -= 0.5f)
            {
                using var font = Font(size);
                font.Embolden = true;
                var lines = Wrap(font, b.Description, 372f);
                if (lines.Count > 2 && size > 13f) continue;
                for (var i = 0; i < Math.Min(2, lines.Count); i++)
                    c.DrawText(lines[i], 66f, 794f + 39f * i, SKTextAlign.Left, font, dark);
                break;
            }
        }
    }

    /// <summary>Bold text on a baseline; it shrinks to fit the width. Returns the width drawn.</summary>
    private static float Text(SKCanvas c, string text, float x, float baseline, float size, float maxWidth, SKPaint paint)
    {
        if (text.Length == 0) return 0f;
        using var font = Font(size);
        font.Embolden = true;
        var fitted = Fit(font, text, maxWidth, size, size * 0.6f);
        c.DrawText(fitted, x, baseline, SKTextAlign.Left, font, paint);
        return font.MeasureText(fitted);
    }

    /// <summary>Shrinks the font (down to a minimum) then cuts the text so it fits the width. Returns the text to draw.</summary>
    private static string Fit(SKFont font, string text, float width, float size, float min)
    {
        font.Size = size;
        while (font.Size > min && font.MeasureText(text) > width) font.Size -= 1f;
        while (text.Length > 1 && font.MeasureText(text) > width) text = text[..^1];
        return text;
    }

    private static List<string> Wrap(SKFont font, string text, float width)
    {
        var lines = new List<string>();
        var current = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (current.Length > 0 && font.MeasureText(candidate) > width) { lines.Add(current); current = word; }
            else current = candidate;
        }
        if (current.Length > 0) lines.Add(current);
        return lines;
    }

    /// <summary>A picture fitted into a box, keeping its proportions.</summary>
    private static void Icon(SKCanvas c, string name, float x, float y, float w, float h, float alpha)
    {
        var image = RotomAssets.Get(name);
        if (image is null) return;
        var fit = Math.Min(w / image.Width, h / image.Height);
        var iw = image.Width * fit;
        var ih = image.Height * fit;
        Picture(c, name, new SKRect(x + (w - iw) / 2f, y + (h - ih) / 2f, x + (w + iw) / 2f, y + (h + ih) / 2f), alpha);
    }

    /// <summary>Ball names in the order of the ball numbers of the saves (number 1 is the first).</summary>
    private static readonly string[] BallFiles =
    [
        "master", "ultra", "great", "poke", "safari", "net", "dive", "nest", "repeat", "timer", "luxury", "premier", "dusk",
        "heal", "quick", "cherish", "fast", "level", "lure", "heavy", "love", "friend", "moon", "sport", "dream", "beast",
        "strange", "la_poke", "la_great", "la_ultra", "la_feather", "la_wing", "la_jet", "la_heavy", "la_leaden", "la_gigaton", "la_origin",
    ];

    // Where the ball itself sits inside each 320 px picture (left, top, right, bottom), so it can be centred exactly.
    private static readonly Dictionary<string, (int L, int T, int R, int B)> BallBounds = new()
    {
        ["beast"] = (43, 44, 280, 282),  // 320x320
        ["cherish"] = (47, 44, 278, 283),  // 320x320
        ["dive"] = (45, 44, 279, 283),  // 320x320
        ["dream"] = (45, 44, 279, 283),  // 320x320
        ["dusk"] = (45, 44, 279, 283),  // 320x320
        ["fast"] = (45, 44, 279, 283),  // 320x320
        ["friend"] = (45, 44, 279, 283),  // 320x320
        ["great"] = (45, 44, 279, 283),  // 320x320
        ["heal"] = (45, 44, 279, 283),  // 320x320
        ["heavy"] = (45, 44, 281, 283),  // 320x320
        ["la_feather"] = (42, 44, 281, 281),  // 322x320
        ["la_gigaton"] = (32, 28, 271, 265),  // 320x320
        ["la_great"] = (40, 38, 279, 275),  // 320x320
        ["la_heavy"] = (52, 28, 291, 264),  // 322x320
        ["la_jet"] = (30, 44, 269, 281),  // 318x320
        ["la_leaden"] = (50, 28, 289, 264),  // 320x320
        ["la_origin"] = (42, 38, 281, 275),  // 320x320
        ["la_poke"] = (40, 38, 279, 275),  // 320x320
        ["la_ultra"] = (38, 38, 277, 275),  // 320x320
        ["la_wing"] = (50, 44, 289, 281),  // 320x320
        ["level"] = (45, 44, 279, 283),  // 320x320
        ["love"] = (45, 44, 279, 283),  // 320x320
        ["lure"] = (45, 44, 279, 283),  // 320x320
        ["luxury"] = (43, 44, 281, 283),  // 320x320
        ["master"] = (45, 44, 281, 283),  // 320x320
        ["moon"] = (45, 44, 279, 282),  // 320x320
        ["nest"] = (45, 44, 279, 283),  // 320x320
        ["net"] = (42, 42, 279, 283),  // 320x320
        ["poke"] = (45, 44, 279, 283),  // 320x320
        ["premier"] = (45, 44, 279, 283),  // 320x320
        ["quick"] = (45, 44, 279, 282),  // 320x320
        ["repeat"] = (45, 44, 279, 283),  // 320x320
        ["safari"] = (45, 44, 279, 283),  // 320x320
        ["sport"] = (45, 44, 279, 283),  // 320x320
        ["strange"] = (44, 44, 279, 282),  // 320x320
        ["timer"] = (45, 38, 279, 283),  // 320x320
        ["ultra"] = (45, 44, 279, 282),  // 320x320
    };

    private readonly HashSet<string> _ballRequested = [];

    /// <summary>The Poké Ball, centred on a point and kept inside its round holder: the designed picture when there is one, else the old one.</summary>
    private void DrawBall(SKCanvas c, float centreX, float centreY, float size, float alpha)
    {
        if (_bubble is null || _bubble.Ball <= 0) return;
        var half = size / 2f;

        if (_bubble.Ball <= BallFiles.Length)
        {
            var asset = $"rotomphone/balls/ball_{BallFiles[_bubble.Ball - 1]}.png";
            var designed = RotomAssets.Get(asset);
            if (designed is not null)
            {
                // The picture is drawn so that the ball itself (not its canvas) is centred and 'size' wide.
                var (l, t, r, b) = BallBounds.TryGetValue(BallFiles[_bubble.Ball - 1], out var bb) ? bb : (0, 0, designed.Width, designed.Height);
                var scale = size / Math.Max(1f, r - l);
                var cx = (l + r) / 2f;
                var cy = (t + b) / 2f;
                var dest = new SKRect(centreX - cx * scale, centreY - cy * scale, centreX + (designed.Width - cx) * scale, centreY + (designed.Height - cy) * scale);
                Picture(c, asset, dest, alpha);
                return;
            }
            // Loaded on first use; until then (or if the picture does not exist) nothing or the old picture is shown.
            if (_ballRequested.Add(asset))
            {
                _ = RotomAssets.WarmAsync([asset]).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
                return;
            }
        }

        var ball = _sprites.GetBall(_bubble.Ball);
        if (ball is null)
        {
            _sprites.WarmBall(_bubble.Ball, () => MainThread.BeginInvokeOnMainThread(InvalidateSurface));
            return;
        }
        if (!ReferenceEquals(ball, _ballBitmap))
        {
            _ballImage?.Dispose();
            _ballImage = SKImage.FromBitmap(ball);
            _ballBitmap = ball;
        }
        if (_ballImage is null) return;
        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(alpha * 255)) };
        c.DrawImage(_ballImage, new SKRect(centreX - half, centreY - half, centreX + half, centreY + half), new SKSamplingOptions(SKFilterMode.Nearest), paint);
    }

    // ── Emotions ─────────────────────────────────────────────────────────────

    private void DrawEmotion(SKCanvas c)
    {
        if (_emotion is null) return;
        var t = (int)(_clock.ElapsedMilliseconds - _emotionStart);
        if (t < 0 || t > EmotionMs) return;
        var name = _emotion switch
        {
            "note" => t / 260 % 2 == 0 ? "note_1" : "note_2",
            "dots" => $"dots_{Math.Min(2, t / 480) + 1}",
            "smile" => t / 320 % 2 == 0 ? "smile_open" : "smile_closed",
            _ => _emotion,
        };
        var fadeIn = Math.Clamp(t / 160f, 0f, 1f);
        var fadeOut = Math.Clamp((EmotionMs - t) / 260f, 0f, 1f);
        var alpha = Math.Min(fadeIn, fadeOut);
        // A small pop on arrival; the heart also grows a little.
        var scale = (0.8f + 0.2f * fadeIn) * (_emotion == "heart" ? _emotionScale * (0.7f + 0.3f * Math.Clamp(t / 600f, 0f, 1f)) : 1f);
        var half = 128f * scale;
        Picture(c, $"rotomphone/shell/emo_{name}.png", new SKRect(664f - half, 1057f - half, 664f + half, 1057f + half), alpha);
    }

    /// <summary>The emotions a nature tends to show; each tap picks one at random.</summary>
    private static string[] EmotionsFor(int nature) => nature switch
    {
        0 or 12 => ["exclamation", "dots"],              // Hardy, Serious
        1 or 6 => ["dots", "heart"],                     // Lonely, Docile
        2 or 3 => ["angry", "exclamation"],              // Brave, Adamant
        19 => ["angry", "exclamation", "question"],      // Rash
        4 or 22 => ["angry", "smile"],                   // Naughty, Sassy
        5 => ["exclamation", "dots"],                    // Bold
        7 => ["zzz", "dots", "note"],                    // Relaxed
        9 => ["zzz", "dots"],                            // Lax
        17 => ["dots", "zzz"],                           // Quiet
        8 or 24 => ["smile", "note", "question"],        // Impish, Quirky
        10 => ["exclamation", "question", "dots"],       // Timid
        11 => ["exclamation", "note", "smile"],          // Hasty
        13 => ["smile", "note"],                         // Jolly
        14 => ["question", "smile", "note"],             // Naive
        15 or 23 => ["dots", "question"],                // Modest, Careful
        16 => ["smile", "heart"],                        // Mild
        18 => ["heart", "dots", "question"],             // Bashful
        20 => ["zzz", "dots", "heart"],                  // Calm
        21 => ["heart", "smile"],                        // Gentle
        _ => ["dots", "smile"],
    };

    /// <summary>Chooses the emotion of the shown Pokémon from its nature, its friendship and the hour, then plays it.</summary>
    private void ShowEmotion()
    {
        var entry = _entry;
        if (entry is null) return;
        _ = Task.Run(() =>
        {
            var nature = -1;
            var friendship = 0;
            try
            {
                var pk = EntityBytes.Parse(entry, _bank.GetData(entry.Id));
                if (pk is not null)
                {
                    nature = (int)pk.Nature;
                    friendship = pk.CurrentFriendship;
                }
            }
            catch (Exception error)
            {
                AppLog.Warn("home", $"Could not read the nature: {error.Message}");
            }
            var pool = new List<string>(EmotionsFor(nature));
            if (friendship >= 200) pool.Add("heart");
            var hour = DateTime.Now.Hour;
            if (hour >= 22 || hour < 6) { pool.Add("zzz"); pool.Add("zzz"); }
            var pick = pool[_random.Next(pool.Count)];
            var heart = 0.8f + Math.Clamp(friendship, 0, 255) / 255f * 0.35f;
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_entry?.Id != entry.Id) return;
                _emotion = pick;
                _emotionScale = heart;
                _emotionStart = _clock.ElapsedMilliseconds;
                StartFast();
            });
        });
    }

    // ── Animation clock (runs only while something moves) ────────────────────

    private void StartFast()
    {
        _fast ??= Dispatcher.CreateTimer();
        _fast.Interval = TimeSpan.FromMilliseconds(33);
        _fast.Tick -= OnFast;
        _fast.Tick += OnFast;
        if (!_fast.IsRunning) _fast.Start();
        InvalidateSurface();
    }

    private void OnFast(object? sender, EventArgs e)
    {
        var now = _clock.ElapsedMilliseconds;
        var active = false;

        var shown = _bubbleUntil > now;
        if (shown)
        {
            if (now >= _nextMouthToggle) { _mouthOpen = !_mouthOpen; _nextMouthToggle = now + 150; MouthChanged?.Invoke(_mouthOpen); }
        }
        else if (_mouthOpen) { _mouthOpen = false; MouthChanged?.Invoke(false); }
        var target = shown ? 1f : 0f;
        if (Math.Abs(_bubbleAlpha - target) > 0.001f)
            _bubbleAlpha = target > _bubbleAlpha ? Math.Min(1f, _bubbleAlpha + 0.12f) : Math.Max(0f, _bubbleAlpha - 0.08f);
        if (shown || _bubbleAlpha > 0.001f) active = true;

        if (_emotion is not null)
        {
            if (now - _emotionStart > EmotionMs) _emotion = null;
            else active = true;
        }

        InvalidateSurface();
        if (!active) _fast?.Stop();
    }

    // ── Touch ────────────────────────────────────────────────────────────────

    private Target HitTest(SKPoint point)
    {
        var k = CanvasSize.Width / DesignW;
        if (k <= 0) return Target.None;
        var x = point.X / k;
        var yTop = point.Y / k;
        var yBottom = DesignH - (CanvasSize.Height - point.Y) / k;
        // The yellow bubble: a tap on it makes it go away.
        if (_bubbleAlpha > 0.3f && _bubbleUntil > _clock.ElapsedMilliseconds && x >= 28f && x <= 481f && yTop >= 560f && yTop <= 860f) return Target.Bubble;
        if (x >= 290f && x <= 797f && yTop >= 279f && yTop <= 390f) return Target.Profile;
        if (yTop >= 200f && yTop <= 520f)
        {
            if (x < 280f) return Target.LeftArm;
            if (x > 800f) return Target.RightArm;
        }
        if (!_pokeDest.IsEmpty && _pokeDest.Contains(x, yBottom)) return Target.Pokemon;
        // The picture may still be loading: the whole square of the Pokémon answers meanwhile.
        if (_entry is not null && yTop > 520f && PokemonBox.Contains(x, yBottom)) return Target.Pokemon;
        return Target.None;
    }

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        var dp = PixelsPerDp;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                _press = e.Location;
                _moved = false;
                _dragging = false;
                _holdFired = false;
                _target = HitTest(e.Location);
                if (_target == Target.Pokemon) StartHold();
                break;
            case SKTouchAction.Moved:
            {
                var dx = (e.Location.X - _press.X) / dp;
                var dy = (e.Location.Y - _press.Y) / dp;
                if (!_dragging && (Math.Abs(dx) > 10 || Math.Abs(dy) > 10))
                {
                    _moved = true;
                    _hold?.Stop();
                    if (Math.Abs(dx) > Math.Abs(dy))
                    {
                        _dragging = true;
                        DragBegan?.Invoke();
                    }
                }
                if (_dragging) DragMoved?.Invoke(dx);
                break;
            }
            case SKTouchAction.Released:
            {
                _hold?.Stop();
                if (_dragging)
                {
                    _dragging = false;
                    DragEnded?.Invoke((e.Location.X - _press.X) / dp);
                }
                else if (!_moved && !_holdFired) Tapped(_target);
                _target = Target.None;
                break;
            }
            case SKTouchAction.Cancelled:
                _hold?.Stop();
                if (_dragging)
                {
                    _dragging = false;
                    DragEnded?.Invoke(0);
                }
                _target = Target.None;
                break;
        }
    }

    private void StartHold()
    {
        _hold ??= Dispatcher.CreateTimer();
        _hold.Interval = TimeSpan.FromMilliseconds(HoldMs);
        _hold.IsRepeating = false;
        _hold.Tick -= OnHold;
        _hold.Tick += OnHold;
        _hold.Start();
    }

    private void OnHold(object? sender, EventArgs e)
    {
        _hold?.Stop();
        if (_target != Target.Pokemon || _moved || _entry is null) return;
        _holdFired = true;
        Buzz(HapticFeedbackType.LongPress);
        OpenSummary?.Invoke(_entry);
    }

    private static void Buzz(HapticFeedbackType kind)
    {
        try { HapticFeedback.Default.Perform(kind); } catch (Exception) { /* no vibrator */ }
    }

    private void Tapped(Target target)
    {
        switch (target)
        {
            case Target.Profile:
                OpenProfile?.Invoke();
                break;
            case Target.Bubble:
                _bubbleUntil = 0;
                StartFast();
                break;
            case Target.LeftArm:
                // Nothing yet.
                break;
            case Target.RightArm:
                ShowAnotherPokemon();
                break;
            case Target.Pokemon:
                Buzz(HapticFeedbackType.Click);
                if (_entry is not null && IPlatformApplication.Current?.Services.GetService<CryService>() is { } cries)
                {
                    var look = _entry.Info.Look;
                    _ = Task.Run(() => cries.PlayAsync(look));
                }
                ShowEmotion();
                ShowBubble();
                break;
        }
    }

    private void ShowAnotherPokemon()
    {
        var all = _bank.GetAll();
        if (all.Count < 2) return;
        BankEntry next;
        do { next = all[_random.Next(all.Count)]; } while (next.Id == _entry?.Id);
        _entry = next;
        _bubble = null;
        _emotion = null;
        Buzz(HapticFeedbackType.Click);
        if (_bubbleUntil > _clock.ElapsedMilliseconds) ShowBubble();
        InvalidateSurface();
    }

    // ── The yellow bubble ────────────────────────────────────────────────────

    private void ShowBubble()
    {
        if (_entry is null) return;
        var now = _clock.ElapsedMilliseconds;
        _bubbleUntil = now + BubbleMs;
        _nextMouthToggle = now;
        StartFast();
        if (_bubble is not null) return;
        var entry = _entry;
        _ = Task.Run(() => BuildBubble(entry)).ContinueWith(t =>
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_entry?.Id == entry.Id && t.Status == TaskStatus.RanToCompletion) _bubble = t.Result;
                InvalidateSurface();
            }));
    }

    private BubbleInfo BuildBubble(BankEntry entry)
    {
        var info = entry.Info;
        var strings = PKHeX.Core.GameInfo.GetStrings("fr");
        var species = info.Species > 0 && info.Species < strings.specieslist.Length ? strings.specieslist[info.Species] : "?";
        var nickname = !string.IsNullOrWhiteSpace(info.Nickname) ? info.Nickname : species;
        var gender = 2;
        var ball = 0;
        var description = "";
        try
        {
            var pk = EntityBytes.Parse(entry, _bank.GetData(entry.Id));
            if (pk is not null)
            {
                gender = pk.Gender;
                ball = pk.Ball;
                var place = PKHeX.Core.GameInfo.GetLocationName(false, (ushort)pk.MetLocation, pk.Format, pk.Generation, pk.Version) ?? "";
                var region = RotomOrigin.Region(pk.Version);
                var game = RotomOrigin.Game(pk.Version);
                var gameText = game.Contains("Pokémon") || game.StartsWith("Let's") || game.StartsWith("Légendes") ? game : $"Pokémon {game}";
                var text = "Rencontré";
                if (pk.MetDate is { } date) text += $" le {date.Day:00}/{date.Month:00}/{date.Year:0000}";
                if (place.Length > 0) text += $" au {place}";
                if (region.Length > 0) text += $" à {region}";
                description = $"{text} ({gameText})";
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("home", $"Could not read the origin of a Bank entry: {error.Message}");
        }
        return new BubbleInfo($"{info.Species:0000}", species, HabitatCatalog.TypesFor(info.Species, info.Form), nickname, info.Level, gender, info.Shiny, ball, description);
    }
}
