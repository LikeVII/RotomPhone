using CommunityToolkit.Maui.Core;
using CommunityToolkit.Maui.Views;
using PKForge.App.Services;

namespace PKForge.App.Views;

/// <summary>"Caméra": point the phone at anything showing a Pokémon; when it is recognised the Pokédex page opens and the entry is read aloud.</summary>
public sealed class CameraPage : ContentPage
{
    private static readonly string[] TypeNames =
    [
        "normal", "combat", "vol", "poison", "sol", "roche", "insecte", "spectre", "acier",
        "feu", "eau", "plante", "électrik", "psy", "glace", "dragon", "ténèbres", "fée",
    ];

    // Oldest games first: the first French text found is read first.
    private static readonly string[] VersionOrder =
    [
        "red", "blue", "yellow", "gold", "silver", "crystal", "ruby", "sapphire", "emerald", "firered", "leafgreen",
        "diamond", "pearl", "platinum", "heartgold", "soulsilver", "black", "white", "black-2", "white-2", "x", "y",
        "omega-ruby", "alpha-sapphire", "sun", "moon", "ultra-sun", "ultra-moon", "lets-go-pikachu", "lets-go-eevee",
        "sword", "shield", "brilliant-diamond", "shining-pearl", "legends-arceus", "scarlet", "violet", "legends-za",
    ];

    private readonly Func<int, HashSet<int>>? _knownMoves;
    private readonly CameraRecognizer _recognizer = new();
    private readonly CameraView _camera = new() { VerticalOptions = LayoutOptions.Fill, HorizontalOptions = LayoutOptions.Fill };
    private readonly Slider _zoom = new() { Minimum = 1, Maximum = 2, Value = 1, HorizontalOptions = LayoutOptions.Fill, MinimumTrackColor = Color.FromArgb("#EA4A67"), MaximumTrackColor = Colors.White, ThumbColor = Colors.White };
    private readonly Label _status = new() { FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Colors.White, HorizontalTextAlignment = TextAlignment.Center, Padding = new Thickness(18, 10), BackgroundColor = Color.FromArgb("#99000000"), VerticalOptions = LayoutOptions.Start, Margin = new Thickness(18, 52, 18, 0) };
    private TaskCompletionSource<Stream?>? _capture;
    private CancellationTokenSource? _loop;
    private CancellationTokenSource? _speech;
    private double _pinchStart = 1;
    private Recognition? _last;
    private bool _running;

