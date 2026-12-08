using PKForge.App.Services;
using PKForge.App.ViewModels;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>Which game of the profile a page is about (region "alola", game "ultrasun").</summary>
public sealed record ProfileGameRef(string Region, string Game);

/// <summary>
/// The menu of one game: every imported save of it, the prime save first, each with its own small profile.
/// The player imports a save from here; importing the same trainer again updates that save.
/// A temporary layout until this screen is designed.
/// </summary>
public sealed class RotomGamePage : ContentPage
{
    private static readonly Color Teal = Color.FromArgb("#006e72");
    private static readonly Color Navy = Color.FromArgb("#243642");
    private static readonly Color Pill = Color.FromArgb("#eef7ff");
    private static readonly Color Beige = Color.FromArgb("#e3d2c3");
    private static readonly Color Red = Color.FromArgb("#ee2b25");

    private readonly SaveLibrary _library;
    private readonly ISaveEngine _engine;
    private readonly IDocumentPicker _picker;
    private readonly ISaveFileAccess _files;
    private readonly ProfileGameRef _game;
    private readonly ProfileRegion _region;
    private readonly ProfileGame _profileGame;
    private readonly VerticalStackLayout _list = new() { Spacing = 14 };
    private bool _busy;
    private Guid? _openedId;

    public RotomGamePage(ProfileGameRef game, SaveLibrary library, ISaveEngine engine, IDocumentPicker picker, ISaveFileAccess files)
    {
        _game = game;
        _library = library;
        _engine = engine;
        _picker = picker;
        _files = files;
        _region = ProfileCatalog.Regions.First(r => r.Id == game.Region);
        _profileGame = _region.Games.First(g => g.Id == game.Game);
        BackgroundColor = Teal;
        NavigationPage.SetHasNavigationBar(this, false);

        var import = new Button
        {
            Text = "Importer une sauvegarde",
            FontFamily = "RotomUI",
            FontSize = 20,
            TextColor = Colors.White,
            BackgroundColor = Red,
            CornerRadius = 26,
            HeightRequest = 56,
        };
        import.Clicked += async (_, _) => await ImportAsync();

        var icon = new Image
        {
            Source = ImageSource.FromStream(async _ => (Stream?)await FileSystem.OpenAppPackageFileAsync(ProfileCatalog.GameAsset(game.Region, game.Game))),
            HeightRequest = 110,
            WidthRequest = 110,
            Aspect = Aspect.AspectFit,
            HorizontalOptions = LayoutOptions.Center,
        };

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(20, 48, 20, 36),
                Spacing = 16,
                Children =
                {
                    icon,
                    Text(GameName, 30, Colors.White, TextAlignment.Center),
                    Text("Sauvegardes de ce jeu", 16, Beige, TextAlignment.Center),
                    import,
                    _list,
                },
            },
        };
    }

    private string GameName => RotomOrigin.Game(_profileGame.Versions[0]);

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Rebuild();
        // Back from the boxes of a save: its numbers may have changed, so they are read again.
        if (_openedId is { } opened)
        {
            _openedId = null;
            _ = Task.Run(() => _library.Refresh(opened)).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(Rebuild));
        }
    }

    private static Label Text(string text, double size, Color color, TextAlignment align = TextAlignment.Start, bool bold = false) => new()
    {
        Text = text,
        FontFamily = "RotomUI",
        FontSize = size,
        TextColor = color,
        HorizontalTextAlignment = align,
        FontAttributes = bold ? FontAttributes.Bold : FontAttributes.None,
    };

    private void Rebuild()
    {
        _list.Children.Clear();
        var saves = _library.ForGame(_game.Region, _game.Game);
        if (saves.Count == 0)
        {
            _list.Children.Add(Text("Aucune sauvegarde pour ce jeu pour le moment.", 16, Pill, TextAlignment.Center));
            return;
        }
        foreach (var save in saves) _list.Children.Add(Card(save));
    }

    /// <summary>The small profile of one save.</summary>
    private View Card(SaveEntry save)
    {
        var regionCaught = save.Caught.Count(species => ProfileCatalog.InDex(_game.Region, species));
        var lines = new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                Text(save.DisplayName, 24, Colors.White, bold: true),
                Text(save.DisplayName == save.Trainer ? "" : $"Dresseur : {save.Trainer}", 14, Beige),
                Text($"ID : {save.TID:00000}", 16, Pill),
                Text($"Temps de jeu : {save.PlayTime}", 16, Pill),
                Text($"{_region.Title} : {regionCaught}/{ProfileCatalog.Total(_game.Region)}", 16, Pill),
                Text($"Pokémon capturés : {save.Caught.Length}  ·  vus : {save.Seen.Length}", 16, Pill),
                Text(BadgeLine(save), 16, Beige),
                Text($"Mise à jour le {save.UpdatedUtc.ToLocalTime():dd/MM/yyyy HH:mm}", 13, Beige),
            },
        };
        var stack = new VerticalStackLayout { Spacing = 8 };
        if (save.IsPrime)
            stack.Add(new Border
            {
                BackgroundColor = Red,
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 14 },
                Padding = new Thickness(12, 4),
                HorizontalOptions = LayoutOptions.Start,
                Content = Text("SAUVEGARDE PRINCIPALE", 12, Colors.White, bold: true),
            });
        stack.Add(lines);
        var card = new Border
        {
            BackgroundColor = Navy,
            Stroke = save.IsPrime ? Beige : Colors.Transparent,
            StrokeThickness = save.IsPrime ? 3 : 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 26 },
            Padding = new Thickness(20),
            Content = stack,
        };
        card.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await OpenActionsAsync(save)) });
        return card;
    }

    private string BadgeLine(SaveEntry save)
    {
        if (!ProfileCatalog.BadgesReadable(_game.Region, _game.Game)) return "Badges : pas encore lus pour ce jeu";
        var count = (save.Badges ?? []).Count(b => b.StartsWith(_game.Region + "/", StringComparison.Ordinal));
        return $"Badges : {count}/{_region.Badges.Length}";
    }

    private async Task OpenActionsAsync(SaveEntry save)
    {
        var open = "Ouvrir les boîtes";
        var prime = "Définir comme sauvegarde principale";
        var delete = "Supprimer cette sauvegarde";
        var rename = "Renommer dans l'app";
        var choice = save.IsPrime
            ? await DisplayActionSheetAsync(save.DisplayName, "Annuler", delete, open, rename)
            : await DisplayActionSheetAsync(save.DisplayName, "Annuler", delete, open, rename, prime);
        if (choice == rename)
        {
            var name = await DisplayPromptAsync("Renommer la sauvegarde",
                "Ce nom n'est visible que dans Rotom Phone. Le fichier de la sauvegarde ne change pas. Laisse vide pour reprendre le nom du dresseur.",
                "OK", "Annuler", save.Trainer, 30, null, save.CustomName ?? "");
            if (name is null) return;
            _library.Rename(save.Id, name);
            Rebuild();
        }
        else if (choice == open)
        {
            await OpenBoxesAsync(save);
        }
        else if (choice == prime)
        {
            _library.SetPrime(save.Id);
            Rebuild();
        }
        else if (choice == delete)
        {
            var confirmed = await DisplayAlertAsync("Supprimer ?",
                $"La copie de la sauvegarde « {save.DisplayName} » sera supprimée de Rotom Phone. Le fichier d'origine n'est pas touché.", "Supprimer", "Annuler");
            if (!confirmed) return;
            _library.Delete(save.Id);
            Rebuild();
        }
    }

    /// <summary>
    /// Opens the stored copy of a save in the box screen of PKForge. Writes there keep PKForge's own safety:
    /// the file is checked and a restore point is made before each change. Only the copy kept by the app
    /// changes; the original file, wherever it came from, is never touched.
    /// </summary>
    private async Task OpenBoxesAsync(SaveEntry save)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var services = IPlatformApplication.Current?.Services ?? throw new InvalidOperationException("MAUI services are unavailable.");
            var sessions = services.GetRequiredService<ISaveSessionService>();
            await sessions.OpenAsync(new PickedDocument(LibrarySaveAccess.IdFor(save), save.EngineHint ?? save.SourceName));
            _openedId = save.Id;
            await Navigation.PushAsync(new SaveBoxesPage(services.GetRequiredService<IBankService>(), services.GetRequiredService<ISpriteService>(), sessions, services.GetRequiredService<ISaveEngine>()));
        }
        catch (Exception error)
        {
            AppLog.Warn("saves", $"Opening the boxes of a stored save failed: {error.Message}");
            await DisplayAlertAsync("Ouverture impossible", "Les boîtes de cette sauvegarde n'ont pas pu être ouvertes.", "OK");
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ImportAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var document = await _picker.PickSaveAsync();
            if (document is null) return;
            var bytes = await _files.ReadAsync(document.DocumentId);

            // The file says which game it comes from; ask before filing it under another one.
            var described = _engine.TryDescribe(bytes, document.DisplayName);
            if (described is not null)
            {
                var guess = SaveGames.Resolve(described.GameName);
                if (guess.Count > 0 && !guess.Contains((_game.Region, _game.Game)))
                {
                    var go = await DisplayAlertAsync("Un autre jeu ?",
                        $"Cette sauvegarde ressemble à « {described.GameName} ». L'importer dans {GameName} quand même ?", "Importer", "Annuler");
                    if (!go) return;
                }
            }

            var hint = described?.GameName;
            var result = await Task.Run(() => _library.Import(bytes, document.DisplayName, hint, SaveFormat.Auto, _game.Region, _game.Game, GameName));
            Rebuild();
            var message = result.Kind == ImportKind.Updated
                ? $"La sauvegarde de {result.Entry.Trainer} a été mise à jour."
                : result.Entry.IsPrime
                    ? $"La sauvegarde de {result.Entry.Trainer} est ajoutée et devient la sauvegarde principale de {GameName}."
                    : $"La sauvegarde de {result.Entry.Trainer} est ajoutée. La sauvegarde principale de {GameName} ne change pas.";
            await DisplayAlertAsync("Importation terminée", message, "OK");
        }
        catch (Exception error)
        {
            AppLog.Warn("saves", $"Import failed: {error.Message}");
            await DisplayAlertAsync("Importation impossible", "Cette sauvegarde n'a pas pu être lue.", "OK");
        }
        finally
        {
            _busy = false;
        }
    }
}
