using PKForge.App.Services;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Views;

/// <summary>What the Pokéwalker needs to know about the Pokémon it leaves with.</summary>
internal sealed record WalkerPokemon(int Species, string Name, int Level, int Friendship, bool Shiny, int Form, int Box = -1, int Slot = -1, Guid? BankId = null);

/// <summary>
/// The boxes of the app (or of a game save), used to choose who goes for the walk: the Pokémon that cannot go (eggs, Megas, species without
/// pictures) are drawn black and do nothing when tapped.
/// </summary>
internal sealed class WalkerBoxesPage : ContentPage
{
    private readonly TaskCompletionSource<WalkerPokemon?> _result = new();
    private readonly PokemonBoxesView _boxes;
    private readonly IBankService? _bank;
    private readonly ISaveEngineSession? _session;
    private readonly HashSet<Guid> _allowed = [];
    private readonly Label _hint;
    private WalkerPokemon? _chosen;
    private IReadOnlyList<SlotSummary> _slots = [];
    private readonly Dictionary<Guid, SlotSummary> _bySave = [];

    public Task<WalkerPokemon?> Result => _result.Task;

    /// <summary>The boxes of the app.</summary>
    public WalkerBoxesPage(IBankService bank, ISpriteService sprites) : this(sprites, bank, null, null, "")
    {
    }

    /// <summary>The boxes and the team of an open game save.</summary>
    public WalkerBoxesPage(IBankService bank, ISpriteService sprites, ISaveSessionService sessions) : this(sprites, bank, sessions.CurrentSession, sessions.Current, sessions.Current?.Document.DisplayName ?? "Sauvegarde")
    {
    }

    private WalkerBoxesPage(ISpriteService sprites, IBankService bank, ISaveEngineSession? session, SaveSession? current, string saveName)
    {
        _bank = bank;
        _session = session;
        NavigationPage.SetHasNavigationBar(this, false);
        BackgroundColor = Color.FromArgb("#8FD0B5");
        SafeAreaEdges = SafeAreaEdges.None;
        _ = RotomAssets.WarmAsync(PokemonBoxesView.AssetNames.Select(n => n.StartsWith("rotomphone/", StringComparison.Ordinal) ? n : $"rotomphone/{n}"));

        _boxes = new PokemonBoxesView(bank, sprites)
        {
            OpenSummary = entry => ChooseBank(entry),
            SaveCellTapped = (box, slot, entry) => ChooseSave(box, slot, entry),
        };
        if (current is not null)
        {
            _slots = current.Snapshot.Slots.ToArray();
            foreach (var s in _slots.Where(s => s.Species is > 0))
            {
                var id = PokemonBoxesView.SaveCellId(s.Box, s.Slot);
                _bySave[id] = s;
                if (WalkerArt.CanWalk(s.Species!.Value, s.Form, s.IsEgg)) _allowed.Add(id);
            }
            _boxes.SetSave(_slots, current.Snapshot.Generation, saveName);
            _boxes.SetMatches(_allowed);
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
        _hint = new Label
        {
            Text = "Choisis le Pokémon de la balade", FontFamily = ShinyUi.FontName, FontSize = 16, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center,
            LineBreakMode = LineBreakMode.TailTruncation, Shadow = new Shadow { Brush = Brush.Black, Opacity = 0.5f, Radius = 4, Offset = new Point(0, 1) },
        };
        var bar = new HorizontalStackLayout { Spacing = 12, Margin = new Thickness(14, 40, 14, 0), VerticalOptions = LayoutOptions.Start, InputTransparent = false };
        bar.Add(back);
        bar.Add(_hint);
        var root = new Grid { SafeAreaEdges = SafeAreaEdges.None };
        root.Add(_boxes);
        root.Add(bar);
        Content = root;
    }

    /// <summary>True when the bank entry can go: hatched, with pictures, not in a Mega or Primal state.</summary>
    private bool BankEntryCanWalk(BankEntry entry)
    {
        if (!WalkerArt.CanWalk(entry.Info.Species, entry.Info.Form, false)) return false;
        try
        {
            return EntityBytes.Parse(_bank!.GetData(entry.Id), entry.Info.Format) is { IsEgg: false };
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void ChooseBank(BankEntry entry)
    {
        if (!_allowed.Contains(entry.Id)) return;
        var info = entry.Info;
        var name = DexCatalog.All.FirstOrDefault(l => l.Number == info.Species)?.NameFr ?? $"#{info.Species}";
        var nick = string.IsNullOrWhiteSpace(info.Nickname) ? name : info.Nickname;
        Finish(new WalkerPokemon(info.Species, nick, Math.Max(1, info.Level), 70, info.Shiny, info.Form, -1, -1, entry.Id));
    }

    private void ChooseSave(int box, int slot, BankEntry entry)
    {
        var id = PokemonBoxesView.SaveCellId(box, slot);
        if (!_allowed.Contains(id) || !_bySave.TryGetValue(id, out var summary) || _session is null) return;
        var level = 5;
        var friendship = 70;
        try
        {
            var detail = _session.ReadEntity(box, slot);
            if (detail.IsEmpty) return;
            level = detail.Level;
            friendship = detail.Friendship;
        }
        catch (Exception)
        {
            // keep the defaults: the walk does not depend on them
        }
        var name = DexCatalog.All.FirstOrDefault(l => l.Number == summary.Species)?.NameFr ?? $"#{summary.Species}";
        var chosen = string.IsNullOrWhiteSpace(summary.Nickname) ? name : summary.Nickname!;
        Finish(new WalkerPokemon(summary.Species!.Value, chosen, level, Math.Clamp(friendship, 0, 255), summary.IsShiny, summary.Form, box, slot));
    }

    private void Finish(WalkerPokemon mon)
    {
        _chosen = mon;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try { await Navigation.PopAsync(); }
            catch (InvalidOperationException) { _result.TrySetResult(mon); }
        });
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_session is null)
        {
            _boxes.Refresh();
            _allowed.Clear();
            foreach (var entry in _bank!.GetAll())
                if (BankEntryCanWalk(entry)) _allowed.Add(entry.Id);
            _boxes.SetMatches(_allowed);
        }
    }

    protected override void OnDisappearing()
    {
        _boxes.Pause();
        _result.TrySetResult(_chosen);
        base.OnDisappearing();
    }
}
