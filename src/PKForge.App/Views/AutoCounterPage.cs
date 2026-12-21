using CommunityToolkit.Maui.Core;
using CommunityToolkit.Maui.Views;
using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// "Compteur automatique": the phone stands in front of the console, the back camera reads the screen, and every time one of the
/// keywords appears (the "A wild … appeared" message, say) the hunt gets one more encounter. It keeps going with the app closed,
/// with a small floating window showing the count.
/// </summary>
public sealed class AutoCounterPage : ContentPage
{
    private readonly ShinyStore _store;
    private readonly CameraView _camera = new() { HeightRequest = 220, HorizontalOptions = LayoutOptions.Fill };
    private readonly Button _huntButton = Pill("");
    private readonly VerticalStackLayout _keywordList = new() { Spacing = 6 };
    private readonly Entry _entry = new() { Placeholder = "Un mot ou une phrase de l'écran", TextColor = Colors.White, PlaceholderColor = ShinyUi.Muted, FontFamily = ShinyUi.FontName };
    private readonly Label _status = ShinyUi.Txt("", 15, ShinyUi.Muted);
    private readonly Label _read = ShinyUi.Txt("", 13, ShinyUi.Muted);
    private readonly Label _count = ShinyUi.Txt("", 40, Colors.White, bold: true, align: TextAlignment.Center);
    private readonly Button _go = Pill("");
    private IDispatcherTimer? _timer;
    private bool _preview;

