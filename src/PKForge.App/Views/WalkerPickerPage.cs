using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>What the Pokéwalker needs to know about the Pokémon it leaves with.</summary>
internal sealed record WalkerPokemon(int Species, string Name, int Level, int Friendship, bool Shiny, int Form, int Box = -1, int Slot = -1, Guid? BankId = null);

/// <summary>The Pokémon of the open save, to choose who goes for the walk. The Pokémon leaves its box once the walk starts (see WalkerTrip).</summary>
internal sealed class WalkerPickerPage : ContentPage
{
    private readonly TaskCompletionSource<WalkerPokemon?> _result = new();
    private readonly List<(string Label, Func<WalkerPokemon> Make)> _rows = [];
    private readonly VerticalStackLayout _list = new() { Spacing = 6, Padding = new Thickness(16, 8) };

    public Task<WalkerPokemon?> Result => _result.Task;

    /// <summary>The Pokémon the Pokéwalker can carry (species with pictures, no eggs) of the open save; empty when no save is open.</summary>
    public static List<SlotSummary> Candidates(ISaveEngineSession? session) =>
        session?.Snapshot.Slots.Where(s => s.Species is { } sp && WalkerArt.Supported(sp) && !s.IsEgg).ToList() ?? [];

    /// <summary>The Pokémon of the app's own boxes (the bank), gen 1-4 species only.</summary>
    public static List<BankEntry> BankCandidates(IBankService bank) =>
        bank.GetAll().Where(e => WalkerArt.Supported(e.Info.Species)).OrderBy(e => e.Box).ThenBy(e => e.Slot).ToList();

    public WalkerPickerPage(IBankService bank, List<BankEntry> entries)
    {
        foreach (var entry in entries)
        {
            var name = DexCatalog.All.FirstOrDefault(l => l.Number == entry.Info.Species)?.NameFr ?? $"#{entry.Info.Species}";
            var nick = string.IsNullOrWhiteSpace(entry.Info.Nickname) ? name : entry.Info.Nickname;
            var label = nick == name ? name : $"{nick} ({name})";
            var captured = entry;
            _rows.Add(($"{label}{(entry.Info.Shiny ? "  ★" : "")}   ·   niv. {entry.Info.Level}   ·   boîte {entry.Box + 1}",
                () => new WalkerPokemon(captured.Info.Species, nick, Math.Max(1, captured.Info.Level), 70, captured.Info.Shiny, captured.Info.Form, -1, -1, captured.Id)));
        }
        Build();
    }

    public WalkerPickerPage(ISaveEngineSession session, List<SlotSummary> slots)
    {
        foreach (var slot in slots)
        {
            var name = NameOf(slot);
            var label = string.IsNullOrWhiteSpace(slot.Nickname) || slot.Nickname == name ? name : $"{slot.Nickname} ({name})";
            var captured = slot;
            _rows.Add(($"{label}{(slot.IsShiny ? "  ★" : "")}   ·   boîte {slot.Box + 1}", () => MakeFromSlot(session, captured)));
        }
        Build();
    }

    private void Build()
    {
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
        foreach (var (label, make) in _rows)
        {
            if (filter.Length > 0 && !label.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            if (++shown > 150) break;
            var row = new Border
            {
                BackgroundColor = Color.FromArgb("#2B2C28"),
                Padding = new Thickness(14, 10),
                StrokeThickness = 0,
                Content = new Label { Text = label, TextColor = Colors.White, FontSize = 16 },
            };
            var captured = make;
            row.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await Close(captured())) });
            _list.Children.Add(row);
        }
        if (shown == 0) _list.Children.Add(new Label { Text = "Aucun Pokémon trouvé.", TextColor = Colors.White, Margin = new Thickness(0, 20) });
    }

    private static WalkerPokemon MakeFromSlot(ISaveEngineSession session, SlotSummary slot)
    {
        var level = 5;
        var friendship = 70;
        try
        {
            var detail = session.ReadEntity(slot.Box, slot.Slot);
            level = detail.Level;
            friendship = detail.Friendship;
        }
        catch (Exception)
        {
            // keep the defaults: the walk does not depend on them
        }
        var name = NameOf(slot);
        var chosen = string.IsNullOrWhiteSpace(slot.Nickname) ? name : slot.Nickname!;
        return new WalkerPokemon(slot.Species!.Value, chosen, level, Math.Clamp(friendship, 0, 255), slot.IsShiny, slot.Form, slot.Box, slot.Slot);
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
