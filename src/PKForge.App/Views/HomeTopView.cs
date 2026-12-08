using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The Rotom at the top of the Accueil screen (Figma "Bare Profile Motisma"): the body with its white info screen,
/// the blinking eyes, the mouth, the trainer photo, the name, the title and a statistic that changes in turn.
/// Drawn in design units of the 1080-wide frame and scaled to the canvas width.
/// </summary>
public sealed class HomeTopView : SKCanvasView
{
    public const float DesignHeight = 540f;

    public static readonly string[] AssetNames =
    [
        "rotomphone/shell/rotom_top_body.png",
        "rotomphone/shell/rotom_eye_left_open.png", "rotomphone/shell/rotom_eye_left_closed.png",
        "rotomphone/shell/rotom_eye_right_open.png", "rotomphone/shell/rotom_eye_right_closed.png",
        "rotomphone/shell/rotom_mouth_closed.png", "rotomphone/shell/rotom_mouth_open.png",
        "rotomphone/trainers/trainer_default.png",
    ];

    private static readonly SKColor Ink = SKColor.Parse("#7a7b76");

    private readonly IBankService _bank;
    private readonly TrainerProfileStore _profiles;
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private readonly Random _random = new();

    private string _userName = "Dresseur";
    private string _title = "Dresseur";
    private string[] _stats = ["Banque vide"];
    private int _statIndex;
    private long _nextStat;
    private bool _eyesClosed;
    private long _nextBlink = 2500;
    private long _eyesReopen;

    public HomeTopView(IBankService bank, TrainerProfileStore profiles)
    {
        _bank = bank;
        _profiles = profiles;
        InputTransparent = true;
        PaintSurface += OnPaint;
    }

    /// <summary>True while Rotom speaks (the yellow bubble is shown).</summary>
    public bool MouthOpen
    {
        get => _mouthOpen;
        set
        {
            if (_mouthOpen == value) return;
            _mouthOpen = value;
            InvalidateSurface();
        }
    }

    private bool _mouthOpen;

    /// <summary>Reads the name and recounts the statistics. Called when the screen comes into view.</summary>
    public void Refresh()
    {
        try
        {
            _userName = TrainerIdentity.Name(_profiles);
            _title = TrainerIdentity.Title;
            var all = _bank.GetAll();
            _stats = all.Count == 0
                ? ["Banque vide"]
                :
                [
                    $"Pokémon : {all.Count}",
                    $"Chromatiques : {all.Count(e => e.Info.Shiny)}",
                    $"Espèces : {all.Select(e => e.Info.Species).Distinct().Count()}",
                    $"Boîtes : {_bank.BoxCount}",
                ];
            if (all.Count > 0) CountExtras(all);
        }
        catch (Exception error)
        {
            AppLog.Warn("home", $"Could not read the profile: {error.Message}");
        }
        _statIndex = _random.Next(Math.Max(1, _stats.Length));
        _nextStat = _clock.ElapsedMilliseconds + 3500;
        InvalidateSurface();
    }

