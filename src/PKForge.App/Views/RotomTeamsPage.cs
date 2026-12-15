using PKHeX.Core;
using PKForge.App.Services;
using PKForge.Domain;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The team builder, from the Figma frame "Ecran Equipe" (1080 design units wide): the list of saved teams as
/// framed portraits, and one team's screen with its six cards (moves or stats), its options menu and an edit mode.
/// </summary>
public sealed class RotomTeamsPage : ContentPage
{
    private const float DesignW = 1080f;
    private const float FrameW = 1050f;
    private const float FrameH = 511f;
    private const float ListTop = 250f;
    private const float ListStep = 528f;
    private const float CardLeft = 149f, CardW = 782f, CardH = 202f, CardTop = 790f, CardStep = 225f;
    private const int HoldMs = 550, DoubleMs = 300;

    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.None);
    private static readonly string[] StatLabels = ["PV", "Attaque", "Défense", "Atq. Spé", "Déf. Spé", "Vitesse"];

    private readonly IBankService _bank;
    private readonly ISpriteService _sprites;
    private readonly SKCanvasView _canvas;
    private readonly GameStrings _fr = GameInfo.GetStrings("fr");
    private readonly GameStrings _en = GameInfo.GetStrings("en");
    private readonly Dictionary<SKBitmap, SKImage> _images = [];

    private DexQuery _dexQuery = new();
    private MovesFilter _movesFilter = new();
    private List<TeamData> _teams = [];
    private TeamData? _work;       // the team open on its own screen (a working copy)
    private string _origin = "";   // what it looked like when last saved
    private bool _isNew, _stats, _edit, _menuOpen, _frameMode;
    private SKMatrix _toVirtual = SKMatrix.Identity, _toFrame = SKMatrix.Identity;

    private float _scale = 1f, _scroll, _viewH;
    private readonly List<(SKRect Rect, string Kind, int A, int B)> _hits = [];

    // Touch
    private bool _touching, _moved, _holdFired;
    private SKPoint _press;
    private float _pressScroll;
    private (string Kind, int A, int B) _target;
    private IDispatcherTimer? _holdTimer, _tapTimer;
    private (string Kind, int A, int B)? _pendingTap;
    private float _vel, _lastY;
    private long _lastT;
    private IDispatcherTimer? _flingTimer;
    private int _dragFrom = -1;
    private float _dragY;

    // Frame editor
    private (int Kind, int Index)? _sel;
    private readonly List<string> _hist = [];
    private int _histPos;
    private string _fmBase = "";
    private string _fmChoice = "";   // "", "frame", "trainer" or "logo": the picker drawn on the turned screen
    private float _pickScroll, _pickStart, _pickMax, _f = 1f;
    private readonly HashSet<string> _warmed = [];
    private readonly List<(SKRect Rect, string Name)> _tools = [];
    private readonly Dictionary<int, SKPoint> _pts = [];
    private int _gesture;            // 0 none, 1 button, 2 move, 3 scale, 4 rotate, 5 two fingers, 6 finished
    private string _toolDown = "";
    private bool _toolLong, _gMoved;
    private IDispatcherTimer? _toolTimer;
    private SKPoint _gLast, _gCentre;
    private float _gScale0, _gRot0, _gDist0, _gAngle0;
    private string _toast = "";

    public RotomTeamsPage(IBankService bank, ISpriteService sprites)
    {
        _bank = bank;
        _sprites = sprites;
        BackgroundColor = Color.FromArgb("#27D3E0");
        SafeAreaEdges = SafeAreaEdges.None;
        NavigationPage.SetHasNavigationBar(this, false);
        _canvas = new SKCanvasView { EnableTouchEvents = true };
        _canvas.PaintSurface += OnPaint;
        _canvas.Touch += OnTouch;
        Content = _canvas;
        _ = RotomAssets.WarmAsync(AssetNames()).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface));
        _ = RotomFont.WarmAsync().ContinueWith(_ => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface));
    }

    private static IEnumerable<string> AssetNames()
    {
        foreach (var n in new[] { "team_btn_blank", "team_card_main", "team_menu_window", "team_switch_ring", "team_frame_empty", "team_btn_rename", "team_btn_edit", "team_btn_showdown", "team_btn_save" })
            yield return $"rotomphone/team/{n}.png";
        foreach (var (id, _) in TeamStore.Frames) yield return $"rotomphone/team/team_frame_{id}.png";
        foreach (var (id, _) in TeamStore.Trainers) yield return $"rotomphone/team/team_trainer_{id}.png";
        foreach (var t in RotomAssets.TypeNames) yield return $"rotomphone/shell/home_type_{t}.png";
        yield return "rotomphone/shell/menu_close_button.png";
        yield return "rotomphone/team/team_ed_panel.webp";
        foreach (var n in new[] { "front", "back", "flip", "rotate", "person", "map", "logo", "undo", "redo", "save" }) yield return $"rotomphone/team/team_ed_{n}.png";
        yield return "rotomphone/team/team_grid_background.jpg";
        foreach (var n in new[] { "hp", "attack", "def", "attack_sp", "def_sp", "speed" }) yield return $"rotomphone/team/team_{n}.png";
        yield return "rotomphone/shell/icon_gender_male.png";
        yield return "rotomphone/shell/icon_gender_female.png";
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_work is null) _teams = TeamStore.Load();
        _canvas.InvalidateSurface();
    }

    protected override bool OnBackButtonPressed()
    {
        _ = BackAsync();
        return true;
    }

    private void Repaint() => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface);

    // ── Fonts and small drawing helpers ──────────────────────────────────────

    private static SKFont Font(float size, bool bold = true) =>
        new(RotomFont.Face, size) { Edging = SKFontEdging.Antialias, Subpixel = true, Embolden = bold };

    private static void Text(SKCanvas c, string text, float x, float centreY, float size, SKColor color, SKTextAlign align = SKTextAlign.Left, float maxW = 0f, bool bold = true)
    {
        if (string.IsNullOrEmpty(text)) return;
        using var font = Font(size, bold);
        if (maxW > 0f) while (size > 14f && font.MeasureText(text) > maxW) { size -= 1f; font.Size = size; }
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        var m = font.Metrics;
        c.DrawText(text, x, centreY - (m.Ascent + m.Descent) / 2f, align, font, paint);
    }

    private static void Img(SKCanvas c, string name, SKRect dest, float alpha = 1f)
    {
        if (RotomAssets.Get(name) is not { } image) return;
        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(255 * alpha)) };
        c.DrawImage(image, new SKRect(0, 0, image.Width, image.Height), dest, Smooth, paint);
    }

    private readonly Dictionary<int, SKImage> _art = new();
    private readonly HashSet<int> _artLoading = new();
    private readonly Dictionary<int, SKImage?> _items = new();
    private readonly HashSet<int> _itemsLoading = new();

    /// <summary>The Pokédex artwork of the Pokémon (downloaded once by the Pokédex, then kept), shrunk to a sensible size.</summary>
    private SKImage? Art(TeamMember m)
    {
        var id = m.ArtId > 0 ? m.ArtId : m.Species;
        var key = id * 2 + (m.Shiny ? 1 : 0);
        if (_art.TryGetValue(key, out var known)) return known;
        if (!_artLoading.Add(key)) return null;
        var shiny = m.Shiny;
        _ = Task.Run(async () =>
        {
            SKImage? loaded = null;
            try
            {
                if (await DexArt.GetAsync(id, shiny) is { } path)
                {
                    using var bitmap = SKBitmap.Decode(path);
                    if (bitmap is not null)
                    {
                        const int s = 512;
                        var fit = Math.Min(1f, Math.Min((float)s / bitmap.Width, (float)s / bitmap.Height));
                        var w = Math.Max(1, (int)(bitmap.Width * fit));
                        var h = Math.Max(1, (int)(bitmap.Height * fit));
                        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
                        if (surface is not null)
                        {
                            surface.Canvas.Clear(SKColors.Transparent);
                            using var full = SKImage.FromBitmap(bitmap);
                            surface.Canvas.DrawImage(full, new SKRect(0, 0, w, h), Smooth);
                            loaded = surface.Snapshot();
                        }
                    }
                }
            }
            catch (Exception error)
            {
                AppLog.Warn("team", $"Artwork {id} failed: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _artLoading.Remove(key);
                if (loaded is not null) _art[key] = loaded;
                _canvas.InvalidateSurface();
            });
        });
        return null;
    }

    /// <summary>The held item's little picture (from the item sprite set, downloaded once).</summary>
    private SKImage? ItemIcon(int item)
    {
        if (_items.TryGetValue(item, out var known)) return known;
        if (!_itemsLoading.Add(item)) return null;
        var name = item > 0 && item < _en.itemlist.Length ? _en.itemlist[item] : "";
        _ = Task.Run(async () =>
        {
            SKImage? loaded = null;
            try
            {
                if (await ItemArt.GetAsync(name) is { } path) loaded = SKImage.FromEncodedData(path);
            }
            catch (Exception error)
            {
                AppLog.Warn("team", $"Item {name} failed: {error.Message}");
            }
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _itemsLoading.Remove(item);
                if (loaded is not null) _items[item] = loaded;
                _canvas.InvalidateSurface();
            });
        });
        return null;
    }

    private SKImage? IconImage(SpriteLook look)
    {
        var bitmap = _sprites.GetSprite(look);
        if (bitmap is null) { _sprites.Warm(look, Repaint); return null; }
        if (_images.TryGetValue(bitmap, out var known)) return known;
        if (_images.Count > 60) _images.Clear();
        return _images[bitmap] = SKImage.FromBitmap(bitmap);
    }

    private void Hit(SKRect rect, string kind, int a = 0, int b = 0) => _hits.Add((rect, kind, a, b));

    // ── Painting ─────────────────────────────────────────────────────────────

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        float w = e.Info.Width, h = e.Info.Height;
        if (w <= 0 || h <= 0) return;
        _scale = w / DesignW;
        _viewH = h / _scale;
        _hits.Clear();

        c.Clear(SKColor.Parse("#27D3E0"));
        if (RotomAssets.Get("rotomphone/team/team_grid_background.jpg") is { } grid)
        {
            // Fill the screen with the picture (cropped, not stretched).
            var cover = Math.Max(w / grid.Width, h / grid.Height);
            var gw = grid.Width * cover;
            var gh = grid.Height * cover;
            c.DrawImage(grid, new SKRect(0, 0, grid.Width, grid.Height), new SKRect((w - gw) / 2f, 0f, (w + gw) / 2f, gh), Smooth, null);
        }
        c.Save();
        if (_work is not null && _frameMode)
        {
            // The screen is turned a quarter: the frame lies along the long side of the phone.
            c.Translate(w, 0f);
            c.RotateDegrees(90f);
        }
        c.Scale(_scale);
        _toVirtual = c.TotalMatrix.TryInvert(out var inverse) ? inverse : SKMatrix.Identity;
        if (_work is null) PaintList(c);
        else if (_frameMode) PaintFrameMode(c);
        else PaintTeam(c);
        if (_menuOpen && _work is not null && !_frameMode) PaintMenu(c);
        c.Restore();
    }

    private float MaxScroll() => Math.Max(0f, ListTop + (_teams.Count + 1) * ListStep + 200f - _viewH);

    private void PaintList(SKCanvas c)
    {
        _scroll = Math.Clamp(_scroll, 0f, MaxScroll());
        Text(c, "Équipe", 417f, 160f - _scroll, 56f, SKColors.White);
        for (var k = -1; k < _teams.Count; k++)
        {
            var top = ListTop + (k + 1) * ListStep - _scroll;
            if (_dragFrom >= 0 && k == _dragFrom) top = _dragY - FrameH / 2f - _scroll;
            if (top > _viewH || top + FrameH < 0f) continue;
            var rect = new SKRect(15f, top, 15f + FrameW, top + FrameH);
            if (k < 0)
            {
                Img(c, "rotomphone/team/team_frame_empty.png", rect);
                Hit(rect, "new");
                continue;
            }
            PaintFramed(c, _teams[k], rect, true);
            Hit(rect, "team", k);
        }
        var bw = 140f;
        var bh = 157f;
        var exit = new SKRect(DesignW / 2f - bw / 2f, _viewH - bh - 24f, DesignW / 2f + bw / 2f, _viewH - 24f);
        Img(c, "rotomphone/shell/menu_close_button.png", exit);
        Hit(exit, "exit");
    }

    private static void PlusSign(SKCanvas c, float x, float y, float size)
    {
        using var p = new SKPaint { Color = SKColors.White.WithAlpha(200), IsAntialias = true, StrokeWidth = 10f, StrokeCap = SKStrokeCap.Round };
        c.DrawLine(x - size / 2f, y, x + size / 2f, y, p);
        c.DrawLine(x, y - size / 2f, x, y + size / 2f, p);
    }

    private SKRect EditRect => _frameMode ? new SKRect(0f, 0f, FrameW, FrameH) : new SKRect(15f, 253f, 15f + FrameW, 253f + FrameH);
    private readonly List<(SKRect Rect, int Kind, int Index, float Rot)> _frameItems = [];
    private readonly Dictionary<string, SKImage?> _trainerImages = new();

    /// <summary>Drawing order of the frame: back to front. Kind 0 = a Pokémon (Index = its slot), 1 = the trainer, 2 = the game logo.</summary>
    private static IEnumerable<(int Kind, int Index)> DrawOrder(TeamData team)
    {
        var all = new List<(int Z, int Order, int Kind, int Index)>();
        for (var i = 0; i < 6; i++) if (team.Members[i] is { } m) all.Add((m.Place.Z, i + 1, 0, i));
        if (team.Trainer.Length > 0) all.Add((team.TrainerPlace.Z, 0, 1, 0));
        if (team.Logo.Length > 0) all.Add((team.LogoPlace.Z, -1, 2, 0));
        return all.OrderBy(x => x.Z).ThenBy(x => x.Order).Select(x => (x.Kind, x.Index));
    }

    private SKImage? LogoImage(TeamData team)
    {
        if (team.Logo.Length == 0) return null;
        var name = $"rotomphone/team/team_logo_{team.Logo}.webp";
        if (RotomAssets.Get(name) is { } known) return known;
        _ = RotomAssets.WarmAsync([name]).ContinueWith(_ => Repaint());
        return null;
    }

    private SKImage? TrainerImage(TeamData team)
    {
        if (team.Trainer.Length == 0) return null;
        var name = $"rotomphone/team/team_trainer_{team.Trainer}.png";
        if (RotomAssets.Get(name) is { } known) return known;
        _ = RotomAssets.WarmAsync([name]).ContinueWith(_ => Repaint());
        return null;
    }

    /// <summary>A team portrait: the region picture with the six Pokémon on it (and the name tab in the list).</summary>
    private void PaintFramed(SKCanvas c, TeamData team, SKRect rect, bool withName)
    {
        var frame = team.Frame.Length > 0 ? $"rotomphone/team/team_frame_{team.Frame}.png" : "rotomphone/team/team_frame_empty.png";
        Img(c, frame, rect);
        c.Save();
        c.ClipRoundRect(new SKRoundRect(new SKRect(rect.Left + 15f, rect.Top + 15f, rect.Right - 15f, rect.Bottom - 15f), 28f, 28f), SKClipOperation.Intersect, true);
        if (rect == EditRect) _frameItems.Clear();
        foreach (var item in DrawOrder(team))
        {
            var (image, place, baseSize, defX, defY) = item.Kind == 2
                ? (LogoImage(team), team.LogoPlace, 230f, 0.86f, 0.30f)
                : item.Kind == 1
                ? (TrainerImage(team), team.TrainerPlace, 420f, 0.1f, 0.97f)
                : (team.Members[item.Index] is { } mm ? Art(mm) : null, team.Members[item.Index]?.Place ?? new Placement(), item.Index % 3 == 1 ? 300f : 250f,
                    (120f + item.Index * (rect.Width - 240f) / 5f) / rect.Width, (rect.Height - 22f) / rect.Height);
            if (image is null) continue;
            var size = baseSize * place.S;
            var fit = Math.Min(size / image.Width, size / image.Height);
            var dw = image.Width * fit;
            var dh = image.Height * fit;
            var cx = rect.Left + (place.X >= 0f ? place.X : defX) * rect.Width;
            var bottom = rect.Top + (place.Y >= 0f ? place.Y : defY) * rect.Height;
            var dest = new SKRect(cx - dw / 2f, bottom - dh, cx + dw / 2f, bottom);
            c.Save();
            c.Translate(dest.MidX, dest.MidY);
            c.RotateDegrees(place.R);
            c.Scale(place.Flip ? -1f : 1f, 1f);
            c.DrawImage(image, new SKRect(0, 0, image.Width, image.Height), new SKRect(-dw / 2f, -dh / 2f, dw / 2f, dh / 2f), Smooth, null);
            c.Restore();
            if (rect == EditRect) _frameItems.Add((dest, item.Kind, item.Index, place.R));
        }
        c.Restore();
        // The blue outline always stays on top: the frame picture is drawn again, only on the border ring.
        using (var ring = new SKPath { FillType = SKPathFillType.EvenOdd })
        {
            ring.AddRoundRect(new SKRoundRect(rect, 44f, 44f));
            var inner = new SKRect(rect.Left + 17f, rect.Top + 17f, rect.Right - 17f, rect.Bottom - 17f);
            ring.AddRoundRect(new SKRoundRect(inner, 26f, 26f));
            c.Save();
            c.ClipPath(ring, SKClipOperation.Intersect, true);
            Img(c, frame, rect);
            c.Restore();
        }
        if (!withName) return;
        var tab = new SKRect(rect.Left + 4f, rect.Top + 2f, rect.Left + 260f, rect.Top + 56f);
        using var fill = new SKPaint { Color = SKColor.Parse("#1FB4D3"), IsAntialias = true };
        c.DrawRoundRect(tab, 18f, 18f, fill);
        Text(c, team.Name, tab.Left + 22f, tab.MidY, 28f, SKColors.White, SKTextAlign.Left, 212f);
    }

    // ── The frame editor ─────────────────────────────────────────────────────

    private static readonly (string Name, string Icon, float X, float Y, float W, float H)[] ToolLayout =
    [
        ("person", "person", 48f, 101f, 40f, 103f), ("map", "map", 180f, 101f, 95f, 84f), ("logo", "logo", 333f, 101f, 95f, 95f),
        ("flip", "flip", 78f, 281f, 95f, 85f), ("front", "front", 78f, 404f, 97f, 97f), ("back", "back", 78f, 544f, 95f, 102f), ("rotate", "rotate", 78f, 698f, 84f, 95f),
        ("save", "save", 198f, 809f, 80f, 80f), ("undo", "undo", 86f, 896f, 95f, 66f), ("redo", "redo", 310f, 896f, 95f, 66f),
    ];

    private static void Fit(SKCanvas c, string name, SKRect box, float alpha = 1f)
    {
        if (RotomAssets.Get(name) is not { } image) return;
        var k = Math.Min(box.Width / image.Width, box.Height / image.Height);
        var w = image.Width * k;
        var h = image.Height * k;
        using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(255 * alpha)) };
        c.DrawImage(image, new SKRect(0, 0, image.Width, image.Height), new SKRect(box.MidX - w / 2f, box.MidY - h / 2f, box.MidX + w / 2f, box.MidY + h / 2f), Smooth, paint);
    }

    private bool NeedsSelection(string tool) => tool is "flip" or "front" or "back" or "rotate";

    private void PaintFrameMode(SKCanvas c)
    {
        var team = _work!;
        var wv = _viewH;      // the long side, now horizontal
        var hv = DesignW;
        const float panelW = 417f, panelH = 958f;
        var panel = new SKRect(wv - panelW - 21f, (hv - panelH) / 2f, wv - 21f, (hv - panelH) / 2f + panelH);
        var fw = panel.Left - 35f - 18f;
        var f = fw / FrameW;
        _f = f;
        var fh = FrameH * f;
        var ox = 18f;
        var oy = (hv - fh) / 2f + 27f;
        c.Save();
        c.Translate(ox, oy);
        c.Scale(f);
        _toFrame = c.TotalMatrix.TryInvert(out var inverse) ? inverse : SKMatrix.Identity;
        PaintFramed(c, team, new SKRect(0f, 0f, FrameW, FrameH), false);
        PaintSelection(c);
        c.Restore();

        Img(c, "rotomphone/team/team_ed_panel.webp", panel);
        _tools.Clear();
        foreach (var t in ToolLayout)
        {
            var box = new SKRect(panel.Left + t.X - t.W / 2f, panel.Top + t.Y - t.H / 2f, panel.Left + t.X + t.W / 2f, panel.Top + t.Y + t.H / 2f);
            var enabled = NeedsSelection(t.Name) ? _sel is not null : t.Name == "undo" ? _histPos > 0 : t.Name != "redo" || _histPos < _hist.Count - 1;
            Fit(c, $"rotomphone/team/team_ed_{t.Icon}.png", box, enabled ? 1f : 0.4f);
            var hit = SKRect.Inflate(box, 16f, 16f);
            _tools.Add((hit, t.Name));
        }
        // The orange button leaves the editor.
        _tools.Add((new SKRect(panel.Left + 331f - 80f, panel.Top + 487f - 95f, panel.Left + 331f + 80f, panel.Top + 487f + 80f), "exit"));

        if (_toast.Length > 0)
        {
            var box = new SKRect(wv / 2f - 200f, 20f, wv / 2f + 200f, 90f);
            using var fill = new SKPaint { Color = SKColor.Parse("#1FB4D3"), IsAntialias = true };
            c.DrawRoundRect(box, 30f, 30f, fill);
            Text(c, _toast, box.MidX, box.MidY, 30f, SKColors.White, SKTextAlign.Center, 360f);
        }
        if (_fmChoice.Length > 0) PaintChoice(c, wv, hv);
    }

    /// <summary>The dashed square around the selected picture, with a dot on each corner (resize) and the edges to turn it.</summary>
    private void PaintSelection(SKCanvas c)
    {
        if (_sel is not { } sel) return;
        var found = _frameItems.FindIndex(i => i.Kind == sel.Kind && i.Index == sel.Index);
        if (found < 0) return;
        var it = _frameItems[found];
        var pad = 8f;
        var box = new SKRect(it.Rect.MidX - it.Rect.Width / 2f - pad, it.Rect.MidY - it.Rect.Height / 2f - pad, it.Rect.MidX + it.Rect.Width / 2f + pad, it.Rect.MidY + it.Rect.Height / 2f + pad);
        c.Save();
        c.Translate(it.Rect.MidX, it.Rect.MidY);
        c.RotateDegrees(it.Rot);
        c.Translate(-it.Rect.MidX, -it.Rect.MidY);
        using var dash = new SKPaint { Color = SKColors.White, IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f, PathEffect = SKPathEffect.CreateDash([14f, 9f], 0f) };
        c.DrawRect(box, dash);
        using var fill = new SKPaint { Color = SKColors.White, IsAntialias = true };
        using var ring = new SKPaint { Color = SKColor.Parse("#1FB4D3"), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f };
        var r = 8f;
        foreach (var (x, y) in new[] { (box.Left, box.Top), (box.Right, box.Top), (box.Left, box.Bottom), (box.Right, box.Bottom) })
        {
            c.DrawCircle(x, y, r, fill);
            c.DrawCircle(x, y, r, ring);
        }
        c.Restore();
    }

    private IEnumerable<(string Id, string Label, string Asset)> ChoiceItems()
    {
        switch (_fmChoice)
        {
            case "frame":
                foreach (var (id, label) in TeamStore.Frames) yield return (id, label, $"rotomphone/team/team_frame_{id}.png");
                break;
            case "trainer":
                yield return ("", "Aucun dresseur", "");
                foreach (var (id, label) in TeamStore.Trainers) yield return (id, label, $"rotomphone/team/team_trainer_{id}.png");
                break;
            default:
                yield return ("", "Aucun logo", "");
                foreach (var (id, label) in TeamStore.Logos) yield return (id, label, $"rotomphone/team/team_logo_{id}.webp");
                break;
        }
    }

    /// <summary>The region, trainer or logo choice: one long page of pictures in two rows, slid sideways with a finger.</summary>
    private void PaintChoice(SKCanvas c, float wv, float hv)
    {
        using (var dim = new SKPaint { Color = SKColors.Black.WithAlpha(160) }) c.DrawRect(0, 0, wv, hv, dim);
        // A tap on the dimmed screen does nothing (this full-screen hit sits under the pictures).
        _hits.Add((new SKRect(0, 0, wv, hv), "fm_block", 0, 0));
        var title = _fmChoice == "frame" ? "Choisis la région" : _fmChoice == "trainer" ? "Choisis le dresseur" : "Choisis le logo du jeu";
        Text(c, title, 60f, 62f, 40f, SKColors.White);
        var back = new SKRect(wv - 280f, 24f, wv - 40f, 100f);
        Img(c, "rotomphone/team/team_btn_blank.png", back);
        Text(c, "Fermer", back.MidX, back.MidY, 30f, SKColors.White, SKTextAlign.Center, 200f);
        Hit(back, "fm_cancel");

        var items = ChoiceItems().ToList();
        if (_warmed.Add(_fmChoice)) _ = RotomAssets.WarmAsync(items.Where(i => i.Asset.Length > 0).Select(i => i.Asset)).ContinueWith(_ => Repaint());
        float cellW = _fmChoice == "frame" ? 440f : _fmChoice == "trainer" ? 290f : 330f;
        float cellH = _fmChoice == "frame" ? 300f : _fmChoice == "trainer" ? 430f : 300f;
        const float top = 135f, gap = 16f, left = 60f;
        var columns = (items.Count + 1) / 2;
        _pickMax = Math.Max(0f, left + columns * (cellW + gap) + 44f - wv);
        _pickScroll = Math.Clamp(_pickScroll, 0f, _pickMax);
        for (var i = 0; i < items.Count; i++)
        {
            var x = left + i / 2 * (cellW + gap) - _pickScroll;
            if (x + cellW < 0f || x > wv) continue;
            var y = top + i % 2 * (cellH + gap);
            var cell = new SKRect(x, y, x + cellW, y + cellH);
            using (var box = new SKPaint { Color = SKColors.White.WithAlpha(45), IsAntialias = true }) c.DrawRoundRect(cell, 22f, 22f, box);
            var picture = new SKRect(cell.Left + 12f, cell.Top + 12f, cell.Right - 12f, cell.Bottom - 56f);
            if (items[i].Asset.Length == 0)
            {
                using var cross = new SKPaint { Color = SKColors.White.WithAlpha(200), IsAntialias = true, StrokeWidth = 10f, StrokeCap = SKStrokeCap.Round };
                c.DrawLine(picture.MidX - 40f, picture.MidY - 40f, picture.MidX + 40f, picture.MidY + 40f, cross);
                c.DrawLine(picture.MidX + 40f, picture.MidY - 40f, picture.MidX - 40f, picture.MidY + 40f, cross);
            }
            else Fit(c, items[i].Asset, picture);
            Text(c, items[i].Label, cell.MidX, cell.Bottom - 28f, 24f, SKColors.White, SKTextAlign.Center, cellW - 20f, false);
            _hits.Add((cell, "fm_pick", i, 0));
        }
    }

    private void PaintTeam(SKCanvas c)
    {
        var team = _work!;
        // Header: the name, and the options button (three lines).
        var nameRect = new SKRect(60f, 110f, 940f, 190f);
        Text(c, team.Name, DesignW / 2f, 150f, 44f, SKColors.White, SKTextAlign.Center, 760f);
        var opt = new SKRect(950f, 112f, 1050f, 188f);
        using (var bar = new SKPaint { Color = SKColors.White, IsAntialias = true, StrokeWidth = 8f, StrokeCap = SKStrokeCap.Round })
            for (var i = 0; i < 3; i++) c.DrawLine(972f, 128f + i * 22f, 1028f, 128f + i * 22f, bar);
        Hit(nameRect, "rename");
        Hit(opt, "options");

        var frame = new SKRect(15f, 253f, 15f + FrameW, 253f + FrameH);
        PaintFramed(c, team, frame, false);
        if (team.Frame.Length == 0) Hit(frame, "frame");

        for (var i = 0; i < 6; i++)
        {
            if (_dragFrom == i) continue;
            PaintCard(c, i, CardTop + i * CardStep);
        }
        if (_dragFrom >= 0) PaintCard(c, _dragFrom, _dragY - CardH / 2f);
        PaintBottom(c);
    }

    private void PaintCard(SKCanvas c, int i, float top)
    {
        var m = _work!.Members[i];
        var card = new SKRect(CardLeft, top, CardLeft + CardW, top + CardH);
        Img(c, "rotomphone/team/team_card_main.png", card);
        var ink = SKColor.Parse("#0E3B52");
        var white = SKColors.White;
        Text(c, (i + 1).ToString(), card.Left + 690f, card.Top + 150f, 90f, SKColors.White.WithAlpha(70));
        if (m is null)
        {
            PlusSign(c, card.Left + 38f, card.Top + 30f, 32f);
            Text(c, "Ajouter un Pokémon", card.Left + 77f, card.Top + 30f, 28f, white);
            Text(c, "Nature", card.Left + 87f, card.Top + 78f, 24f, white.WithAlpha(190), SKTextAlign.Left, 300f, false);
            Text(c, "Objet", card.Left + 60f, card.Top + 126f, 24f, white.WithAlpha(190), SKTextAlign.Left, 300f, false);
            for (var k = 0; k < 4; k++) Text(c, "Ajouter attaque", card.Left + 520f, card.Top + 30f + k * 48f, 22f, white.WithAlpha(190), SKTextAlign.Left, 240f, false);
            Hit(card, "pick", i);
            return;
        }
        Hit(card, "card", i);
        if (_edit) Hit(new SKRect(card.Left, card.Top - 10f, card.Left + 78f, card.Top + 70f), "pick", i);
        if (m.ArtId > 0)
        {
            // A form picked in the Pokédex (Mega, regional...): its own picture, since the box icon would show the base form.
            if (Art(m) is { } formArt)
            {
                var fit = Math.Min(70f / formArt.Width, 70f / formArt.Height);
                var fw = formArt.Width * fit;
                var fh = formArt.Height * fit;
                c.DrawImage(formArt, new SKRect(0, 0, formArt.Width, formArt.Height), new SKRect(card.Left + 41f - fw / 2f, card.Top + 25f - fh / 2f, card.Left + 41f + fw / 2f, card.Top + 25f + fh / 2f), Smooth, null);
            }
        }
        else if (IconImage(m.Look) is { } icon)
            c.DrawImage(icon, new SKRect(0, 0, icon.Width, icon.Height), new SKRect(card.Left + 6f, card.Top - 10f, card.Left + 76f, card.Top + 60f), new SKSamplingOptions(SKFilterMode.Nearest), null);
        var name = m.Nickname.Length > 0 ? m.Nickname : Name(_fr.specieslist, m.Species);
        Text(c, name, card.Left + 80f, card.Top + 28f, 28f, white, SKTextAlign.Left, 190f);
        if (_edit) Hit(new SKRect(card.Left + 70f, card.Top, card.Left + 330f, card.Top + 56f), "nick", i);

        // Gender and types, on the light tab.
        var ix = card.Left + 284f;
        if (m.Gender is 0 or 1)
        {
            if (TeamModelsHelp.IsDualGender(m.Species)) Hit(new SKRect(ix - 8f, card.Top + 4f, ix + 40f, card.Top + 52f), "gender", i);
            Img(c, m.Gender == 0 ? "rotomphone/shell/icon_gender_male.png" : "rotomphone/shell/icon_gender_female.png", new SKRect(ix, card.Top + 14f, ix + 28f, card.Top + 42f));
            ix += 36f;
        }
        foreach (var type in TypesOf(m).Take(2).Where(t => t >= 0 && t < RotomAssets.TypeNames.Length))
        {
            Img(c, $"rotomphone/shell/home_type_{RotomAssets.TypeNames[type]}.png", new SKRect(ix, card.Top + 12f, ix + 32f, card.Top + 44f));
            ix += 38f;
        }

        if (_stats) PaintStats(c, m, card, i);
        else PaintInfo(c, m, card, i, white);
    }

    private void PaintInfo(SKCanvas c, TeamMember m, SKRect card, int i, SKColor white)
    {
        var nature = m.Nature >= 0 ? Name(_fr.natures, m.Nature) : "Nature";
        var ability = m.Ability > 0 ? Name(_fr.abilitylist, m.Ability) : "Talent";
        Text(c, nature, card.Left + 38f, card.Top + 80f, 24f, white, SKTextAlign.Left, 150f, false);
        Text(c, ability, card.Left + 200f, card.Top + 80f, 22f, white.WithAlpha(220), SKTextAlign.Left, 250f, false);
        var item = m.Item > 0 ? Name(_fr.itemlist, m.Item) : "Objet";
        if (m.Item > 0 && ItemIcon(m.Item) is { } itemIcon)
            c.DrawImage(itemIcon, new SKRect(0, 0, itemIcon.Width, itemIcon.Height), new SKRect(card.Left + 24f, card.Top + 110f, card.Left + 68f, card.Top + 154f), new SKSamplingOptions(SKFilterMode.Nearest), null);
        else if (m.Item <= 0)
            using (var dot = new SKPaint { Color = SKColors.White.WithAlpha(110), IsAntialias = true }) c.DrawCircle(card.Left + 46f, card.Top + 132f, 9f, dot);
        Text(c, item, card.Left + 76f, card.Top + 132f, 24f, white, SKTextAlign.Left, 320f, false);
        if (_edit)
        {
            Hit(new SKRect(card.Left + 20f, card.Top + 56f, card.Left + 190f, card.Top + 104f), "nature", i);
            Hit(new SKRect(card.Left + 190f, card.Top + 56f, card.Left + 460f, card.Top + 104f), "ability", i);
            Hit(new SKRect(card.Left + 20f, card.Top + 104f, card.Left + 460f, card.Top + 156f), "item", i);
        }
        for (var k = 0; k < 4; k++)
        {
            var y = card.Top + 30f + k * 48f;
            if (k < m.Moves.Count)
            {
                var move = m.Moves[k];
                var moveType = move.Type >= 0 ? move.Type : TeamModelsHelp.MoveType(move.Id);
                if (moveType >= 0 && moveType < RotomAssets.TypeNames.Length)
                    Img(c, $"rotomphone/shell/home_type_{RotomAssets.TypeNames[moveType]}.png", new SKRect(card.Left + 480f, y - 15f, card.Left + 510f, y + 15f));
                Text(c, Name(_fr.movelist, move.Id), card.Left + 524f, y, 22f, white, SKTextAlign.Left, 230f, false);
            }
            else Text(c, "Ajouter attaque", card.Left + 524f, y, 22f, white.WithAlpha(170), SKTextAlign.Left, 230f, false);
            if (_edit) Hit(new SKRect(card.Left + 470f, y - 24f, card.Right - 10f, y + 24f), "move", i, k);
        }
    }

    private void PaintStats(SKCanvas c, TeamMember m, SKRect card, int slot)
    {
        var up = m.Nature >= 0 ? NatureFacts.Raised(m.Nature) : (int?)null;
        var down = m.Nature >= 0 ? NatureFacts.Lowered(m.Nature) : (int?)null;
        for (var s = 0; s < 6; s++)
        {
            var col = s < 3 ? 0 : 1;
            var row = s % 3;
            var x = card.Left + 30f + col * 365f;
            var y = card.Top + 80f + row * 44f;
            var label = up == s && down != s ? SKColor.Parse("#FFC9B8") : down == s && up != s ? SKColor.Parse("#B8DFFF") : SKColors.White;
            var iconName = new[] { "hp", "attack", "def", "attack_sp", "def_sp", "speed" }[s];
            if (RotomAssets.Get($"rotomphone/team/team_{iconName}.png") is { } statIcon)
            {
                var ih = 26f;
                var iw = Math.Min(40f, statIcon.Width * ih / statIcon.Height);
                c.DrawImage(statIcon, new SKRect(0, 0, statIcon.Width, statIcon.Height), new SKRect(x, y - ih / 2f, x + iw, y + ih / 2f), Smooth, null);
            }
            Text(c, StatLabels[s], x + 46f, y, 22f, label, SKTextAlign.Left, 100f, false);
            Text(c, $"EV {m.Evs[s]}", x + 150f, y, 22f, SKColors.White, SKTextAlign.Left, 96f, false);
            if (_edit)
            {
                Hit(new SKRect(x + 140f, y - 24f, x + 290f, y + 24f), "ev", slot, s);
                Hit(new SKRect(x + 290f, y - 24f, x + 365f, y + 24f), "iv", slot, s);
            }
            using var bar = new SKPaint { Color = SKColors.White.WithAlpha(90), IsAntialias = true };
            c.DrawRoundRect(new SKRect(x + 250f, y - 3f, x + 250f + 36f, y + 3f), 3f, 3f, bar);
            using var fill = new SKPaint { Color = SKColors.White, IsAntialias = true };
            c.DrawRoundRect(new SKRect(x + 250f, y - 3f, x + 250f + 36f * Math.Clamp(m.Evs[s] / 252f, 0f, 1f), y + 3f), 3f, 3f, fill);
            Text(c, $"IV {m.Ivs[s]}", x + 294f, y, 22f, SKColors.White, SKTextAlign.Left, 60f, false);
        }
    }

    private void PaintBottom(SKCanvas c)
    {
        var cy = _viewH - 119f;
        if (_edit)
        {
            var save = new SKRect(DesignW / 2f - 250f, cy - 50f, DesignW / 2f + 250f, cy + 50f);
            Img(c, "rotomphone/team/team_btn_save.png", save);
            Hit(save, "save");
            return;
        }
        var pill = new SKRect(172f, cy - 45f, 908f, cy + 45f);
        var left = new SKRect(pill.Left, pill.Top, DesignW / 2f + 40f, pill.Bottom);
        var right = new SKRect(DesignW / 2f - 40f, pill.Top, pill.Right, pill.Bottom);
        DrawPill(c, left, !_stats, "Attaque et Autre");
        DrawPill(c, right, _stats, "Stats");
        Hit(left, "tab_main");
        Hit(right, "tab_stats");
        var ring = new SKRect(DesignW / 2f - 82f, cy - 118f, DesignW / 2f + 82f, cy + 70f);
        Img(c, "rotomphone/team/team_switch_ring.png", ring);
        Hit(ring, "back");
    }

    private static void DrawPill(SKCanvas c, SKRect rect, bool selected, string label)
    {
        using var shadow = new SKPaint { Color = SKColors.Black.WithAlpha(50), IsAntialias = true };
        c.DrawRoundRect(new SKRect(rect.Left, rect.Top + 6f, rect.Right, rect.Bottom + 6f), 45f, 45f, shadow);
        using var edge = new SKPaint { Color = selected ? SKColors.White : SKColor.Parse("#A9BFCA"), IsAntialias = true };
        c.DrawRoundRect(rect, 45f, 45f, edge);
        using var fill = new SKPaint { Color = selected ? SKColor.Parse("#A6FFFF") : SKColor.Parse("#366680"), IsAntialias = true };
        c.DrawRoundRect(new SKRect(rect.Left + 6f, rect.Top + 6f, rect.Right - 6f, rect.Bottom - 6f), 39f, 39f, fill);
        var centre = rect.MidX + (label == "Stats" ? 40f : -40f);
        Text(c, label, centre, rect.MidY, 30f, selected ? SKColor.Parse("#2B5870") : SKColors.White, SKTextAlign.Center, 260f);
    }

    private void PaintMenu(SKCanvas c)
    {
        using (var dim = new SKPaint { Color = SKColors.Black.WithAlpha(60) }) c.DrawRect(0, 0, DesignW, _viewH, dim);
        var window = new SKRect(529f, 224f, 1080f, 224f + 620f);
        Img(c, "rotomphone/team/team_menu_window.png", window);
        _hits.Add((window, "menu_inside", 0, 0));
        var names = new[] { "rename", "edit", "blank", "showdown", "save" };
        for (var i = 0; i < 5; i++)
        {
            var r = new SKRect(556f, 250f + i * 112f, 1054f, 250f + i * 112f + 99f);
            Img(c, $"rotomphone/team/team_btn_{names[i]}.png", r);
            if (i == 2) Text(c, "Modifier le cadre", r.MidX, r.MidY, 38f, SKColors.White, SKTextAlign.Center, 400f);
            _hits.Add((r, "menu", i, 0));
        }
    }

    private static IEnumerable<int> TypesOf(TeamMember m)
    {
        if (m.Types.Count > 0) return m.Types.Distinct();
        if (m.Species >= 1 && m.Species <= DexCatalog.All.Count)
        {
            var line = DexCatalog.All[m.Species - 1];
            return line.Type1 == line.Type2 ? [line.Type1] : [line.Type1, line.Type2];
        }
        return [];
    }

    private static string Name(string[] list, int index) => index >= 0 && index < list.Length ? list[index] : "";

    // ── Touch ────────────────────────────────────────────────────────────────

    private (string Kind, int A, int B) HitAt(SKPoint px)
    {
        var p = _toVirtual.MapPoint(px);
        for (var i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].Rect.Contains(p)) return (_hits[i].Kind, _hits[i].A, _hits[i].B);
        return ("", 0, 0);
    }

    private void OnTouch(object? sender, SKTouchEventArgs args)
    {
        args.Handled = true;
        if (_work is not null && _frameMode && !_menuOpen && _fmChoice.Length == 0) { FrameEditTouch(args); return; }
        switch (args.ActionType)
        {
            case SKTouchAction.Pressed:
                _touching = true;
                _moved = false;
                _holdFired = false;
                _flingTimer?.Stop();
                _vel = 0f;
                _lastT = 0;
                _press = args.Location;
                _pressScroll = _scroll;
                _pickStart = _pickScroll;
                _target = HitAt(args.Location);
                if (!_menuOpen && (_target.Kind is "team" || CardOf(_target) >= 0)) StartHold();
                break;
            case SKTouchAction.Moved:
                if (!_touching) break;
                if (_dragFrom >= 0)
                {
                    _dragY = args.Location.Y / _scale + (_work is null ? _scroll : 0f);
                    _canvas.InvalidateSurface();
                    break;
                }
                var dy = args.Location.Y - _press.Y;
                if (!_moved && (Math.Abs(dy) > 16f * Math.Max(1f, _scale) || Math.Abs(args.Location.X - _press.X) > 40f))
                {
                    _moved = true;
                    _holdTimer?.Stop();
                }
                if (_moved && _frameMode && _fmChoice.Length > 0)
                {
                    var now = _toVirtual.MapPoint(args.Location);
                    var from = _toVirtual.MapPoint(_press);
                    _pickScroll = Math.Clamp(_pickStart - (now.X - from.X), 0f, _pickMax);
                    _canvas.InvalidateSurface();
                }
                else if (_moved && _work is null)
                {
                    var now = Environment.TickCount64;
                    var elapsed = Math.Max(1, now - _lastT);
                    if (_lastT > 0) _vel = (_lastY - args.Location.Y) / _scale / elapsed * 1000f;
                    _lastY = args.Location.Y;
                    _lastT = now;
                    _scroll = Math.Clamp(_pressScroll - dy / _scale, 0f, MaxScroll());
                    _canvas.InvalidateSurface();
                }
                break;
            case SKTouchAction.Released:
                _holdTimer?.Stop();
                _touching = false;
                if (_dragFrom >= 0) { Drop(); break; }
                if (_moved && _work is null && Environment.TickCount64 - _lastT < 90 && Math.Abs(_vel) > 150f) StartFling();
                if (_moved || _holdFired) break;
                Tapped(_target);
                break;
            case SKTouchAction.Cancelled:
                _holdTimer?.Stop();
                _touching = false;
                _dragFrom = -1;
                _canvas.InvalidateSurface();
                break;
        }
    }


    private Placement? PlaceOf((int Kind, int Index) f) => f.Kind switch
    {
        2 => _work is { Logo.Length: > 0 } ? _work.LogoPlace : null,
        1 => _work is { Trainer.Length: > 0 } ? _work.TrainerPlace : null,
        _ => _work?.Members[f.Index]?.Place,
    };

    private static SKPoint ToLocal(SKPoint p, SKRect r, float rot)
    {
        var dx = p.X - r.MidX;
        var dy = p.Y - r.MidY;
        var a = -rot * MathF.PI / 180f;
        return new SKPoint(dx * MathF.Cos(a) - dy * MathF.Sin(a), dx * MathF.Sin(a) + dy * MathF.Cos(a));
    }

    /// <summary>0 = not on the handles, 1 = a corner (resize), 2 = an edge of the dashed square (turn).</summary>
    private int HandleAt(SKPoint p, (SKRect Rect, int Kind, int Index, float Rot) it)
    {
        var l = ToLocal(p, it.Rect, it.Rot);
        var dx = MathF.Abs(l.X) - (it.Rect.Width / 2f + 8f);
        var dy = MathF.Abs(l.Y) - (it.Rect.Height / 2f + 8f);
        float outer = 44f / _f, inner = 14f / _f;
        var nearX = dx > -inner && dx < outer;
        var nearY = dy > -inner && dy < outer;
        if (nearX && nearY) return 1;
        if (nearX && dy <= 0f || nearY && dx <= 0f) return 2;
        return 0;
    }

    private bool InsideItem(SKPoint p, (SKRect Rect, int Kind, int Index, float Rot) it)
    {
        var l = ToLocal(p, it.Rect, it.Rot);
        return MathF.Abs(l.X) <= it.Rect.Width / 2f && MathF.Abs(l.Y) <= it.Rect.Height / 2f;
    }

    private static float AngleOf(SKPoint from, SKPoint to) => MathF.Atan2(to.Y - from.Y, to.X - from.X) * 180f / MathF.PI;

    private static float Wrap(float degrees)
    {
        degrees %= 360f;
        if (degrees < 0f) degrees += 360f;
        var snap = MathF.Round(degrees / 90f) * 90f;
        if (MathF.Abs(degrees - snap) < 3f) degrees = snap % 360f;
        return degrees;
    }

    /// <summary>A picture that was never moved gets its real spot, so it can be moved from there.</summary>
    private void Materialize((int Kind, int Index) f)
    {
        if (PlaceOf(f) is not { } place || place.X >= 0f && place.Y >= 0f) return;
        var i = _frameItems.FindIndex(x => x.Kind == f.Kind && x.Index == f.Index);
        if (i < 0) return;
        place.X = _frameItems[i].Rect.MidX / FrameW;
        place.Y = _frameItems[i].Rect.Bottom / FrameH;
    }

    private void FrameEditTouch(SKTouchEventArgs args)
    {
        var px = _toFrame.MapPoint(args.Location);
        var id = (int)args.Id;
        switch (args.ActionType)
        {
            case SKTouchAction.Pressed:
                _pts[id] = px;
                if (_gesture == 0)
                {
                    var v = _toVirtual.MapPoint(args.Location);
                    for (var i = _tools.Count - 1; i >= 0; i--)
                    {
                        if (!_tools[i].Rect.Contains(v)) continue;
                        _gesture = 1;
                        _toolDown = _tools[i].Name;
                        _toolLong = false;
                        if (_toolDown is "front" or "back" && _sel is not null)
                        {
                            _toolTimer ??= Dispatcher.CreateTimer();
                            _toolTimer.Interval = TimeSpan.FromMilliseconds(450);
                            _toolTimer.IsRepeating = false;
                            _toolTimer.Tick -= OnToolHold;
                            _toolTimer.Tick += OnToolHold;
                            _toolTimer.Start();
                        }
                        return;
                    }
                    _gMoved = false;
                    _gLast = px;
                    if (_sel is { } sel && PlaceOf(sel) is { } place)
                    {
                        var k = _frameItems.FindIndex(x => x.Kind == sel.Kind && x.Index == sel.Index);
                        if (k >= 0)
                        {
                            var it = _frameItems[k];
                            var handle = HandleAt(px, it);
                            var centre = new SKPoint(it.Rect.MidX, it.Rect.MidY);
                            _gCentre = centre;
                            if (handle == 1)
                            {
                                Materialize(sel);
                                _gesture = 3;
                                _gDist0 = Math.Max(1f, SKPoint.Distance(px, centre));
                                _gScale0 = place.S;
                                return;
                            }
                            if (handle == 2)
                            {
                                _gesture = 4;
                                _gAngle0 = AngleOf(centre, px);
                                _gRot0 = place.R;
                                return;
                            }
                        }
                    }
                    for (var i = _frameItems.Count - 1; i >= 0; i--)
                    {
                        if (!InsideItem(px, _frameItems[i])) continue;
                        _sel = (_frameItems[i].Kind, _frameItems[i].Index);
                        Materialize(_sel.Value);
                        _gesture = 2;
                        _canvas.InvalidateSurface();
                        return;
                    }
                    // Something outside the pictures: nothing stays selected.
                    _sel = null;
                    _gesture = 6;
                    _canvas.InvalidateSurface();
                    return;
                }
                if (_pts.Count == 2 && _gesture is 2 or 3 or 4 && _sel is { } pinched && PlaceOf(pinched) is { } pinchPlace)
                {
                    var pts = _pts.Values.ToArray();
                    _gesture = 5;
                    _gMoved = true;
                    _gDist0 = Math.Max(1f, SKPoint.Distance(pts[0], pts[1]));
                    _gAngle0 = AngleOf(pts[0], pts[1]);
                    _gScale0 = pinchPlace.S;
                    _gRot0 = pinchPlace.R;
                }
                return;
            case SKTouchAction.Moved:
                if (!_pts.ContainsKey(id)) return;
                _pts[id] = px;
                if (_gesture is < 2 or 6 || _sel is not { } cur || PlaceOf(cur) is not { } p) return;
                var index = _frameItems.FindIndex(x => x.Kind == cur.Kind && x.Index == cur.Index);
                if (index < 0) return;
                var middle = _gCentre;
                switch (_gesture)
                {
                    case 2:
                        if (!_gMoved && SKPoint.Distance(px, _gLast) < 6f) return;
                        _gMoved = true;
                        p.X = Math.Clamp(p.X + (px.X - _gLast.X) / FrameW, 0f, 1f);
                        p.Y = Math.Clamp(p.Y + (px.Y - _gLast.Y) / FrameH, 0.05f, 1.4f);
                        _gLast = px;
                        break;
                    case 3:
                        p.S = Math.Clamp(_gScale0 * SKPoint.Distance(px, middle) / _gDist0, 0.25f, 4f);
                        break;
                    case 4:
                        p.R = Wrap(_gRot0 + AngleOf(middle, px) - _gAngle0);
                        break;
                    case 5 when _pts.Count >= 2:
                        var fingers = _pts.Values.ToArray();
                        p.S = Math.Clamp(_gScale0 * SKPoint.Distance(fingers[0], fingers[1]) / _gDist0, 0.25f, 4f);
                        p.R = Wrap(_gRot0 + AngleOf(fingers[0], fingers[1]) - _gAngle0);
                        break;
                }
                _canvas.InvalidateSurface();
                return;
            case SKTouchAction.Released:
            case SKTouchAction.Cancelled:
                _pts.Remove(id);
                if (_gesture == 1)
                {
                    _toolTimer?.Stop();
                    var v = _toVirtual.MapPoint(args.Location);
                    var still = _tools.Any(t => t.Name == _toolDown && t.Rect.Contains(v));
                    var done = _toolLong;
                    var tool = _toolDown;
                    _gesture = 0;
                    _pts.Clear();
                    if (!done && still && args.ActionType == SKTouchAction.Released) RunTool(tool);
                    _canvas.InvalidateSurface();
                    return;
                }
                if (_pts.Count > 0)
                {
                    if (_gesture == 5) _gesture = 6;
                    return;
                }
                if (_gesture is >= 2 and <= 5) Record();
                _gesture = 0;
                _canvas.InvalidateSurface();
                return;
        }
    }

    private void OnToolHold(object? sender, EventArgs e)
    {
        _toolTimer?.Stop();
        if (_gesture != 1 || _sel is not { } sel) return;
        _toolLong = true;
        var order = DrawOrder(_work!).ToList();
        order.Remove(sel);
        if (_toolDown == "front") order.Add(sel); else order.Insert(0, sel);
        Reflow(order);
        Record();
        try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); } catch (Exception) { /* no vibrator */ }
        _canvas.InvalidateSurface();
    }

    private void Reflow(List<(int Kind, int Index)> order)
    {
        for (var i = 0; i < order.Count; i++)
            if (PlaceOf(order[i]) is { } place) place.Z = i;
    }

    /// <summary>One step forward or back among the other pictures.</summary>
    private void StepOrder((int Kind, int Index) f, int step)
    {
        if (_work is null) return;
        var order = DrawOrder(_work).ToList();
        var at = order.IndexOf(f);
        var to = Math.Clamp(at + step, 0, order.Count - 1);
        if (at < 0 || to == at) return;
        (order[at], order[to]) = (order[to], order[at]);
        Reflow(order);
    }

    private void RunTool(string tool)
    {
        if (_work is null) return;
        switch (tool)
        {
            case "person": OpenPicker("trainer"); return;
            case "map": OpenPicker("frame"); return;
            case "logo": OpenPicker("logo"); return;
            case "save": Commit(); _fmBase = _work.Snapshot(); Toast("Enregistré"); return;
            case "undo": MoveHistory(-1); return;
            case "redo": MoveHistory(1); return;
            case "exit": _ = ExitEditorAsync(); return;
        }
        if (_sel is not { } sel || PlaceOf(sel) is not { } place) return;
        Materialize(sel);
        switch (tool)
        {
            case "flip": place.Flip = !place.Flip; break;
            case "rotate": place.R = (place.R + 90f) % 360f; break;
            case "front": StepOrder(sel, 1); break;
            case "back": StepOrder(sel, -1); break;
        }
        Record();
    }

    /// <summary>A region, trainer or logo was chosen in the picker.</summary>
    private void PickFrameItem(int index)
    {
        if (_work is null) return;
        var items = ChoiceItems().ToList();
        if (index < 0 || index >= items.Count) return;
        var id = items[index].Id;
        switch (_fmChoice)
        {
            case "frame":
                _work.Frame = id;
                break;
            case "trainer":
                _work.Trainer = id;
                _work.TrainerPlace = new Placement { Z = DrawOrder(_work).Count() };
                _sel = id.Length > 0 ? (1, 0) : null;
                break;
            default:
                _work.Logo = id;
                _work.LogoPlace = new Placement { Z = DrawOrder(_work).Count() };
                _sel = id.Length > 0 ? (2, 0) : null;
                break;
        }
        _fmChoice = "";
        Record();
    }

    private void OpenPicker(string kind)
    {
        _fmChoice = kind;
        _pickScroll = 0f;
        _canvas.InvalidateSurface();
    }

    private void Toast(string text)
    {
        _toast = text;
        _canvas.InvalidateSurface();
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(1400), () =>
        {
            _toast = "";
            _canvas.InvalidateSurface();
        });
    }

    // ── Undo and redo: every finished change keeps a picture of the whole team ──

    private void EnterEditor(string choice = "")
    {
        if (_work is null) return;
        _frameMode = true;
        _fmChoice = choice;
        _pickScroll = 0f;
        _sel = null;
        _gesture = 0;
        _pts.Clear();
        _fmBase = _work.Snapshot();
        _hist.Clear();
        _hist.Add(_fmBase);
        _histPos = 0;
        _canvas.InvalidateSurface();
    }

    private void Record()
    {
        if (_work is null) return;
        var now = _work.Snapshot();
        if (_hist.Count > 0 && _hist[_histPos] == now) return;
        if (_hist.Count > _histPos + 1) _hist.RemoveRange(_histPos + 1, _hist.Count - _histPos - 1);
        _hist.Add(now);
        if (_hist.Count > 120) _hist.RemoveAt(0);
        _histPos = _hist.Count - 1;
    }

    private void MoveHistory(int step)
    {
        var to = _histPos + step;
        if (to < 0 || to >= _hist.Count) return;
        _histPos = to;
        _work = System.Text.Json.JsonSerializer.Deserialize<TeamData>(_hist[to]) ?? _work;
        if (_sel is { } s && PlaceOf(s) is null) _sel = null;
    }

    private async Task ExitEditorAsync()
    {
        if (_work is null) return;
        if (_work.Snapshot() == _fmBase) { _frameMode = false; _fmChoice = ""; _canvas.InvalidateSurface(); return; }
        var choice = await DisplayActionSheetAsync("Enregistrer les modifications du cadre ?", null, null, "Enregistrer et quitter", "Rester", "Quitter sans enregistrer");
        if (choice == "Enregistrer et quitter") Commit();
        else if (choice == "Quitter sans enregistrer") _work = System.Text.Json.JsonSerializer.Deserialize<TeamData>(_fmBase) ?? _work;
        else return;
        _frameMode = false;
        _fmChoice = "";
        _sel = null;
        _canvas.InvalidateSurface();
    }

    private void StartFling()
    {
        _flingTimer ??= Dispatcher.CreateTimer();
        _flingTimer.Interval = TimeSpan.FromMilliseconds(16);
        _flingTimer.Tick -= OnFling;
        _flingTimer.Tick += OnFling;
        _flingTimer.Start();
    }

    private void OnFling(object? sender, EventArgs e)
    {
        _scroll = Math.Clamp(_scroll + _vel * 0.016f, 0f, MaxScroll());
        _vel *= 0.95f;
        if (Math.Abs(_vel) < 25f || _scroll <= 0f || _scroll >= MaxScroll()) _flingTimer?.Stop();
        _canvas.InvalidateSurface();
    }

    /// <summary>The card a touch landed on (a card, or one of its edit-mode fields), or -1.</summary>
    private int CardOf((string Kind, int A, int B) hit) =>
        hit.Kind is "card" or "nick" or "nature" or "ability" or "item" or "move" or "ev" or "iv" or "gender" ? hit.A : -1;

    private void StartHold()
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
        if (!_touching || _moved) return;
        _holdFired = true;
        _pendingTap = null;
        if (_target.Kind == "team") { _dragFrom = _target.A; _dragY = _press.Y / _scale + _scroll; }
        else if (CardOf(_target) >= 0 && _work is not null)
        {
            _dragFrom = CardOf(_target);
            _dragY = _press.Y / _scale;
            try { HapticFeedback.Default.Perform(HapticFeedbackType.LongPress); } catch (Exception) { /* no vibrator */ }
        }
        _canvas.InvalidateSurface();
    }

    /// <summary>Drops the dragged team or card at the place under the finger.</summary>
    private void Drop()
    {
        var from = _dragFrom;
        _dragFrom = -1;
        if (_work is null)
        {
            // _dragY is a page position here (the first frame, the "+", sits at index -1).
            var to = Math.Clamp((int)MathF.Round((_dragY - FrameH / 2f - ListTop) / ListStep) - 1, 0, _teams.Count - 1);
            if (to != from && from >= 0 && from < _teams.Count)
            {
                var team = _teams[from];
                _teams.RemoveAt(from);
                _teams.Insert(to, team);
                TeamStore.Save(_teams);
            }
        }
        else
        {
            var to = Math.Clamp((int)MathF.Round((_dragY - CardH / 2f - CardTop) / CardStep), 0, 5);
            if (to != from && _edit)
                (_work.Members[from], _work.Members[to]) = (_work.Members[to], _work.Members[from]);
            else if (to != from)
            {
                var member = _work.Members[from];
                _work.Members.RemoveAt(from);
                _work.Members.Insert(to, member);
            }
        }
        _canvas.InvalidateSurface();
    }

    private void Tapped((string Kind, int A, int B) hit)
    {
        // Menu and buttons act at once; teams and cards wait to see if a second tap comes (delete).
        if (hit.Kind is "team" or "card" && !_menuOpen)
        {
            if (_pendingTap is { } p && p.Kind == hit.Kind && p.A == hit.A)
            {
                _tapTimer?.Stop();
                _pendingTap = null;
                _ = DeleteAsync(hit);
                return;
            }
            _pendingTap = hit;
            _tapTimer ??= Dispatcher.CreateTimer();
            _tapTimer.Interval = TimeSpan.FromMilliseconds(DoubleMs);
            _tapTimer.IsRepeating = false;
            _tapTimer.Tick -= OnTapTimer;
            _tapTimer.Tick += OnTapTimer;
            _tapTimer.Start();
            return;
        }
        _ = ActAsync(hit);
    }

    private void OnTapTimer(object? sender, EventArgs e)
    {
        _tapTimer?.Stop();
        if (_pendingTap is { } p) { _pendingTap = null; _ = ActAsync(p); }
    }

    private async Task ActAsync((string Kind, int A, int B) hit)
    {
        if (_menuOpen)
        {
            if (hit.Kind == "menu") { _menuOpen = false; await MenuAsync(hit.A); }
            else if (hit.Kind != "menu_inside") _menuOpen = false;
            _canvas.InvalidateSurface();
            return;
        }
        switch (hit.Kind)
        {
            case "exit": await Navigation.PopAsync(); break;
            case "new": NewTeam(); break;
            case "team": Open(_teams[hit.A].Clone(), false); break;
            case "back": await BackAsync(); break;
            case "save": await SaveAsync(); break;
            case "options": _menuOpen = true; break;
            case "rename": await RenameAsync(); break;
            case "tab_main": _stats = false; break;
            case "tab_stats": _stats = true; break;
            case "frame": EnterEditor("frame"); break;
            case "fm_cancel": _fmChoice = ""; break;
            case "fm_pick": PickFrameItem(hit.A); break;
            case "pick": await PickAsync(hit.A); break;
            case "ev": await EditStatAsync(hit.A, hit.B, true); break;
            case "iv": await EditStatAsync(hit.A, hit.B, false); break;
            case "gender":
                if (_work?.Members[hit.A] is { } gm && gm.Gender is 0 or 1) gm.Gender = 1 - gm.Gender;
                break;
            case "card" when _edit: break;
            case "nick": await EditTextAsync(hit.A, "Surnom", ""); break;
            case "nature": await EditTextAsync(hit.A, "Nature", ""); break;
            case "ability": await EditTextAsync(hit.A, "Talent", ""); break;
            case "item": await EditTextAsync(hit.A, "Objet", ""); break;
            case "move": await EditTextAsync(hit.A, "Attaque", "", hit.B); break;
        }
        _canvas.InvalidateSurface();
    }

    // ── Actions ──────────────────────────────────────────────────────────────

    private void Open(TeamData team, bool isNew)
    {
        _work = team;
        _dexQuery = new DexQuery();
        _movesFilter = new MovesFilter();
        _origin = isNew ? "" : team.Snapshot();
        _isNew = isNew;
        _edit = isNew;
        _stats = false;
        _menuOpen = false;
        _canvas.InvalidateSurface();
    }

    private void NewTeam() => Open(new TeamData(), true);

    private bool Changed => _work is not null && _work.Snapshot() != _origin;

    private async Task BackAsync()
    {
        if (_menuOpen) { _menuOpen = false; _canvas.InvalidateSurface(); return; }
        if (_frameMode) { if (_fmChoice.Length > 0) { _fmChoice = ""; _canvas.InvalidateSurface(); } else await ExitEditorAsync(); return; }
        if (_work is null) { await Navigation.PopAsync(); return; }
        if (Changed)
        {
            var choice = await DisplayActionSheetAsync("Enregistrer les modifications ?", null, null, "Oui", "Non", "Annuler les modifications");
            if (choice == "Oui") Commit();
            else if (choice == "Non" || choice is null) return;
            // "Annuler les modifications": the team goes back to how it was saved.
        }
        _work = null;
        _edit = false;
        _canvas.InvalidateSurface();
    }

    private async Task SaveAsync()
    {
        if (_work is null) return;
        var choice = await DisplayActionSheetAsync("Enregistrer les modifications ?", null, null, "Oui", "Non", "Annuler les modifications");
        if (choice == "Oui") { Commit(); _edit = false; }
        else if (choice == "Annuler les modifications")
        {
            if (_isNew) { _work = null; }
            else _work = _teams.First(t => t.Id == _work.Id).Clone();
            _edit = false;
            _origin = _work?.Snapshot() ?? "";
        }
    }

    private void Commit()
    {
        if (_work is null) return;
        var i = _teams.FindIndex(t => t.Id == _work.Id);
        if (i >= 0) _teams[i] = _work.Clone(); else _teams.Insert(0, _work.Clone());
        TeamStore.Save(_teams);
        _origin = _work.Snapshot();
        _isNew = false;
    }

    private async Task DeleteAsync((string Kind, int A, int B) hit)
    {
        if (hit.Kind == "team")
        {
            if (hit.A < 0 || hit.A >= _teams.Count) return;
            if (!await DisplayAlertAsync("Supprimer l'équipe", $"Supprimer « {_teams[hit.A].Name} » ?", "Supprimer", "Annuler")) return;
            _teams.RemoveAt(hit.A);
            TeamStore.Save(_teams);
        }
        else if (_work is not null && _work.Members[hit.A] is not null)
        {
            if (!await DisplayAlertAsync("Retirer le Pokémon", "Retirer ce Pokémon de l'équipe ?", "Retirer", "Annuler")) return;
            _work.Members[hit.A] = null;
        }
        _canvas.InvalidateSurface();
    }

    private async Task MenuAsync(int index)
    {
        if (_work is null) return;
        switch (index)
        {
            case 0:
                await RenameAsync();
                break;
            case 1:
                _edit = !_edit;
                break;
            case 2:
                EnterEditor();
                break;
            case 3:
                var way = await DisplayActionSheetAsync("Showdown", "Annuler", null, "Exporter (copier le texte)", "Importer (coller le texte)", "Ajouter depuis les boîtes");
                if (way is not null && way.StartsWith("Exporter", StringComparison.Ordinal))
                {
                    await Clipboard.Default.SetTextAsync(TeamShowdown.Export(_work));
                    await DisplayAlertAsync("Showdown", "L'équipe est copiée : colle-la dans Pokémon Showdown.", "OK");
                }
                else if (way is not null && way.StartsWith("Importer", StringComparison.Ordinal))
                {
                    var pasted = await Clipboard.Default.GetTextAsync();
                    var text = await DisplayPromptAsync("Importer", "Colle le texte Showdown :", "OK", "Annuler", initialValue: pasted ?? "", maxLength: 6000);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        var read = TeamShowdown.Import(text, _work);
                        await DisplayAlertAsync("Showdown", read == 0 ? "Aucun Pokémon reconnu (noms en anglais attendus)." : $"{read} Pokémon importé(s).", "OK");
                    }
                }
                else if (way is not null && way.StartsWith("Ajouter", StringComparison.Ordinal))
                {
                    var free = Array.FindIndex(_work.Members.ToArray(), m => m is null);
                    if (free >= 0) await PickAsync(free);
                }
                break;
            case 4:
                await SaveAsync();
                break;
        }
    }

    /// <summary>Edit mode, Stats view: tap an EV or IV number to type a new one.</summary>
    private async Task EditStatAsync(int slot, int stat, bool ev)
    {
        if (_work?.Members[slot] is not { } m) return;
        var values = ev ? m.Evs : m.Ivs;
        var max = ev ? 252 : 31;
        var others = ev ? m.Evs.Where((_, i) => i != stat).Sum() : 0;
        var text = await DisplayPromptAsync($"{(ev ? "EV" : "IV")} · {StatLabels[stat]}", ev ? "0 à 252 (510 au total)" : "0 à 31", "OK", "Annuler", initialValue: values[stat].ToString(), maxLength: 3, keyboard: Keyboard.Numeric);
        if (!int.TryParse(text, out var value)) return;
        value = Math.Clamp(value, 0, max);
        if (ev) value = Math.Min(value, Math.Max(0, 510 - others));
        values[stat] = value;
    }

    private async Task RenameAsync()
    {
        if (_work is null) return;
        var name = await DisplayPromptAsync("Renommer l'équipe", "Nom de l'équipe :", "OK", "Annuler", initialValue: _work.Name, maxLength: 24);
        if (!string.IsNullOrWhiteSpace(name)) _work.Name = name.Trim();
        _canvas.InvalidateSurface();
    }

    private async Task PickAsync(int slot)
    {
        if (_work is null) return;
        var picker = new TeamDexPickPage(_bank, _sprites, (card, entry) =>
        {
            if (card is not null) FillFromCard(slot, card);
            else if (entry is not null) _ = FillAsync(slot, entry);
        }, _dexQuery);
        await Navigation.PushAsync(picker);
    }

    /// <summary>A form chosen in the Pokédex: the team gets a line with its species, form picture and types (nothing else is known yet).</summary>
    private void FillFromCard(int slot, DexCard card)
    {
        if (_work is null) return;
        _work.Members[slot] = new TeamMember
        {
            Species = card.Line.Number,
            Gender = TeamModelsHelp.RandomGender(card.Line.Number),
            ArtId = card.PokemonId == card.Line.Number ? 0 : card.PokemonId,
            Types = card.Type1 == card.Type2 ? new List<int> { card.Type1 } : new List<int> { card.Type1, card.Type2 },
        };
        Repaint();
    }

    private async Task FillAsync(int slot, BankEntry entry)
    {
        if (_work is null) return;
        try
        {
            var services = IPlatformApplication.Current!.Services;
            var engine = services.GetRequiredService<ISaveEngine>();
            var summaries = services.GetRequiredService<IMonSummaryService>();
            var summary = await SummaryLoaders.FromBank(_bank, engine, summaries, entry, false);
            _work.Members[slot] = summary is null
                ? new TeamMember { Species = entry.Info.Species, Form = entry.Info.Form, Shiny = entry.Info.Shiny, Nickname = entry.Info.Nickname }
                : TeamMember.From(summary);
        }
        catch (Exception)
        {
            _work.Members[slot] = new TeamMember { Species = entry.Info.Species, Form = entry.Info.Form, Shiny = entry.Info.Shiny, Nickname = entry.Info.Nickname };
        }
        Repaint();
    }

    /// <summary>The names of a list in alphabetical order (accents ignored), without the empty entries.</summary>
    private static IReadOnlyList<(int Id, string Name)> Named(string[] list) =>
        list.Select((name, id) => (id, name)).Where(x => x.id > 0 && x.name.Length > 0 && x.name != "???" && x.name != "-----")
            .OrderBy(x => x.name, StringComparer.Create(new System.Globalization.CultureInfo("fr-FR"), true)).ToList();

    /// <summary>A nature with the stat it raises and the one it lowers.</summary>
    private string NatureLabel(int nature)
    {
        string[] shortNames = ["PV", "Atq", "Déf", "Atq. Spé", "Déf. Spé", "Vit"];
        var up = NatureFacts.Raised(nature);
        var down = NatureFacts.Lowered(nature);
        var name = Name(_fr.natures, nature);
        return up is { } u && down is { } d ? $"{name}  (+{shortNames[u]}  −{shortNames[d]})" : $"{name}  (neutre)";
    }

    /// <summary>Edit mode: a search page where the closest names show as you type.</summary>
    private async Task EditTextAsync(int slot, string what, string _, int move = 0)
    {
        if (_work?.Members[slot] is not { } m) return;
        if (what == "Surnom")
        {
            var text = await DisplayPromptAsync("Surnom", "Surnom du Pokémon :", "OK", "Annuler", initialValue: m.Nickname, maxLength: 12);
            if (text is not null) m.Nickname = text.Trim();
            return;
        }
        if (what == "Attaque")
        {
            // The same screen as the Pokédex "Capacités apprises": by game generation and way of learning.
            var artId = m.ArtId > 0 ? m.ArtId : m.Species;
            var name = Name(_fr.specieslist, m.Species);
            await Navigation.PushAsync(new PokedexMovesPage(artId, name, m.Species, null, id =>
            {
                var entry = new TeamMove { Id = id, Type = TeamModelsHelp.MoveType(id) };
                if (move < m.Moves.Count) m.Moves[move] = entry; else m.Moves.Add(entry);
                Repaint();
            }, _movesFilter));
            return;
        }
        IReadOnlyList<(int Id, string Name)> items;
        IReadOnlyList<(int Id, string Name)> suggested = [];
        switch (what)
        {
            case "Nature": items = _fr.natures.Select((n, i) => (Id: i, Name: NatureLabel(i))).OrderBy(x => x.Name, StringComparer.Create(new System.Globalization.CultureInfo("fr-FR"), true)).ToList(); break;
            case "Talent":
                var line = m.Species >= 1 && m.Species <= DexCatalog.All.Count ? DexCatalog.All[m.Species - 1] : null;
                var abilities = line is null ? Array.Empty<int>() : line.Abilities.Append(line.Hidden).ToArray();
                // Only the talents this Pokémon can have.
                items = abilities.Where(a => a > 0 && a < _fr.abilitylist.Length).Distinct().Select(a => (a, _fr.abilitylist[a])).ToList();
                break;
            case "Objet": items = Named(_fr.itemlist); break;
            default: items = Named(_fr.movelist); break;
        }
        var page = new TeamSearchPage(what, items, suggested, id =>
        {
            switch (what)
            {
                case "Nature": m.Nature = id; break;
                case "Talent": m.Ability = id; break;
                case "Objet": m.Item = id; break;
                default:
                    var type = TeamModelsHelp.MoveType(id);
                    var entry = new TeamMove { Id = id, Type = type };
                    if (move < m.Moves.Count) m.Moves[move] = entry; else m.Moves.Add(entry);
                    break;
            }
            Repaint();
        });
        await Navigation.PushAsync(page);
    }
}
