using PKForge.App.Services;
using PKForge.Domain;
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

        _bagLabel = bar.Text("Sac", 730, 50, 240, 60, 40, true);
        _bagLabel.TextColor = Colors.White;
        bar.Tap(730, 20, 260, 120, async () =>
        {
            var page = new WalkerBagPage();
            page.Disappearing += (_, _) => ShowBagCount();
            await Navigation.PushModalAsync(page);
        });
        Content = new Grid { SafeAreaEdges = SafeAreaEdges.None, Children = { _canvas, bar } };
    }

    private Label _bagLabel = new();

    private void ShowBagCount()
    {
        var count = WalkerBag.Load().Count;
        _bagLabel.Text = count > 0 ? $"Sac ({count})" : "Sac";
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        ShowBagCount();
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
                if (pending is not null)
                {
                    var (restoredOk, restoredText) = await FinishTripAsync(pending, null);
                    await DisplayAlertAsync("Pokéwalker", restoredText.Length > 0 ? restoredText : $"{pending.Name} est déjà dans sa boîte.", "OK");
                    if (!restoredOk) return;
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
            if (ui is not null && mon.BankId is null) WalkerArt.PutTrainerName(ui, OpenTrainerName());
            var course = await WalkerArt.BuildRouteCourseAsync(mon, route, routeIndex, new Random());
            if (ui is null || !PokewalkerCore.ArmSend(ui, course))
            {
                await DisplayAlertAsync("Pokéwalker", "Impossible de préparer l'envoi.", "OK");
                return;
            }
            var before = PokewalkerCore.TotalSteps;
            var result = await RunLinkAsync(PokewalkerCore.Paired ? 2 : 1, PokewalkerCore.Paired ? 4 : 1);
            _message = "";
            var services = IPlatformApplication.Current!.Services;
            var sessions = services.GetService<ISaveSessionService>();
            var started = result == 15 ? WalkerTrip.Begin(sessions, services.GetService<IBankService>(), mon, before) : null;
            var leftBox = started is not null;
            string? saveError = null;
            if (started is { FromBank: false }) saveError = await WalkerSaves.SaveAsync(services);
            if (result == 15) Preferences.Default.Set("walker_steps_at_send", (long)before);
            await DisplayAlertAsync("Pokéwalker", result switch
            {
                15 => $"{mon.Name} est parti en balade !" + (leftBox ? (saveError is null ? "\n\nIl a quitté sa boîte (la save est enregistrée)." : "\n\nIl a quitté sa boîte, mais " + saveError) : ""),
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
            var trip = WalkerTrip.Load();
            if (trip is not null && !trip.FromBank && !await EnsureOpenAsync(trip))
            {
                await DisplayAlertAsync("Pokéwalker", $"{trip.Name} vient d'une save que je n'arrive pas à rouvrir. Ouvre-la d'abord, puis fais-le revenir.", "OK");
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
            var report = "";
            if (result == 15 && trip is not null) report = "\n\n" + (await FinishTripAsync(trip, found)).Text;
            else if (result == 15) report = FoundText(found.Species, found.Items);
            await DisplayAlertAsync("Pokéwalker", result switch
            {
                15 => $"Ton Pokémon est de retour ! Il a fait {walked} pas pendant la balade." + report,
                0 => "Rien ne s'est passé. Réessaie.",
                _ => "La console a refusé le retour.",
            }, "OK");
            ShowBagCount();
            await SyncServiceAsync();
            return result == 15;
        }
        finally
        {
            _sending = false;
            _message = "";
        }
    }

    /// <summary>Opens the save the Pokémon left from when it is not the open one (a save of the app's library opens by itself).</summary>
    private static async Task<bool> EnsureOpenAsync(WalkerTrip trip)
    {
        var services = IPlatformApplication.Current?.Services;
        var sessions = services?.GetService<ISaveSessionService>();
        if (sessions is null) return false;
        if (trip.Matches(sessions)) return true;
        try
        {
            var entry = services!.GetService<SaveLibrary>()?.All.FirstOrDefault(e => LibrarySaveAccess.IdFor(e) == trip.DocumentId);
            await sessions.OpenAsync(new PickedDocument(trip.DocumentId, entry?.EngineHint ?? entry?.SourceName ?? trip.Name));
        }
        catch (Exception e)
        {
            AppLog.Warn("pokewalker", $"Réouverture: {e.Message}");
            return false;
        }
        return trip.Matches(sessions);
    }

    /// <summary>Puts the Pokémon back where it came from with the walk's rewards, and writes the save.</summary>
    private static async Task<(bool Ok, string Text)> FinishTripAsync(WalkerTrip trip, (int[] Species, int[] Levels, int[] Items)? found)
    {
        var services = IPlatformApplication.Current!.Services;
        ISaveEngineSession? session = null;
        if (!trip.FromBank)
        {
            if (!await EnsureOpenAsync(trip)) return (false, $"Ouvre d'abord la save de {trip.Name}.");
            session = services.GetService<ISaveSessionService>()!.CurrentSession;
        }
        var (ok, text) = trip.Complete(session, services.GetService<IBankService>(), services.GetService<ISaveEngine>(),
            services.GetService<ILegalizerService>(), PokewalkerCore.TotalSteps, found);
        if (!ok) return (false, text);
        WalkerTrip.Clear();
        if (!trip.FromBank)
        {
            var error = await WalkerSaves.SaveAsync(services);
            text += error is null ? "\n\nSave enregistrée." : "\n\n" + error;
        }
        return (true, text);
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

    /// <summary>The "+" asks where the walker's Pokémon comes from: the app's own boxes, or one of the HeartGold/SoulSilver saves kept by the app.</summary>
    /// <summary>The trainer of the open save: the name the walker shows on its trainer card.</summary>
    private static string? OpenTrainerName()
    {
        try
        {
            var services = IPlatformApplication.Current?.Services;
            var current = services?.GetService<ISaveSessionService>()?.Current;
            if (current is null) return null;
            return services!.GetService<ISaveEngine>()?.TryDescribe(current.Snapshot.OriginalBytes, current.Snapshot.DisplayName)?.TrainerName;
        }
        catch (Exception) { return null; }
    }

    private async Task<WalkerPokemon?> ChoosePokemonAsync()
    {
        await WalkerArt.WarmAsync();
        var services = IPlatformApplication.Current!.Services;
        var choice = await DisplayActionSheetAsync("D'où part le Pokémon ?", "Annuler", null, "Prendre un Pokémon des boîtes", "Ouvrir une save HGSS de l'app");
        if (choice == "Prendre un Pokémon des boîtes")
        {
            var bank = services.GetService<IBankService>();
            if (bank is null || bank.GetAll().Count == 0)
            {
                await DisplayAlertAsync("Pokéwalker", "Les boîtes de l'app sont vides.", "OK");
                return null;
            }
            var boxes = new WalkerBoxesPage(bank, services.GetRequiredService<ISpriteService>());
            await Navigation.PushAsync(boxes);
            return await boxes.Result;
        }
        if (choice != "Ouvrir une save HGSS de l'app") return null;

        var saves = services.GetService<SaveLibrary>()?.All
            .Where(e => e.Game is "heartgold" or "soulsilver").OrderByDescending(e => e.UpdatedUtc).ToList() ?? [];
        if (saves.Count == 0)
        {
            await DisplayAlertAsync("Pokéwalker", "L'app n'a aucune save HeartGold ou SoulSilver. Importe-en une depuis l'écran des saves.", "OK");
            return null;
        }
        var labels = saves.Select((e, i) => $"{i + 1}. {e.DisplayName} · {e.GameLabel}").ToArray();
        var picked = await DisplayActionSheetAsync("Quelle save ?", "Annuler", null, labels);
        var index = Array.IndexOf(labels, picked);
        if (index < 0) return null;
        var sessions = services.GetRequiredService<ISaveSessionService>();
        var entry = saves[index];
        try
        {
            await sessions.OpenAsync(new PickedDocument(LibrarySaveAccess.IdFor(entry), entry.EngineHint ?? entry.SourceName));
        }
        catch (Exception e)
        {
            AppLog.Warn("pokewalker", $"Ouverture: {e.Message}");
            await DisplayAlertAsync("Pokéwalker", "Cette save n'a pas pu être ouverte.", "OK");
            return null;
        }
        if (sessions.CurrentSession is null)
        {
            await DisplayAlertAsync("Pokéwalker", "Cette save n'a pas pu être ouverte.", "OK");
            return null;
        }
        var saveBoxes = new WalkerBoxesPage(services.GetRequiredService<IBankService>(), services.GetRequiredService<ISpriteService>(), sessions);
        await Navigation.PushAsync(saveBoxes);
        return await saveBoxes.Result;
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
