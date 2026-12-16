using Microsoft.Maui.Controls.Shapes;
using PKForge.App.Services;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The Pokéwalker screen, from the Figma frame "Pokéwalker" (1080 x 2400): the device drawn in the middle of the screen and the
/// bottom bar with add, sort, back, edit and copy. The device is drawn in code from the shapes of the design.
/// </summary>
public sealed class PokewalkerPage : ContentPage
{
    private const float W = 1080f, H = 2400f;
    private readonly SKCanvasView _canvas = new() { EnableTouchEvents = true };
    private readonly byte[] _pixels = new byte[PokewalkerCore.Width * PokewalkerCore.Height];
    private readonly SKBitmap _lcd = new(PokewalkerCore.Width, PokewalkerCore.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
    private readonly Dictionary<long, byte> _touches = [];
    private bool _asleep, _running, _hasFrame;
    private int _generation;
    private float _offsetY, _scale = 1f;
    private string _message = "";
#if ANDROID
    private AndroidPedometer? _pedometer;
#endif

    public PokewalkerPage()
    {
        SafeAreaEdges = SafeAreaEdges.None;
        BackgroundColor = Color.FromArgb("#23A04F");
        NavigationPage.SetHasNavigationBar(this, false);
        _canvas.PaintSurface += OnPaint;
        _canvas.Touch += OnTouch;

        var bar = new DesignCanvas(1080, 213) { VerticalOptions = LayoutOptions.End, CascadeInputTransparent = false };
        bar.Place(new Border
        {
            StrokeThickness = 2,
            Stroke = Color.FromArgb("#80FFFFFF"),
            StrokeShape = new RoundRectangle { CornerRadius = 78 },
            Background = new SolidColorBrush(Color.FromArgb("#33FFFFFF")),
            InputTransparent = true,
        }, 61, 0, 958, 157);
        bar.Place(ShinyArt.Of("shiny_icon_plus.png"), 128, 51, 53, 53);
        bar.Place(ShinyArt.Of("shiny_icon_sort.png"), 341, 51, 55, 53);
        bar.Place(ShinyArt.Of("shiny_icon_edit.png"), 662, 48, 60, 60);
        bar.Place(ShinyArt.Of("walker_icon_copy.png"), 897, 48, 62, 62);
        bar.Place(ShinyArt.Of("walker_back.png"), 399, -3, 282, 213);
        bar.Tap(95, 20, 120, 120, () => _ = Soon("Ajouter"));
        bar.Tap(305, 20, 125, 120, () => _ = Soon("Trier"));
        bar.Tap(630, 20, 125, 120, () => _ = Soon("Modifier"));
        bar.Tap(860, 20, 125, 120, () => _ = Soon("Copier"));
        bar.Tap(440, 0, 200, 157, async () => await Navigation.PopAsync());

        Content = new Grid { SafeAreaEdges = SafeAreaEdges.None, Children = { _canvas, bar } };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!PokewalkerCore.Start())
        {
            _message = "Le moteur du Pokéwalker n'est pas dans cette version.";
            _canvas.InvalidateSurface();
            return;
        }
#if ANDROID
        var status = await Permissions.CheckStatusAsync<ActivityRecognitionPermission>();
        if (status != PermissionStatus.Granted) status = await Permissions.RequestAsync<ActivityRecognitionPermission>();
        if (status == PermissionStatus.Granted && _pedometer is null)
        {
            _pedometer = new AndroidPedometer();
            if (!_pedometer.Start()) _message = "Ce téléphone n'a pas de compteur de pas.";
        }
        else if (status != PermissionStatus.Granted) _message = "Autorise l'activité physique pour compter tes pas.";
#else
        await Task.CompletedTask;
#endif
        _running = true;
        Loop(++_generation);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _running = false;
        _touches.Clear();
        PokewalkerCore.Flush();
#if ANDROID
        _pedometer?.Stop();
        _pedometer = null;
#endif
    }

