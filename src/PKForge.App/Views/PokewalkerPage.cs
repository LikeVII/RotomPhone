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
        if (status == PermissionStatus.Granted)
        {
            if (!AndroidPedometer.Shared.Start()) _message = "Ce téléphone n'a pas de compteur de pas.";
        }
        else if (status != PermissionStatus.Granted) _message = "Autorise l'activité physique pour compter tes pas.";
#else
        await Task.CompletedTask;
#endif
        PokewalkerRunner.Ensure();
        PokewalkerRunner.Interactive = true;
        _running = true;
        Loop(++_generation);
        await SyncServiceAsync();
    }

    /// <summary>While a Pokémon is out on a walk, a foreground service keeps the walker going with the app closed.</summary>
    private async Task SyncServiceAsync()
    {
#if ANDROID
        try
        {
            if (!PokewalkerCore.HasPokemon)
            {
                WalkerService.End(Android.App.Application.Context);
                return;
            }
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                var status = await Permissions.CheckStatusAsync<NotificationPermission>();
                if (status != PermissionStatus.Granted) await Permissions.RequestAsync<NotificationPermission>();
            }
            WalkerService.Begin(Android.App.Application.Context);
        }
        catch (Exception e)
        {
            AppLog.Warn("pokewalker", $"Service: {e.Message}");
        }
#else
        await Task.CompletedTask;
#endif
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _running = false;
        PokewalkerRunner.Interactive = false;
        _touches.Clear();
        PokewalkerCore.Flush();
#if ANDROID
        if (!WalkerService.IsRunning) AndroidPedometer.Shared.Stop();