    public CameraPage(Func<int, HashSet<int>>? knownMoves)
    {
        _knownMoves = knownMoves;
        NavigationPage.SetHasNavigationBar(this, false);
        BackgroundColor = Colors.Black;
        _camera.MediaCaptured += (_, e) =>
        {
            var copy = new MemoryStream();
            e.Media.CopyTo(copy);
            copy.Position = 0;
            _capture?.TrySetResult(copy);
        };
        _camera.MediaCaptureFailed += (_, _) => _capture?.TrySetResult(null);
        _zoom.ValueChanged += (_, e) => _camera.ZoomFactor = (float)e.NewValue;
        var pinch = new PinchGestureRecognizer();
        pinch.PinchUpdated += (_, e) =>
        {
            if (e.Status == GestureStatus.Started) _pinchStart = _zoom.Value;
            else if (e.Status == GestureStatus.Running) _zoom.Value = Math.Clamp(_pinchStart * e.Scale, _zoom.Minimum, _zoom.Maximum);
        };
        _camera.GestureRecognizers.Add(pinch);

        var minus = new Label { Text = "−", FontSize = 26, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center };
        var plus = new Label { Text = "+", FontSize = 26, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center };
        var sliderRow = new Grid { ColumnSpacing = 12, Margin = new Thickness(28, 0), ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        sliderRow.Add(minus, 0);
        sliderRow.Add(_zoom, 1);
        sliderRow.Add(plus, 2);
        var exit = new Image { Source = ImageSource.FromStream(() => FileSystem.OpenAppPackageFileAsync("rotomphone/shell/menu_close_button.png").GetAwaiter().GetResult()), HeightRequest = 78, HorizontalOptions = LayoutOptions.Center };
        var back = new TapGestureRecognizer();
        back.Tapped += (_, _) => _ = Navigation.PopAsync();
        exit.GestureRecognizers.Add(back);
        var bottom = new VerticalStackLayout { Spacing = 14, VerticalOptions = LayoutOptions.End, Margin = new Thickness(0, 0, 0, 18), Children = { sliderRow, exit } };

        var root = new Grid();
        root.Add(_camera);
        root.Add(_status);
        root.Add(bottom);
        Content = root;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _speech?.Cancel();
        if (_running) return;
        _running = true;
        _loop = new CancellationTokenSource();
        var cancel = _loop.Token;
        try
        {
            var permission = await Permissions.RequestAsync<Permissions.Camera>();
            if (permission != PermissionStatus.Granted)
            {
                _status.Text = "Autorise la caméra dans les réglages du téléphone.";
                _running = false;
                return;
            }
            _status.Text = "Ouverture de la caméra…";
            var cameras = await _camera.GetAvailableCameras(cancel);
            var chosen = cameras.FirstOrDefault(c => c.Position == CameraPosition.Rear) ?? cameras.FirstOrDefault();
            if (chosen is null)
            {
                _status.Text = "Aucune caméra trouvée.";
                _running = false;
                return;
            }
            _camera.SelectedCamera = chosen;
            _zoom.Maximum = Math.Max(2.0, Math.Min(10.0, chosen.MaximumZoomFactor));
            _camera.ImageCaptureResolution = SmallResolution(chosen);
            try { await _camera.StartCameraPreview(cancel); }
            catch (OperationCanceledException) { throw; }
            catch (Exception error) { AppLog.Warn("camera", $"Preview start reported: {error.Message}"); }

            if (!_recognizer.IsDownloaded)
            {
                var progress = new Progress<double>(p => _status.Text = $"Téléchargement du modèle de reconnaissance… {p:P0}");
                _status.Text = "Téléchargement du modèle de reconnaissance…";
                if (!await _recognizer.EnsureModelAsync(progress, cancel))
                {
                    _status.Text = $"Le modèle n'a pas pu être téléchargé ({_recognizer.LastError}). Rouvre la caméra pour reprendre là où ça s'est arrêté.";
                    _running = false;
                    return;
                }
            }
            _ = Task.Run(() => LoopAsync(cancel), cancel);
        }
        catch (OperationCanceledException)
        {
            _running = false;
        }
        catch (Exception error)
        {
            AppLog.Warn("camera", $"Camera failed: {error.Message}");
            _status.Text = $"La caméra a signalé un problème : {error.GetType().Name}: {error.Message}";
            _running = false;
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _loop?.Cancel();
        _running = false;
        try { _camera.StopCameraPreview(); }
        catch (Exception error) { AppLog.Warn("camera", $"Stop failed: {error.Message}"); }
    }

    private void Say(string text) => MainThread.BeginInvokeOnMainThread(() => _status.Text = text);

    // Looks at the picture about once a second; two identical, fairly sure guesses in a row (or one very sure one) count as recognised.
    private async Task LoopAsync(CancellationToken cancel)
    {
        Say("Montre un Pokémon à la caméra…");
        _last = null;
        var nothing = 0;
        var unsure = 0;
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(900, cancel);
                _capture = new TaskCompletionSource<Stream?>();
                await MainThread.InvokeOnMainThreadAsync(async () => await _camera.CaptureImage(cancel));
                var finished = await Task.WhenAny(_capture.Task, Task.Delay(5000, cancel));
                if (finished != _capture.Task || await _capture.Task is null)
                {
                    if (++nothing >= 3) Say("La caméra n'envoie pas d'image. Ferme puis rouvre l'écran Caméra.");
                    continue;
                }
                nothing = 0;
                var stream = await _capture.Task;
                var found = _recognizer.Recognise(stream!);
                stream!.Dispose();
                if (found is null)
                {
                    Say($"La reconnaissance a échoué : {_recognizer.RecogniseError}");
                    continue;
                }
                if (found.Species == 0)
                {
                    _last = null;
                    Say("Montre un Pokémon à la caméra…");
                    continue;
                }
                if (found.Species == 0)
                {
                    _last = null;
                    unsure = 0;
                    Say("Montre un Pokémon à la caméra…");
                    continue;
                }
                var name = DexCatalog.All[Math.Clamp(found.Species, 1, DexCatalog.Last) - 1].NameFr;
                if (found.Margin >= 4f || (found.Margin >= 1f && _last is not null && _last.Species == found.Species))
                {
                    await MainThread.InvokeOnMainThreadAsync(() => OnRecognisedAsync(found.Species));
                    _last = null;
                    return;
                }
                _last = found.Margin >= 1f ? found : null;
                unsure++;
                Say(unsure >= 4 ? $"Je ne reconnais pas ce Pokémon (meilleure piste : {name}, {found.Probability:P0}). Rapproche-toi ou change l'angle." : $"Analyse… ({name} ?)");
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception error)
            {
                AppLog.Warn("camera", $"Scan failed: {error.Message}");
                Say($"Erreur pendant l'analyse : {error.GetType().Name}: {error.Message}");
            }
        }
    }

