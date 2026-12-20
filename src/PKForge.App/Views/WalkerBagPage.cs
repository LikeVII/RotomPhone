using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>The walker's bag: what the walks brought back and no save could take yet.</summary>
internal sealed class WalkerBagPage : ContentPage
{
    private readonly Label _content = new() { TextColor = Colors.White, FontSize = 17, LineBreakMode = LineBreakMode.WordWrap };
    private readonly Label _status = new() { TextColor = Color.FromArgb("#9AD7A8"), FontSize = 14 };

    public WalkerBagPage()
    {
        BackgroundColor = Color.FromArgb("#1D1E1B");
        var place = new Button { Text = "Les ranger dans la save ouverte", BackgroundColor = Color.FromArgb("#23A04F"), TextColor = Colors.White };
        place.Clicked += async (_, _) => await PlaceAsync();
        var close = new Button { Text = "Fermer", BackgroundColor = Color.FromArgb("#3A3B36"), TextColor = Colors.White };
        close.Clicked += async (_, _) => await Navigation.PopModalAsync();
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                SafeAreaEdges = SafeAreaEdges.Default,
                Padding = new Thickness(20, 24), Spacing = 14,
                Children =
                {
                    new Label { Text = "Sac du Pokéwalker", TextColor = Colors.White, FontSize = 24, FontAttributes = FontAttributes.Bold },
                    new Label { Text = "Ici attendent les objets et les Pokémon rapportés qui n'ont pas pu entrer dans une save.", TextColor = Color.FromArgb("#B8B8AC"), FontSize = 14 },
                    _content, _status, place, close,
                },
            },
        };
        Refresh();
    }

    private void Refresh()
    {
        var bag = WalkerBag.Load();
        _content.Text = bag.Count == 0 ? "Le sac est vide." : bag.Describe();
    }

    private async Task PlaceAsync()
    {
        var services = IPlatformApplication.Current?.Services;
        var session = services?.GetService<ISaveSessionService>()?.CurrentSession;
        var bag = WalkerBag.Load();
        if (services is null || session is null)
        {
            _status.Text = "Ouvre d'abord une save (« + » puis une save HGSS de l'app).";
            return;
        }
        if (bag.Count == 0)
        {
            _status.Text = "Le sac est vide.";
            return;
        }
        var (placed, left) = bag.PlaceInto(session, services.GetService<ILegalizerService>());
        var text = placed.Count > 0 ? "Rangé : " + string.Join(", ", placed) + "." : "Rien n'a pu être rangé dans cette save.";
        if (placed.Count > 0)
        {
            var error = await WalkerSaves.SaveAsync(services);
            text += error is null ? "\nSave enregistrée." : "\n" + error;
        }
        if (left.Count > 0) text += "\nResté dans le sac : " + string.Join(", ", left) + ".";
        _status.Text = text;
        Refresh();
    }
}
