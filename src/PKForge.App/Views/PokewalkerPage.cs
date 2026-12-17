using PKForge.App.Services;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>
/// The Pokéwalker screen, from the Figma frame "Pokéwalker" (1080 x 2400): the device drawn in the middle of the screen and the
/// bottom bar with add and back. The device is drawn in code from the shapes of the design.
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
        _ = RotomAssets.WarmAsync(Pictures).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(_canvas.InvalidateSurface));

        var bar = new DesignCanvas(1080, 213) { VerticalOptions = LayoutOptions.End, CascadeInputTransparent = false };
        bar.Place(ShinyArt.Of("walker_bar.webp"), 61, 0, 958, 157);
        bar.Place(ShinyArt.Of("shiny_icon_plus.png"), 128, 51, 53, 53);
        bar.Tap(95, 20, 120, 120, () => _ = SendPokemonAsync());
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
        (PokewalkerCore.Left, 323.5f, 1426f, 62f), (PokewalkerCore.Center, 545.5f, 1461.5f, 76f), (PokewalkerCore.Right, 764.5f, 1426f, 62f),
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

    private bool _sending;

    /// <summary>The "+": the virtual console (the phone playing the HeartGold/SoulSilver side) pairs the walker and sends a Pokémon.</summary>
    private async Task SendPokemonAsync()
    {
        if (_sending) return;
        if (!PokewalkerCore.Available || !PokewalkerCore.Start())
        {
            await DisplayAlertAsync("Pokéwalker", "Le moteur du Pokéwalker n'est pas dans cette version.", "OK");
            return;
        }
        if (PokewalkerCore.HasPokemon || PokewalkerCore.Paired)
        {
            var again = await DisplayAlertAsync("Pokéwalker", "Ce Pokéwalker est déjà appairé (le retour du Pokémon n'existe pas encore). Le remettre à zéro pour envoyer un nouveau Pokémon ? Les pas du Pokéwalker repartent de 0.", "Remettre à zéro", "Annuler");
            if (!again) return;
            if (!PokewalkerCore.Reset())
            {
                await DisplayAlertAsync("Pokéwalker", "Impossible de remettre le Pokéwalker à zéro.", "OK");
                return;
            }
        }
        var answer = await DisplayPromptAsync("Envoyer en balade", "Numéro du Pokédex ou nom du Pokémon", "Envoyer", "Annuler", "Pikachu");
        if (string.IsNullOrWhiteSpace(answer)) return;
        answer = answer.Trim();
        var line = int.TryParse(answer, out var number)
            ? DexCatalog.All.FirstOrDefault(l => l.Number == number)
            : DexCatalog.All.FirstOrDefault(l => string.Equals(l.NameFr, answer, StringComparison.OrdinalIgnoreCase)
                                              || string.Equals(l.NameEn, answer, StringComparison.OrdinalIgnoreCase));
        if (line is null)
        {
            await DisplayAlertAsync("Pokéwalker", $"Je ne connais pas « {answer} ».", "OK");
            return;
        }
        _sending = true;
        try
        {
            _message = "Appairage en cours…";
            _canvas.InvalidateSurface();
            var sprites = await WalkerArt.LoadSpritesAsync(line.Number);
            var name = line.NameFr.Length > 10 ? line.NameFr[..10] : line.NameFr;
            var ui = await WalkerArt.LoadUiAsync();
            var background = await WalkerArt.LoadBackgroundAsync();
            var course = await Task.Run(() => WalkerArt.BuildCourse(line.Number, 0, 0, false, 5, name, "Balade", sprites?.Small, sprites?.Large, background));
            if (ui is null || !PokewalkerCore.ArmSend(ui, course))
            {
                _message = "";
                await DisplayAlertAsync("Pokéwalker", "Impossible de préparer l'envoi.", "OK");
                return;
            }
            // The player presses the walker's centre button; here the phone does it.
            PokewalkerCore.Button(PokewalkerCore.Center, true);
            await Task.Delay(150);
            PokewalkerCore.Button(PokewalkerCore.Center, false);
            for (var i = 0; i < 60 && PokewalkerCore.SendResult == 0; i++) await Task.Delay(100);
            var result = PokewalkerCore.SendResult;
            PokewalkerCore.DisarmSend();
            _message = "";
            await DisplayAlertAsync("Pokéwalker", result switch
            {
                15 => $"{line.NameFr} est parti en balade !",
                4 => "Le Pokéwalker est déjà appairé.",
                0 => "Rien ne s'est passé. Réessaie.",
                _ => "La console a refusé l'envoi.",
            }, "OK");
        }
        finally
        {
            _sending = false;
            _message = "";
        }
    }

    private Task Soon(string what) => DisplayAlertAsync("Bientôt", $"« {what} » arrive avec le Pokéwalker.", "OK");

    private static readonly string[] Pictures = ["shiny/walker_background.webp", "shiny/walker_device.webp"];

    private void OnPaint(object? sender, SKPaintSurfaceEventArgs e)
    {
        var c = e.Surface.Canvas;
        var k = e.Info.Width / W;
        _scale = k;
        c.Clear(SKColor.Parse("#23A04F"));
        var height = e.Info.Height / k;
        c.Save();
        c.Scale(k);

        if (RotomAssets.Get(Pictures[0]) is { } wall)
        {
            // The wall fills the whole screen, whatever its shape.
            var cover = Math.Max(W / wall.Width, height / wall.Height);
            var w = wall.Width * cover;
            var h = wall.Height * cover;
            c.DrawImage(wall, new SKRect((W - w) / 2f, (height - h) / 2f, (W + w) / 2f, (height + h) / 2f), new SKSamplingOptions(SKFilterMode.Linear));
        }

        // The device, centred on the screen. In the design its picture (3807 x 3459 px) puts the shell at x 4, y 665 of 2400.
        _offsetY = height / 2f - 1200f;
        c.Translate(0f, _offsetY);
        if (RotomAssets.Get(Pictures[1]) is { } device)
        {
            const float unit = (1073f - 4f) / (3665f - 142f); // design units per pixel of the original picture
            var dest = new SKRect(4f - 142f * unit, 665f - 212f * unit, 4f - 142f * unit + 3807f * unit, 665f - 212f * unit + 3459f * unit);
            c.DrawImage(device, dest, new SKSamplingOptions(SKFilterMode.Linear));
        }
        else
        {
            using var wait = new SKPaint { Color = SKColors.White.WithAlpha(60), IsAntialias = true };
            c.DrawCircle(538f, 1198f, 534f, wait);
        }

        if (_hasFrame && !_asleep)
        {
            // 96 x 64 pixels at the panel's own 3:2 shape, centred in the glass (249,942,588,407).
            var dest = new SKRect(287f, 950f, 809f, 1298f);
            using var picture = SKImage.FromBitmap(_lcd);
            c.DrawImage(picture, dest, new SKSamplingOptions(SKFilterMode.Nearest));
        }
        if (_message.Length > 0)
        {
            using var font = new SKFont { Size = 36f };
            using var text = new SKPaint { Color = SKColor.Parse("#3A3A36"), IsAntialias = true };
            c.DrawText(_message, 543f, 1150f, SKTextAlign.Center, font, text);
        }

        // A pressed button darkens a little.
        using var press = new SKPaint { Color = SKColors.Black.WithAlpha(38), IsAntialias = true };
        foreach (var (button, x, y, r) in ButtonAreas)
            if (_touches.ContainsValue(button)) c.DrawCircle(x, y, r - 4f, press);
        c.Restore();
    }
}
