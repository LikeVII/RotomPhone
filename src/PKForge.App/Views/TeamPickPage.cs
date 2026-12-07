using PKForge.Domain;
using PKForge.App.Services;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>The boxes of the new Pokémon screen, used to choose a Pokémon for the profile team: one tap on a Pokémon picks it and goes back.</summary>
public sealed class TeamPickPage : ContentPage
{
    private readonly PokemonBoxesView _boxes;
    private readonly IBankService _bank;
    private readonly ISpriteService _sprites;
    private readonly Action<BankEntry> _picked;
    private readonly bool _ask;

    /// <param name="ask">When true a tap first asks: add it, or look at its summary.</param>
    public TeamPickPage(IBankService bank, ISpriteService sprites, Action<BankEntry> picked, bool ask = false)
    {
        _bank = bank;
        _sprites = sprites;
        _picked = picked;
        _ask = ask;
        BackgroundColor = Color.FromArgb("#8FD0B5");
        SafeAreaEdges = SafeAreaEdges.None;
        NavigationPage.SetHasNavigationBar(this, false);
        _boxes = new PokemonBoxesView(bank, sprites)
        {
            OpenSummary = entry => _ = ChosenAsync(entry),
        };
        Content = new Grid { SafeAreaEdges = SafeAreaEdges.None, Children = { _boxes } };
        _ = RotomAssets.WarmAsync(PokemonBoxesView.AssetNames.Select(n => n.StartsWith("rotomphone/", StringComparison.Ordinal) ? n : $"rotomphone/{n}"))
            .ContinueWith(_ => MainThread.BeginInvokeOnMainThread(_boxes.InvalidateSurface));
    }

    private async Task ChosenAsync(BankEntry entry)
    {
        if (_ask)
        {
            var choice = await DisplayActionSheetAsync("Ce Pokémon", "Annuler", null, "Ajouter à l'équipe", "Voir le résumé");
            if (choice == "Voir le résumé")
            {
                try
                {
                    var services = IPlatformApplication.Current!.Services;
                    var engine = services.GetRequiredService<ISaveEngine>();
                    var summaries = services.GetRequiredService<IMonSummaryService>();
                    var all = _bank.GetAll().OrderBy(e => e.Box).ThenBy(e => e.Slot).ToList();
                    var index = Math.Max(0, all.FindIndex(e => e.Id == entry.Id));
                    await Navigation.PushAsync(new PokemonSummaryPage(all, index, e => SummaryLoaders.FromBank(_bank, engine, summaries, e, false), _sprites, _ => { }));
                }
                catch (Exception error)
                {
                    AppLog.Warn("team", $"Opening the summary failed: {error.Message}");
                }
                return;
            }
            if (choice != "Ajouter à l'équipe") return;
        }
        _picked(entry);
        await Navigation.PopAsync();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _boxes.Refresh();
    }

    protected override void OnDisappearing()
    {
        _boxes.Pause();
        base.OnDisappearing();
    }
}