    /// <summary>Runs the walker about 30 times a second and repaints when its picture changed.</summary>
    private void Loop(int generation)
    {
        if (!_running || generation != _generation) return;
        PokewalkerCore.Tick();
        if (PokewalkerCore.Frame(_pixels, out var asleep))
        {
            _asleep = asleep;
            _hasFrame = true;
            FillLcd();
            _canvas.InvalidateSurface();
        }
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(33), () => Loop(generation));
    }

    /// <summary>The four greys of the panel become dark pixels of growing strength over the glass.</summary>
    private void FillLcd()
    {
        var strength = new byte[] { 0, 95, 185, 255 };
        var colors = new SKColor[_pixels.Length];
        for (var i = 0; i < _pixels.Length; i++)
            colors[i] = new SKColor(0x1d, 0x1e, 0x1b, strength[_pixels[i] & 3]);
        _lcd.Pixels = colors;
    }

    private static readonly (byte Button, float X, float Y, float R)[] ButtonAreas =
    [
        (PokewalkerCore.Left, 303f, 1485f, 80f), (PokewalkerCore.Center, 546f, 1522f, 95f), (PokewalkerCore.Right, 787f, 1485f, 80f),
    ];

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        e.Handled = true;
        var x = e.Location.X / _scale;
        var y = e.Location.Y / _scale - _offsetY;
        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                foreach (var (button, bx, by, r) in ButtonAreas)
                {
                    if ((x - bx) * (x - bx) + (y - by) * (y - by) > r * r) continue;
                    _touches[e.Id] = button;
                    PokewalkerCore.Button(button, true);
                    _canvas.InvalidateSurface();
                    break;
                }
                break;
            case SKTouchAction.Released:
            case SKTouchAction.Cancelled:
                if (_touches.Remove(e.Id, out var released))
                {
                    PokewalkerCore.Button(released, false);
                    _canvas.InvalidateSurface();
                }
                break;
        }
    }

    private Task Soon(string what) => DisplayAlertAsync("Bientôt", $"« {what} » arrive avec le Pokéwalker.", "OK");

    private static SKPaint Fill(SKShader shader) => new() { Shader = shader, IsAntialias = true };

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        var k = e.Info.Width / W;
        _scale = k;
        c.Clear();
        c.Scale(k);
        var height = e.Info.Height / k;

        // Background: green wall with a teal band behind the device.
        using (var wall = Fill(SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, height), [SKColor.Parse("#3CCB6E"), SKColor.Parse("#1E9446")], SKShaderTileMode.Clamp)))
            c.DrawRect(0, 0, W, height, wall);
        var bandTop = height * 0.3f;
        using (var band = new SKPaint { Color = SKColor.Parse("#14B7A0"), IsAntialias = true }) c.DrawRect(0, bandTop, W, 980f, band);
        using (var edge = new SKPaint { Color = SKColor.Parse("#2A66C8"), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 10f })
        {
            c.DrawLine(0, bandTop, W, bandTop, edge);
            c.DrawLine(0, bandTop + 980f, W, bandTop + 980f, edge);
        }

        // The device, centred on the screen. The design sits its middle at y 1198 of 2400.
        c.Save();
        _offsetY = height / 2f - 1200f;
        c.Translate(0, _offsetY);
        DrawWalker(c, _touches.Values.ToHashSet());
        if (_hasFrame && !_asleep)
        {
            // 96 x 64 pixels, centred in the glass (249,942,588,407) at the panel's own 3:2 shape.
            var dest = new SKRect(249f, 949.5f, 837f, 1341.5f);
            using var picture = SKImage.FromBitmap(_lcd);
            c.DrawImage(picture, dest, new SKSamplingOptions(SKFilterMode.Nearest));
        }
        if (_message.Length > 0)
        {
            using var font = new SKFont { Size = 36f };
            using var text = new SKPaint { Color = SKColor.Parse("#3A3A36"), IsAntialias = true };
            c.DrawText(_message, 543f, 1150f, SKTextAlign.Center, font, text);
        }
        c.Restore();
    }

    private static void DrawWalker(SKCanvas c, HashSet<byte> pressed)
    {
        var shell = new SKRect(4f, 665f, 1073f, 1731f);
        float cx = shell.MidX, cy = shell.MidY;
        using var clip = new SKPath();
        clip.AddOval(shell);

        using (var shadow = new SKPaint { Color = SKColors.Black.WithAlpha(90), IsAntialias = true, ImageFilter = SKImageFilter.CreateBlur(26f, 26f) })
            c.DrawOval(cx, cy + 22f, shell.Width / 2f, shell.Height / 2f, shadow);

        c.Save();
        c.ClipPath(clip, SKClipOperation.Intersect, true);
        using (var top = Fill(SKShader.CreateLinearGradient(new SKPoint(0, 665f), new SKPoint(0, 1155f), [SKColor.Parse("#E4566B"), SKColor.Parse("#D32641")], SKShaderTileMode.Clamp)))
            c.DrawRect(shell.Left, 665f, shell.Width, 490f, top);
        using (var bottom = Fill(SKShader.CreateLinearGradient(new SKPoint(0, 1217f), new SKPoint(0, 1731f), [SKColor.Parse("#F7F7FC"), SKColor.Parse("#E9E9F2")], SKShaderTileMode.Clamp)))
            c.DrawRect(shell.Left, 1217f, shell.Width, 520f, bottom);
        using (var black = new SKPaint { Color = SKColors.Black, IsAntialias = true }) c.DrawRect(shell.Left, 1156f, shell.Width, 62f, black);
        // A soft round shading, lighter at the top left, to make the shell look domed.
        using (var dome = Fill(SKShader.CreateRadialGradient(new SKPoint(cx - 160f, cy - 330f), 760f, [SKColors.White.WithAlpha(60), SKColors.Transparent, SKColors.Black.WithAlpha(40)], [0f, 0.55f, 1f], SKShaderTileMode.Clamp)))
            c.DrawRect(shell, dome);
        c.Restore();

        // Shine on the top left and a thin one on the right.
        using (var shine = new SKPaint { Color = SKColors.White.WithAlpha(215), IsAntialias = true })
        {
            c.Save();
            c.Translate(298f, 878f);
            c.RotateDegrees(-38f);
            c.DrawOval(0, 0, 52f, 16f, shine);
            c.Restore();
            shine.Color = SKColors.White.WithAlpha(150);
            c.DrawOval(1024f, 1251f, 10f, 30f, shine);
        }

        // The screen.
        using (var frame = new SKPaint { Color = SKColors.Black, IsAntialias = true }) c.DrawRoundRect(new SKRect(231f, 924f, 855f, 1367f), 38f, 38f, frame);
        var glass = new SKRect(249f, 942f, 837f, 1349f);
        using (var lcd = Fill(SKShader.CreateLinearGradient(new SKPoint(glass.Left, glass.Top), new SKPoint(glass.Right, glass.Bottom), [SKColor.Parse("#B7B7AE"), SKColor.Parse("#AEAEA6")], SKShaderTileMode.Clamp)))
            c.DrawRoundRect(glass, 20f, 20f, lcd);
        using (var inner = new SKPaint { Color = SKColors.Black.WithAlpha(60), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 10f })
        {
            c.Save();
            c.ClipRoundRect(new SKRoundRect(glass, 20f), SKClipOperation.Intersect, true);
            c.DrawLine(glass.Left, glass.Top + 4f, glass.Right, glass.Top + 4f, inner);
            c.DrawLine(glass.Left + 4f, glass.Top, glass.Left + 4f, glass.Bottom, inner);
            c.Restore();
        }

        // The three buttons.
        DrawButton(c, 303f, 1485f, 67f, -1, pressed.Contains(PokewalkerCore.Left));
        DrawButton(c, 787f, 1485f, 67f, 1, pressed.Contains(PokewalkerCore.Right));
        DrawButton(c, 546f, 1522f, 81f, 0, pressed.Contains(PokewalkerCore.Center));
    }

    /// <summary>A round button; direction -1 / 1 draws a light arrow to the left / right.</summary>
    private static void DrawButton(SKCanvas c, float x, float y, float r, int direction, bool down)
    {
        if (down) { x += 3f; y += 5f; }
        using (var shadow = new SKPaint { Color = SKColors.Black.WithAlpha((byte)(down ? 40 : 85)), IsAntialias = true, ImageFilter = SKImageFilter.CreateBlur(5f, 5f) })
            c.DrawCircle(x + (down ? 1f : 4f), y + (down ? 2f : 8f), r, shadow);
        using (var body = Fill(SKShader.CreateLinearGradient(new SKPoint(x, y - r), new SKPoint(x, y + r), [SKColor.Parse("#FAFAFD"), SKColor.Parse("#E8E8EF")], SKShaderTileMode.Clamp)))
            c.DrawCircle(x, y, r, body);
        using (var rim = new SKPaint { Color = SKColor.Parse("#B9B9C2"), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3f })
            c.DrawCircle(x, y, r - 1.5f, rim);
        if (direction == 0) return;
        using var arrow = new SKPaint { Color = SKColor.Parse("#DCDCE3"), IsAntialias = true };
        using var path = new SKPath();
        var s = r * 0.5f * direction;
        path.MoveTo(x + s, y - r * 0.5f);
        path.LineTo(x - s, y);
        path.LineTo(x + s, y + r * 0.5f);
        path.Close();
        c.DrawPath(path, arrow);
    }
}