    /// <summary>Counts ribbons, marks, Mega Evolutions and Gigantamax in the background (it reads every Pokémon), then adds them to the statistics.</summary>
    private void CountExtras(IReadOnlyList<BankEntry> all)
    {
        var entries = all.ToList();
        _ = Task.Run(() =>
        {
            int ribbons = 0, marks = 0, megas = 0, gmax = 0;
            var notes = SummaryNotes.Shared;
            foreach (var entry in entries)
            {
                try
                {
                    var pk = EntityBytes.Parse(entry, _bank.GetData(entry.Id));
                    if (pk is not null)
                        foreach (var r in PKHeX.Core.RibbonInfo.GetRibbonInfo(pk))
                        {
                            var has = r.HasRibbon || r.RibbonCount > 0;
                            if (!has) continue;
                            if (r.Name.StartsWith("RibbonMark", StringComparison.Ordinal)) marks++;
                            else ribbons++;
                        }
                }
                catch (Exception error)
                {
                    AppLog.Warn("home", $"Could not count the ribbons: {error.Message}");
                }
                var forms = notes.FormsOf(entry.Id);
                if (forms.Any(f => f.StartsWith("mega", StringComparison.Ordinal))) megas++;
                if (forms.Contains("gmax")) gmax++;
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _stats = [.. _stats.Take(4), $"Rubans : {ribbons}", $"Emblèmes : {marks}", $"Méga-Évolutions : {megas}", $"Gigamax : {gmax}"];
                InvalidateSurface();
            });
        });
    }

    /// <summary>Advances the blinking and the statistics. Called a few times a second, only while the screen is visible.</summary>
    public void Tick()
    {
        var now = _clock.ElapsedMilliseconds;
        var dirty = false;
        if (_eyesClosed && now >= _eyesReopen) { _eyesClosed = false; _nextBlink = now + 2500 + _random.Next(3000); dirty = true; }
        else if (!_eyesClosed && now >= _nextBlink) { _eyesClosed = true; _eyesReopen = now + 140; dirty = true; }
        if (now >= _nextStat)
        {
            if (_stats.Length > 1)
            {
                int next;
                do { next = _random.Next(_stats.Length); } while (next == _statIndex);
                _statIndex = next;
            }
            _nextStat = now + 3500;
            dirty = true;
        }
        if (dirty) InvalidateSurface();
    }

    private static void Draw(SKCanvas canvas, string name, SKRect dest)
    {
        var image = RotomAssets.Get(name);
        if (image is null) return;
        canvas.DrawImage(image, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
    }

    private static SKRect Half(float x, float y, string name)
    {
        var image = RotomAssets.Get(name);
        return image is null ? SKRect.Empty : new SKRect(x, y, x + image.Width / 2f, y + image.Height / 2f);
    }

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        var k = e.Info.Width / 1080f;
        canvas.Scale(k);

        // Body: the picture is 2x, 1095 x 362 design units, its bottom edge at y = 516.
        Draw(canvas, "rotomphone/shell/rotom_top_body.png", new SKRect(-7.5f, 154f, 1087.5f, 516f));

        var eyeSide = _eyesClosed ? "closed" : "open";
        var left = $"rotomphone/shell/rotom_eye_left_{eyeSide}.png";
        var right = $"rotomphone/shell/rotom_eye_right_{eyeSide}.png";
        Draw(canvas, left, Half(341f, 94f, left));
        Draw(canvas, right, Half(591f, 94f, right));
        if (MouthOpen)
        {
            const string open = "rotomphone/shell/rotom_mouth_open.png";
            Draw(canvas, open, Half(491f, 199f, open));
        }
        else
        {
            const string mouth = "rotomphone/shell/rotom_mouth_closed.png";
            Draw(canvas, mouth, Half(493.5f, 239.5f, mouth));
        }

        DrawAvatar(canvas);
        using var ink = new SKPaint { Color = Ink, IsAntialias = true };
        DrawFitted(canvas, _userName, 407f, 321.5f, 190f, 44f, 26f, ink);
        DrawFitted(canvas, _title, 450f, 370.5f, 220f, 26f, 18f, ink);
        DrawFitted(canvas, _stats[Math.Min(_statIndex, _stats.Length - 1)], 564f, 325.5f, 224f, 26f, 16f, ink);
    }

    /// <summary>Left-aligned text centred on a line; it shrinks down to a minimum size to fit the width.</summary>
    private static void DrawFitted(SKCanvas canvas, string text, float x, float centreY, float width, float size, float min, SKPaint paint)
    {
        using var font = new SKFont(RotomFont.Face, size) { Edging = SKFontEdging.Antialias, Subpixel = true };
        while (font.Size > min && font.MeasureText(text) > width) font.Size -= 1f;
        while (text.Length > 1 && font.MeasureText(text) > width) text = text[..^1];
        canvas.DrawText(text, x, centreY + font.Size * 0.35f, SKTextAlign.Left, font, paint);
    }

    private static void DrawAvatar(SKCanvas canvas)
    {
        var picture = RotomAssets.Get("rotomphone/trainers/trainer_default.png");
        var circle = new SKRect(302f, 290f, 392f, 380f);
        canvas.Save();
        using var clip = new SKPath();
        clip.AddOval(circle);
        canvas.ClipPath(clip, SKClipOperation.Intersect, true);
        using (var back = new SKPaint { Color = SKColor.Parse("#DFF7F6"), IsAntialias = true }) canvas.DrawRect(circle, back);
        if (picture is not null)
        {
            // The head of the trainer sprite fills the circle.
            var side = Math.Min(picture.Width, picture.Height * 0.85f);
            var src = new SKRect((picture.Width - side) / 2f, 0f, (picture.Width + side) / 2f, side);
            canvas.DrawImage(picture, src, circle, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        canvas.Restore();
        using var ring = new SKPaint { Color = SKColor.Parse("#91EBE9"), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5f };
        canvas.DrawOval(new SKRect(circle.Left + 2.5f, circle.Top + 2.5f, circle.Right - 2.5f, circle.Bottom - 2.5f), ring);
    }
}
