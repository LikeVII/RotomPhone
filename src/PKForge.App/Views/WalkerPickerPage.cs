using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>What the Pokéwalker needs to know about the Pokémon it leaves with.</summary>
internal sealed record WalkerPokemon(int Species, string Name, int Level, int Friendship, bool Shiny, int Form, int Box = -1, int Slot = -1);

/// <summary>The Pokémon of the open save, to choose who goes for the walk. The Pokémon leaves its box once the walk starts (see WalkerTrip).</summary>
internal sealed class WalkerPickerPage : ContentPage
{
    private readonly TaskCompletionSource<WalkerPokemon?> _result = new();
    private readonly ISaveEngineSession _session;
    private readonly List<SlotSummary> _slots;
    private readonly VerticalStackLayout _list = new() { Spacing = 6, Padding = new Thickness(16, 8) };

    public Task<WalkerPokemon?> Result => _result.Task;

    /// <summary>The Pokémon the Pokéwalker can carry (species 1 to 493, no eggs) of the open save; empty when no save is open.</summary>
    public static List<SlotSummary> Candidates(ISaveEngineSession? session) =>
        session?.Snapshot.Slots.Where(s => s.Species is >= 1 and <= 493 && !s.IsEgg).ToList() ?? [];

    public WalkerPickerPage(ISaveEngineSession session, List<SlotSummary> slots)
    {
        _session = session;
        _slots = slots;
        BackgroundColor = Color.FromArgb("#1D1E1B");
        var search = new SearchBar { Placeholder = "Chercher un Pokémon", TextColor = Colors.White, PlaceholderColor = Color.FromArgb("#9A9A90") };
        search.TextChanged += (_, e) => Fill(e.NewTextValue ?? "");
        var cancel = new Button { Text = "Annuler", BackgroundColor = Color.FromArgb("#3A3B36"), TextColor = Colors.White, Margin = new Thickness(16, 8) };
        cancel.Clicked += async (_, _) => await Close(null);
        Content = new Grid
        {
            SafeAreaEdges = SafeAreaEdges.Default,
            RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) },
            Children = { search, new ScrollView { Content = _list }.Row(1), cancel.Row(2) },
        };
        Fill("");
    }

    private static string NameOf(SlotSummary s)
    {
        var line = DexCatalog.All.FirstOrDefault(l => l.Number == s.Species);
        return line?.NameFr ?? $"#{s.Species}";
    }

    private void Fill(string filter)
    {
        _list.Children.Clear();
        var shown = 0;
        foreach (var slot in _slots)
        {
            var name = NameOf(slot);
            var label = string.IsNullOrWhiteSpace(slot.Nickname) || slot.Nickname == name ? name : $"{slot.Nickname} ({name})";
            if (filter.Length > 0 && !label.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            if (++shown > 150) break;
            var row = new Border
            {
                BackgroundColor = Color.FromArgb("#2B2C28"),
                Padding = new Thickness(14, 10),
                StrokeThickness = 0,
                Content = new Label
                {
                    Text = $"{label}{(slot.IsShiny ? "  ★" : "")}   ·   boîte {slot.Box + 1}",
                    TextColor = Colors.White,
                    FontSize = 16,
                },
            };
            var captured = slot;
            row.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await Choose(captured)) });
            _list.Children.Add(row);
        }
        if (shown == 0) _list.Children.Add(new Label { Text = "Aucun Pokémon trouvé.", TextColor = Colors.White, Margin = new Thickness(0, 20) });
    }

    private async Task Choose(SlotSummary slot)
    {
        var level = 5;
        var friendship = 70;
        try
        {
            var detail = _session.ReadEntity(slot.Box, slot.Slot);
            level = detail.Level;
            friendship = detail.Friendship;
        }
        catch (Exception)
        {
            // keep the defaults: the walk does not depend on them
        }
        var name = NameOf(slot);
        var chosen = string.IsNullOrWhiteSpace(slot.Nickname) ? name : slot.Nickname!;
        await Close(new WalkerPokemon(slot.Species!.Value, chosen, level, Math.Clamp(friendship, 0, 255), slot.IsShiny, slot.Form, slot.Box, slot.Slot));
    }

    private async Task Close(WalkerPokemon? pokemon)
    {
        _result.TrySetResult(pokemon);
        await Navigation.PopModalAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        _result.TrySetResult(null);
        return base.OnBackButtonPressed();
    }
}

internal static class GridRowExtensions
{
    public static T Row<T>(this T view, int row) where T : View
    {
        Grid.SetRow(view, row);
        return view;
    }
}
