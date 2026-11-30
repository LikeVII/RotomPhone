using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>
/// The boxes of a game save, drawn like the Pokémon screen: every box with its Pokémon and, above them, a small box with the team.
/// Nothing here changes the save. Tapping a Pokémon offers to clone it into the boxes of the app, tapping the name of a box
/// (or "Équipe") offers to clone the whole box, so Pokémon of other saves can be seen and brought over.
/// </summary>
public sealed class SaveBoxesPage : ContentPage
{
    private readonly IBankService _bank;
    private readonly ISaveSessionService _sessions;
    private readonly ISaveEngine _engine;
    private readonly PokemonBoxesView _boxes;
    private readonly Label _toast;
    private readonly string _saveName;
    private IReadOnlyList<SlotSummary> _slots = [];
    private int _toastToken;

    public SaveBoxesPage(IBankService bank, ISpriteService sprites, ISaveSessionService sessions, ISaveEngine engine)
    {
        _bank = bank;
        _sessions = sessions;
        _engine = engine;
        NavigationPage.SetHasNavigationBar(this, false);
        BackgroundColor = Color.FromArgb("#8FD0B5");
        _ = RotomAssets.WarmAsync(PokemonBoxesView.AssetNames);

        var current = sessions.Current;
        _saveName = current?.Document.DisplayName ?? "Sauvegarde";
        _boxes = new PokemonBoxesView(bank, sprites)
        {
            SaveCellTapped = (box, slot, entry) => _ = CloneAsync([(box, slot)], string.IsNullOrWhiteSpace(entry.Info.Nickname) ? "ce Pokémon" : entry.Info.Nickname),
            SaveBoxTapped = box => _ = CloneBoxAsync(box),
        };
        if (current is not null)
        {
            _slots = current.Snapshot.Slots.ToArray();
            _boxes.SetSave(_slots, current.Snapshot.Generation, _saveName);
        }

        var back = new Border
        {
            BackgroundColor = Color.FromArgb("#E6FFFFFF"), StrokeThickness = 0, WidthRequest = 46, HeightRequest = 46,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 23 },
            Content = new Label { Text = "‹", FontSize = 30, TextColor = Color.FromArgb("#2B3A42"), HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
        };
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await Navigation.PopAsync();
        back.GestureRecognizers.Add(tap);
        var title = new Label
        {
            Text = _saveName, FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation, Shadow = new Shadow { Brush = Brush.Black, Opacity = 0.5f, Radius = 4, Offset = new Point(0, 1) },
        };
        var bar = new HorizontalStackLayout { Spacing = 12, Margin = new Thickness(14, 40, 14, 0), VerticalOptions = LayoutOptions.Start, InputTransparent = false };
        bar.Add(back);
        bar.Add(title);

        _toast = new Label
        {
            FontFamily = ShinyUi.FontName, FontSize = 15, TextColor = Colors.White, BackgroundColor = Color.FromArgb("#CC2B3A42"), Padding = new Thickness(18, 10),
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.End, Margin = new Thickness(20, 0, 20, 60), IsVisible = false, HorizontalTextAlignment = TextAlignment.Center,
        };

        var root = new Grid();
        root.Add(_boxes);
        root.Add(bar);
        root.Add(_toast);
        Content = root;
    }

    private static string BoxLabel(int box) => box < 0 ? "l'Équipe" : $"la Boîte {box + 1}";

    private async Task CloneBoxAsync(int box)
    {
        var targets = _slots.Where(s => s.Box == box && s.Species is > 0).Select(s => (s.Box, s.Slot)).ToList();
        if (targets.Count == 0)
        {
            Toast(box < 0 ? "L'équipe est vide." : "Cette boîte est vide.");
            return;
        }
        var ok = await DisplayAlertAsync("Cloner la boîte", $"Cloner les {targets.Count} Pokémon de {BoxLabel(box)} dans les boîtes de l'app ? Les originaux restent dans la sauvegarde.", "Cloner", "Annuler");
        if (ok) await CloneAsync(targets, null);
    }

    /// <summary>Copies Pokémon of the save into the Bank. With a name, asks first (a single Pokémon).</summary>
    private async Task CloneAsync(IReadOnlyList<(int Box, int Slot)> targets, string? askName)
    {
        if (askName is not null)
        {
            var ok = await DisplayAlertAsync("Cloner", $"Cloner {askName} dans les boîtes de l'app ? L'original reste dans la sauvegarde.", "Cloner", "Annuler");
            if (!ok) return;
        }

        var session = _sessions.CurrentSession;
        if (session is null)
        {
            Toast("La sauvegarde n'est plus ouverte.");
            return;
        }

        var done = 0;
        foreach (var (box, slot) in targets)
        {
            try
            {
                var export = session.ExportSlot(box, slot);
                var info = _engine.TryDescribeEntity(export.Data, _saveName, export.Format);
                if (info is null) continue;
                _bank.Add(export.Data, info);
                done++;
            }
            catch (Exception error)
            {
                AppLog.Warn("saves", $"Cloning a Pokémon failed: {error.Message}");
            }
        }
        Toast(done == 0 ? "Impossible de cloner." : done == 1 ? "1 Pokémon cloné dans les boîtes." : $"{done} Pokémon clonés dans les boîtes.");
    }

    private void Toast(string text)
    {
        var token = ++_toastToken;
        _toast.Text = text;
        _toast.IsVisible = true;
        Dispatcher.StartTimer(TimeSpan.FromSeconds(2.8), () =>
        {
            if (token == _toastToken) _toast.IsVisible = false;
            return false;
        });
    }
}