    public AutoCounterPage(ShinyStore store)
    {
        _store = store;
        BackgroundColor = ShinyUi.Background;
        NavigationPage.SetHasNavigationBar(this, false);
        if (AutoCounterSettings.HuntId is not { } id || store.Hunts.All(h => h.Id != id))
            AutoCounterSettings.HuntId = store.Hunts.FirstOrDefault()?.Id;

        _huntButton.Clicked += async (_, _) => await ChooseHuntAsync();
        _go.Clicked += async (_, _) => await ToggleAsync();
        var add = Pill("Ajouter");
        add.Clicked += (_, _) => AddKeyword(_entry.Text);
        var example = Pill("Exemple : « Un Pokémon sauvage »");
        example.Clicked += (_, _) => AddKeyword("Un Pokémon sauvage");
        var back = Pill("‹ Retour");
        back.Clicked += async (_, _) => await Navigation.PopAsync();

        var keywordRow = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)], ColumnSpacing = 8 };
        keywordRow.Add(_entry);
        keywordRow.Add(add, 1);

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(18, 52, 18, 30),
                Spacing = 14,
                Children =
                {
                    back,
                    ShinyUi.Txt("Compteur automatique", 24, Colors.White, bold: true),
                    ShinyUi.Txt("Pose le téléphone face à la console ou à la télé, caméra arrière vers l'écran. Dès qu'un mot-clé apparaît à l'écran, une rencontre est ajoutée.", 14, ShinyUi.Muted),
                    ShinyUi.Txt("Chasse comptée", 16, Colors.White, bold: true),
                    _huntButton,
                    ShinyUi.Txt("Mots-clés à repérer", 16, Colors.White, bold: true),
                    _keywordList,
                    keywordRow,
                    example,
                    new Border { StrokeThickness = 0, BackgroundColor = Colors.Black, Content = _camera, HeightRequest = 220 },
                    _count,
                    _go,
                    _status,
                    _read,
                },
            },
        };
        RefreshKeywords();
        RefreshState();
    }

    private static Button Pill(string text) => new()
    {
        Text = text, TextColor = Colors.White, BackgroundColor = ShinyUi.Accent, FontFamily = ShinyUi.FontName, CornerRadius = 18, HeightRequest = 44,
    };

    private Hunt? Hunt => AutoCounter.Hunt;

    private void RefreshState()
    {
        var running = AutoCounterService.IsRunning;
        _huntButton.Text = Hunt is { } hunt ? $"{hunt.Name}  ·  changer" : "Choisir une chasse";
        _go.Text = running ? "Arrêter" : "Démarrer";
        _go.BackgroundColor = running ? ShinyUi.Danger : ShinyUi.Accent;
        _count.Text = (Hunt?.Encounters ?? 0).ToString();
        _camera.IsVisible = !running;
        _read.Text = running && AutoCounter.LastText.Length > 0 ? "Lu à l'écran : " + AutoCounter.LastText.Replace('\n', ' ') : "";
        _status.Text = running ? (AutoCounterService.Problem ?? "En marche. Tu peux fermer l'app : la fenêtre flottante garde le compte.") : (AutoCounterService.Problem ?? "");
    }

    private void RefreshKeywords()
    {
        _keywordList.Children.Clear();
        if (AutoCounter.HuntId is not { } id) return;
        foreach (var word in AutoCounterSettings.KeywordsOf(id))
        {
            var row = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)] };
            row.Add(ShinyUi.Txt(word, 16, Colors.White));
            var remove = new Button { Text = "✕", TextColor = ShinyUi.Danger, BackgroundColor = Colors.Transparent, WidthRequest = 44 };
            var keep = word;
            remove.Clicked += (_, _) =>
            {
                AutoCounterSettings.SetKeywords(id, AutoCounterSettings.KeywordsOf(id).Where(k => k != keep));
                RefreshKeywords();
            };
            row.Add(remove, 1);
            _keywordList.Children.Add(row);
        }
    }

    private void AddKeyword(string? text)
    {
        if (AutoCounter.HuntId is not { } id || string.IsNullOrWhiteSpace(text)) return;
        AutoCounterSettings.SetKeywords(id, AutoCounterSettings.KeywordsOf(id).Append(text));
        _entry.Text = "";
        RefreshKeywords();
    }

    private async Task ChooseHuntAsync()
    {
        var hunts = _store.Hunts.ToList();
        if (hunts.Count == 0)
        {
            await DisplayAlertAsync("Compteur automatique", "Crée d'abord une chasse dans les compteurs.", "OK");
            return;
        }
        var names = hunts.Select(h => $"{h.Name} ({h.Encounters})").ToArray();
        var choice = await DisplayActionSheetAsync("Quelle chasse compter ?", "Annuler", null, names);
        var index = Array.IndexOf(names, choice);
        if (index < 0) return;
        AutoCounterSettings.HuntId = hunts[index].Id;
        RefreshKeywords();
        RefreshState();
    }

    private async Task ToggleAsync()
    {
        var context = Platform.CurrentActivity ?? Android.App.Application.Context;
        if (AutoCounterService.IsRunning)
        {
            AutoCounterService.End(context);
            await Task.Delay(300);
            RefreshState();
            await StartPreviewAsync();
            return;
        }
        if (Hunt is null || AutoCounterSettings.KeywordsOf(Hunt.Id).Count == 0)
        {
            await DisplayAlertAsync("Compteur automatique", "Choisis une chasse et ajoute au moins un mot-clé.", "OK");
            return;
        }
        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
        {
            _status.Text = "Autorise la caméra dans les réglages du téléphone.";
            return;
        }
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) await Permissions.RequestAsync<Permissions.PostNotifications>();
        if (!AutoCounterService.CanDrawOverStuff(context))
        {
            var open = await DisplayAlertAsync("Fenêtre flottante", "Pour afficher le compteur par-dessus les autres apps, autorise « Afficher par-dessus les autres applis » pour Rotom Phone, puis reviens ici.", "Ouvrir les réglages", "Sans fenêtre");
            if (open)
            {
                var intent = new Android.Content.Intent(Android.Provider.Settings.ActionManageOverlayPermission, Android.Net.Uri.Parse("package:" + context.PackageName));
                intent.AddFlags(Android.Content.ActivityFlags.NewTask);
                context.StartActivity(intent);
                return;
            }
        }
        await StopPreviewAsync();
        await Task.Delay(500); // let the camera go before the service takes it
        AutoCounterService.Begin(context);
        await Task.Delay(1200);
        RefreshState();
    }

    private async Task StartPreviewAsync()
    {
        if (_preview || AutoCounterService.IsRunning) return;
        try
        {
            if (await Permissions.CheckStatusAsync<Permissions.Camera>() != PermissionStatus.Granted) return;
            var cameras = await _camera.GetAvailableCameras(CancellationToken.None);
            var rear = cameras.FirstOrDefault(c => c.Position == CameraPosition.Rear) ?? cameras.FirstOrDefault();
            if (rear is null) return;
            _camera.SelectedCamera = rear;
            await _camera.StartCameraPreview(CancellationToken.None);
            _preview = true;
        }
        catch (Exception error)
        {
            AppLog.Warn("autocounter", $"Preview: {error.Message}");
        }
    }

    private Task StopPreviewAsync()
    {
        if (!_preview) return Task.CompletedTask;
        try { _camera.StopCameraPreview(); } catch (Exception) { /* already stopped */ }
        _preview = false;
        return Task.CompletedTask;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        AutoCounter.Counted += RefreshState;
        _timer = Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => RefreshState();
        _timer.Start();
        RefreshState();
        await StartPreviewAsync();
    }

    protected override async void OnDisappearing()
    {
        base.OnDisappearing();
        AutoCounter.Counted -= RefreshState;
        _timer?.Stop();
        await StopPreviewAsync();
    }
}