#endif
    }

    /// <summary>Reads the walker's picture about 30 times a second (the engine itself runs in PokewalkerRunner) and repaints when its picture changed.</summary>
    private void Loop(int generation)
    {
        if (!_running || generation != _generation) return;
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
    private const uint TrainerId = 0x78563412;

    /// <summary>The "+": the virtual console (the phone playing the HeartGold/SoulSilver side) sends a Pokémon, brings it back, or resets the walker.</summary>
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
            var buttons = PokewalkerCore.HasPokemon ? new[] { "Changer de Pokémon", "Faire revenir le Pokémon", "Remettre à zéro" } : new[] { "Envoyer un Pokémon", "Remettre à zéro" };
            var choice = await DisplayActionSheetAsync("Pokéwalker", "Annuler", null, buttons);
            if (choice == "Changer de Pokémon")
            {
                // The walker holds one Pokémon: bring it home first, then send the new one.
                if (!await ReturnPokemonAsync() || PokewalkerCore.HasPokemon) return;
            }
            else if (choice == "Faire revenir le Pokémon")
            {
                await ReturnPokemonAsync();
                return;
            }
            if (choice == "Remettre à zéro")
            {
                if (!await DisplayAlertAsync("Pokéwalker", "Tout effacer dans le Pokéwalker (appairage, Pokémon, pas) ?", "Effacer", "Annuler")) return;
                var pending = WalkerTrip.Load();
                var openSessions = IPlatformApplication.Current?.Services.GetService<PKForge.Domain.ISaveSessionService>();
                if (pending is not null && pending.Matches(openSessions))
                {
                    var restored = pending.Complete(openSessions!.CurrentSession!, null, 0, null);
                    if (restored.Ok) WalkerTrip.Clear();
                    await DisplayAlertAsync("Pokéwalker", restored.Text.Length > 0 ? restored.Text : $"{pending.Name} est déjà dans sa boîte.", "OK");
                }
                if (!PokewalkerCore.Reset())
                    await DisplayAlertAsync("Pokéwalker", "Impossible de remettre le Pokéwalker à zéro.", "OK");
                await SyncServiceAsync();
                return;
            }
            else if (choice != "Envoyer un Pokémon") return;
        }
        var mon = await ChoosePokemonAsync();
        if (mon is null) return;
        var routeNames = WalkerRoutes.All.Select(r => r.Watts == 0 ? r.Name : $"{r.Name} ({r.Watts} W)").ToArray();
        var routeChoice = await DisplayActionSheetAsync("Quelle route ?", "Annuler", null, routeNames);
        var routeIndex = Array.IndexOf(routeNames, routeChoice);
        if (routeIndex < 0) return;
        var route = WalkerRoutes.All[routeIndex];
        _sending = true;
        try
        {
            _message = "Appairage en cours…";
            _canvas.InvalidateSurface();
            var ui = await WalkerArt.LoadUiAsync();
            var course = await WalkerArt.BuildRouteCourseAsync(mon, route, routeIndex, new Random());
            if (ui is null || !PokewalkerCore.ArmSend(ui, course))
            {
                await DisplayAlertAsync("Pokéwalker", "Impossible de préparer l'envoi.", "OK");
                return;
            }
            var before = PokewalkerCore.TotalSteps;
            var result = await RunLinkAsync(PokewalkerCore.Paired ? 2 : 1, PokewalkerCore.Paired ? 4 : 1);
            _message = "";
            var sessions = IPlatformApplication.Current?.Services.GetService<PKForge.Domain.ISaveSessionService>();
            var leftBox = result == 15 && WalkerTrip.Begin(sessions, mon, before) is not null;
            if (result == 15) Preferences.Default.Set("walker_steps_at_send", (long)before);
            await DisplayAlertAsync("Pokéwalker", result switch
            {
                15 => $"{mon.Name} est parti en balade !" + (leftBox ? "\n\nIl a quitté sa boîte : enregistre ta save pour que ça compte." : ""),
                4 => "Le Pokéwalker est déjà appairé.",
                0 => "Rien ne s'est passé. Réessaie.",
                _ => "La console a refusé l'envoi.",
            }, "OK");
            await SyncServiceAsync();
        }
        finally
        {
            _sending = false;
            _message = "";
        }
    }

    private async Task<bool> ReturnPokemonAsync()
    {
        _sending = true;
        try
        {
            var sessions = IPlatformApplication.Current?.Services.GetService<PKForge.Domain.ISaveSessionService>();
            var trip = WalkerTrip.Load();
            if (trip is not null && !trip.Matches(sessions))
            {
                await DisplayAlertAsync("Pokéwalker", $"{trip.Name} vient d'une autre save. Ouvre d'abord cette save, puis fais-le revenir.", "OK");
                return false;
            }
            _message = "Retour en cours…";
            _canvas.InvalidateSurface();
            var steps = PokewalkerCore.TotalSteps;
            var found = PokewalkerCore.Found();
            PokewalkerCore.ArmReturn(TrainerId);
            var result = await RunLinkAsync(2, 2);
            _message = "";
            var walked = steps - (uint)Math.Max(0, Preferences.Default.Get("walker_steps_at_send", 0L));
            await DisplayAlertAsync("Pokéwalker", result switch
            {
                15 => $"Ton Pokémon est de retour ! Il a fait {walked} pas pendant la balade." + (trip is null ? FoundText(found.Species, found.Items) : "\n\n" + HomeTrip(trip, sessions, found)),
                0 => "Rien ne s'est passé. Réessaie.",
                _ => "La console a refusé le retour.",
            }, "OK");
            await SyncServiceAsync();
            return result == 15;
        }
        finally
        {
            _sending = false;
            _message = "";
        }
    }

    /// <summary>Puts the box Pokémon back with its rewards, and says what happened.</summary>
    private static string HomeTrip(WalkerTrip trip, PKForge.Domain.ISaveSessionService? sessions, (int[] Species, int[] Levels, int[] Items) found)
    {
        var legalizer = IPlatformApplication.Current?.Services.GetService<PKForge.Domain.ILegalizerService>();
        var (ok, text) = trip.Complete(sessions!.CurrentSession!, legalizer, PokewalkerCore.TotalSteps, found);
        if (ok) WalkerTrip.Clear();
        return text + (ok ? "\n\nEnregistre ta save pour garder les changements." : "");
    }

    /// <summary>"Rapporté de la balade : …" with the names of the Pokémon met and items found, or nothing when the walk found none.</summary>
    private static string FoundText(int[] species, int[] items)
    {
        var french = PKHeX.Core.GameInfo.GetStrings("fr");
        var names = species.Select(n => DexCatalog.All.FirstOrDefault(l => l.Number == n)?.NameFr ?? $"n°{n}")
            .Concat(items.Select(i => i < french.itemlist.Length ? french.itemlist[i] : $"objet {i}")).ToArray();
        return names.Length == 0 ? "" : "\n\nRapporté de la balade : " + string.Join(", ", names) + ".";
    }

    /// <summary>The player presses the walker's centre button (once to start a first link, twice from the menu to reach "Connexion"); here the phone does it, then waits for the answer.</summary>
    private static async Task<int> RunLinkAsync(int presses, int rounds)
    {
        // Just after a return the walker plays an arrival animation and ignores the buttons: press again until the link starts.
        for (var round = 0; round < rounds && PokewalkerCore.SendResult == 0; round++)
        {
            for (var i = 0; i < presses; i++)
            {
                PokewalkerCore.Button(PokewalkerCore.Center, true);
                await Task.Delay(150);
                PokewalkerCore.Button(PokewalkerCore.Center, false);
                await Task.Delay(800);
            }
            for (var i = 0; i < (rounds > 1 ? 40 : 60) && PokewalkerCore.SendResult == 0; i++) await Task.Delay(100);
        }
        var result = PokewalkerCore.SendResult;
        PokewalkerCore.DisarmSend();
        return result;
    }

    /// <summary>A Pokémon of the open save, or, without a save, one typed by number or name.</summary>
    private async Task<WalkerPokemon?> ChoosePokemonAsync()
    {
        var session = IPlatformApplication.Current?.Services.GetService<PKForge.Domain.ISaveSessionService>()?.CurrentSession;
        var slots = WalkerPickerPage.Candidates(session);
        if (session is not null && slots.Count > 0)
        {
            var picker = new WalkerPickerPage(session, slots);
            await Navigation.PushModalAsync(picker);
            return await picker.Result;
        }
        var answer = await DisplayPromptAsync("Envoyer en balade", "Aucune sauvegarde ouverte. Numéro du Pokédex ou nom du Pokémon ?", "Envoyer", "Annuler", "Pikachu");
        if (string.IsNullOrWhiteSpace(answer)) return null;
        answer = answer.Trim();
        var line = int.TryParse(answer, out var number)
            ? DexCatalog.All.FirstOrDefault(l => l.Number == number)
            : DexCatalog.All.FirstOrDefault(l => string.Equals(l.NameFr, answer, StringComparison.OrdinalIgnoreCase)
                                              || string.Equals(l.NameEn, answer, StringComparison.OrdinalIgnoreCase));
        if (line is null || line.Number > 493)
        {
            await DisplayAlertAsync("Pokéwalker", $"Je ne connais pas « {answer} » (le Pokéwalker porte les Pokémon 1 à 493).", "OK");
            return null;
        }
        return new WalkerPokemon(line.Number, line.NameFr, 5, 70, false, 0);
    }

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
