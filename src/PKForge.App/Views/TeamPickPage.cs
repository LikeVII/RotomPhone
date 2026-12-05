using PKForge.Domain;
using PKForge.App.Services;
using SkiaSharp.Views.Maui.Controls;

namespace PKForge.App.Views;

/// <summary>The boxes of the new Pokémon screen, used to choose a Pokémon for the profile team: one tap on a Pokémon picks it and goes back.</summary>
public sealed class TeamPickPage : ContentPage
{
    private readonly PokemonBoxesView _boxes;

    public TeamPickPage(IBankService bank, ISpriteService sprites, Action<BankEntry> picked)
    {
        BackgroundColor = Color.FromArgb("#8FD0B5");
        SafeAreaEdges = SafeAreaEdges.None;
        NavigationPage.SetHasNavigationBar(this, false);
        _boxes = new PokemonBoxesView(bank, sprites)
        {
            OpenSummary = entry =>
            {
                picked(entry);
                _ = Navigation.PopAsync();
            },
        };
        Content = new Grid { SafeAreaEdges = SafeAreaEdges.None, Children = { _boxes } };
        _ = RotomAssets.WarmAsync(PokemonBoxesView.AssetNames.Select(n => n.StartsWith("rotomphone/", StringComparison.Ordinal) ? n : $"rotomphone/{n}"))
            .ContinueWith(_ => MainThread.BeginInvokeOnMainThread(_boxes.InvalidateSurface));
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