    // A picture of about one megapixel is plenty for recognition and quick to handle.
    private static Size SmallResolution(CameraInfo camera)
    {
        var options = camera.SupportedResolutions;
        if (options.Count == 0) return default;
        return options.Where(r => r.Width >= 640 && r.Height >= 480).OrderBy(r => Math.Abs(r.Width * r.Height - 1_000_000)).FirstOrDefault(options[0]);
    }

    private async Task OnRecognisedAsync(int species)
    {
        _loop?.Cancel();
        _running = false;
        var line = DexCatalog.All[species - 1];
        _status.Text = $"C'est {line.NameFr} !";
        _speech = new CancellationTokenSource();
        var cancel = _speech.Token;
        _ = Task.Run(() => SpeakAsync(species, cancel, problem => MainThread.BeginInvokeOnMainThread(() => _status.Text = "Voix : " + problem)));
        // Open on the first game that has a French entry (the first game it appeared in; gens 1-4 have none, so the first one that does).
        string? start = null;
        try
        {
            var detail = await DexInfo.GetAsync(species);
            var french = detail?.Texts.GetValueOrDefault("fr");
            if (french is not null) start = VersionOrder.FirstOrDefault(french.ContainsKey);
        }
        catch (Exception error)
        {
            AppLog.Warn("camera", $"Start version failed: {error.Message}");
        }
        await Navigation.PushAsync(new PokedexEntryPage(DexCatalog.All, species - 1, null, _knownMoves, start));
    }

    // Name, category, types, the Pokémon it evolves from, then two Pokédex entries, as in the design.
    private static async Task SpeakAsync(int species, CancellationToken cancel, Action<string>? onProblem = null)
    {
        try
        {
            var line = DexCatalog.All[species - 1];
            var detail = await DexInfo.GetAsync(species);
            var text = new System.Text.StringBuilder(line.NameFr);
            var genus = detail?.Genus.GetValueOrDefault("fr");
            if (!string.IsNullOrWhiteSpace(genus)) text.Append($", le {genus}");
            var first = line.Type1 is >= 0 and < 18 ? TypeNames[line.Type1] : null;
            var second = line.Type2 is >= 0 and < 18 && line.Type2 != line.Type1 ? TypeNames[line.Type2] : null;
            if (first is not null) text.Append(second is null ? $". Il est de type {first}" : $". Il est de types {first} et {second}");
            if (detail is not null)
            {
                var parent = ParentOf(detail.Evolution, species);
                if (parent is > 0 and <= DexCatalog.Last) text.Append($". Il est la forme évoluée de {DexCatalog.All[parent - 1].NameFr}");
                var french = detail.Texts.GetValueOrDefault("fr") ?? [];
                var read = new List<string>();
                foreach (var version in VersionOrder)
                {
                    if (!french.TryGetValue(version, out var entry) || read.Contains(entry)) continue;
                    read.Add(entry);
                    if (read.Count == 2) break;
                }
                foreach (var entry in read) text.Append(". ").Append(entry);
            }
            var problem = await FrenchSpeech.Shared.SpeakAsync(text.ToString(), cancel, note => onProblem?.Invoke(note));
            if (problem is not null)
            {
                AppLog.Warn("camera", "Speech: " + problem);
                onProblem?.Invoke(problem + " : essai avec la lecture standard");
                // Fall back to the standard reader with whichever French voice it lists.
                var locales = await TextToSpeech.Default.GetLocalesAsync();
                var french = locales.Where(l => l.Language.StartsWith("fr", StringComparison.OrdinalIgnoreCase)).ToList();
                var voice = french.FirstOrDefault(l => l.Country.StartsWith("FR", StringComparison.OrdinalIgnoreCase)) ?? french.FirstOrDefault();
                onProblem?.Invoke($"{locales.Count()} voix, {french.Count} françaises");
                await TextToSpeech.Default.SpeakAsync(text.ToString(), new SpeechOptions { Locale = voice }, cancel);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            AppLog.Warn("camera", $"Speech failed: {error.Message}");
        }
    }

    private static int ParentOf(EvoNode node, int species)
    {
        foreach (var next in node.Next)
        {
            if (next.Species == species) return node.Species;
            var deeper = ParentOf(next, species);
            if (deeper > 0) return deeper;
        }
        return 0;
    }
}
