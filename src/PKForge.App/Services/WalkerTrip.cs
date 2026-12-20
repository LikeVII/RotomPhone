using System.Text.Json;
using PKForge.App.Views;
using PKForge.Domain;
using PKForge.Engine;

namespace PKForge.App.Services;

/// <summary>
/// The Pokémon that left a box for the walker. It keeps a full copy of the Pokémon while it is away; on return the copy goes back
/// into the box with what the walk earned (as in the game: +1 friendship after 5000 steps, found items to the bag, caught Pokémon to the boxes).
/// </summary>
internal sealed class WalkerTrip
{
    private const string Key = "walker_trip";

    public string DocumentId { get; set; } = "";
    public int Box { get; set; }
    public int Slot { get; set; }
    public int Species { get; set; }
    public string Name { get; set; } = "";
    public string Data { get; set; } = "";
    public string? Format { get; set; }
    public long StepsAtSend { get; set; }

    public static WalkerTrip? Load()
    {
        try
        {
            var text = Preferences.Default.Get(Key, "");
            return text.Length == 0 ? null : JsonSerializer.Deserialize<WalkerTrip>(text);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            return null;
        }
    }

    public static void Clear() => Preferences.Default.Remove(Key);

    /// <summary>The open save is the one the Pokémon left.</summary>
    public bool Matches(ISaveSessionService? sessions) => sessions?.CurrentSession is not null && sessions.Current?.Document.DocumentId == DocumentId;

    public const string BankDocument = "bank";

    public bool FromBank => DocumentId == BankDocument;

    /// <summary>Copies the Pokémon, then empties its slot. Null when the Pokémon did not come from a box of a save or of the bank.</summary>
    public static WalkerTrip? Begin(ISaveSessionService? sessions, IBankService? bank, WalkerPokemon mon, long stepsNow)
    {
        if (mon.BankId is { } bankId && bank is not null)
        {
            var entry = bank.GetAll().FirstOrDefault(e => e.Id == bankId);
            if (entry is null) return null;
            if (EntityBytes.Parse(bank.GetData(bankId), entry.Info.Format) is not { IsEgg: false }) return null;
            var bankTrip = new WalkerTrip
            {
                DocumentId = BankDocument, Box = entry.Box, Slot = entry.Slot, Species = mon.Species, Name = mon.Name,
                Data = Convert.ToBase64String(bank.GetData(bankId)), Format = entry.Info.Format, StepsAtSend = stepsNow,
            };
            Preferences.Default.Set(Key, JsonSerializer.Serialize(bankTrip));
            bank.Remove(bankId);
            return bankTrip;
        }
        var session = sessions?.CurrentSession;
        var document = sessions?.Current?.Document.DocumentId;
        if (session is null || document is null || mon.Box < 0) return null;
        var export = session.ExportSlot(mon.Box, mon.Slot);
        if (EntityBytes.Parse(export.Data, export.Format) is not { IsEgg: false }) return null;
        var trip = new WalkerTrip
        {
            DocumentId = document, Box = mon.Box, Slot = mon.Slot, Species = mon.Species, Name = mon.Name,
            Data = Convert.ToBase64String(export.Data), Format = export.Format, StepsAtSend = stepsNow,
        };
        Preferences.Default.Set(Key, JsonSerializer.Serialize(trip));
        session.ReleaseSlot(mon.Box, mon.Slot);
        return trip;
    }

    /// <summary>
    /// Puts the Pokémon back (into its save, or into the app's boxes), with the walk's rewards when <paramref name="walk"/> is given
    /// (a reset gives it back unchanged). Experience and friendship are added; items and caught Pokémon go to the walker's bag and,
    /// for a save, straight on into it when they fit.
    /// </summary>
    public (bool Ok, string Text) Complete(ISaveEngineSession? session, IBankService? bank, ISaveEngine? engine, ILegalizerService? legalizer,
        long stepsNow, (int[] Species, int[] Levels, int[] Items)? walk)
    {
        var bytes = Convert.FromBase64String(Data);
        var lines = new List<string>();
        var walked = stepsNow - StepsAtSend;
        if (walk is not null && WalkerGrowth.Apply(bytes, Format, walked) is { } grown)
        {
            bytes = grown.Data;
            if (grown.ExpGained > 0) lines.Add(grown.LeveledUp ? $"{Name} a gagné {grown.ExpGained} points d'expérience et passe niveau {grown.NewLevel} !" : $"{Name} a gagné {grown.ExpGained} points d'expérience.");
            if (grown.FriendshipRaised) lines.Add($"Bonheur +1 ({walked} pas).");
        }

        if (FromBank)
        {
            if (bank is null || engine is null) return (false, "Les boîtes de l'app ne sont pas disponibles.");
            var info = engine.TryDescribeEntity(bytes, "Pokéwalker", Format);
            if (info is null) return (false, "Impossible de remettre le Pokémon dans les boîtes.");
            var entry = bank.Add(bytes, info);
            try { bank.Move(entry.Id, Box, Slot); }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException)
            {
                // the old place is taken: it stays where the bank put it
            }
            lines.Insert(0, $"{Name} est revenu dans les boîtes de l'app.");
        }
        else
        {
            if (session is null) return (false, "La save n'est pas ouverte.");
            var box = Box;
            var slot = Slot;
            var here = session.ReadEntity(box, slot);
            var alreadyThere = !here.IsEmpty && session.ExportSlot(box, slot).Data.AsSpan(0, 4).SequenceEqual(bytes.AsSpan(0, 4));
            if (!alreadyThere)
            {
                if (!here.IsEmpty)
                {
                    var free = WalkerBag.FreeSlot(session, []);
                    if (free is null) return (false, "Il n'y a plus de place dans les boîtes pour le Pokémon.");
                    (box, slot) = free.Value;
                }
                if (!session.ImportSlot(box, slot, bytes, Format)) return (false, "Impossible de remettre le Pokémon dans la boîte.");
                lines.Insert(0, $"{Name} est revenu dans la boîte {box + 1}.");
            }
        }
        if (walk is null) return (true, string.Join("\n", lines));

        var pending = WalkerBag.Load();
        pending.Items.AddRange(walk.Value.Items);
        for (var i = 0; i < walk.Value.Species.Length; i++)
            pending.Mons.Add(new BagMon { Species = walk.Value.Species[i], Level = i < walk.Value.Levels.Length ? walk.Value.Levels[i] : 0 });
        pending.Save();
        if (session is not null && !FromBank)
        {
            var (placed, left) = pending.PlaceInto(session, legalizer);
            if (placed.Count > 0) lines.Add("Rapporté : " + string.Join(", ", placed) + ".");
            if (left.Count > 0) lines.Add("Resté dans le sac : " + string.Join(", ", left) + ".");
        }
        else if (pending.Count > 0)
        {
            lines.Add("Rangé dans le sac du Pokéwalker : " + string.Join(", ", pending.Describe().Split('\n')) + ".");
        }
        return (true, string.Join("\n", lines));
    }
}
