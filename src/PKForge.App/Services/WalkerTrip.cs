using System.Text.Json;
using PKForge.App.Views;
using PKForge.Domain;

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

    /// <summary>Copies the Pokémon, then empties its slot. Null when there is no open save or the Pokémon did not come from a box.</summary>
    public static WalkerTrip? Begin(ISaveSessionService? sessions, WalkerPokemon mon, long stepsNow)
    {
        var session = sessions?.CurrentSession;
        var document = sessions?.Current?.Document.DocumentId;
        if (session is null || document is null || mon.Box < 0) return null;
        var export = session.ExportSlot(mon.Box, mon.Slot);
        var trip = new WalkerTrip
        {
            DocumentId = document, Box = mon.Box, Slot = mon.Slot, Species = mon.Species, Name = mon.Name,
            Data = Convert.ToBase64String(export.Data), Format = export.Format, StepsAtSend = stepsNow,
        };
        Preferences.Default.Set(Key, JsonSerializer.Serialize(trip));
        session.ReleaseSlot(mon.Box, mon.Slot);
        return trip;
    }

    /// <summary>Puts the Pokémon back, with the walk's rewards when <paramref name="walk"/> is given (a reset gives it back unchanged).</summary>
    public (bool Ok, string Text) Complete(ISaveEngineSession session, ILegalizerService? legalizer, long stepsNow,
        (int[] Species, int[] Levels, int[] Items)? walk)
    {
        var bytes = Convert.FromBase64String(Data);
        var lines = new List<string>();
        var box = Box;
        var slot = Slot;
        var here = session.ReadEntity(box, slot);
        var alreadyThere = !here.IsEmpty && session.ExportSlot(box, slot).Data.AsSpan(0, 4).SequenceEqual(bytes.AsSpan(0, 4));
        if (!alreadyThere)
        {
            if (!here.IsEmpty)
            {
                var free = FreeSlot(session, []);
                if (free is null) return (false, "Il n'y a plus de place dans les boîtes pour le Pokémon.");
                (box, slot) = free.Value;
            }
            if (!session.ImportSlot(box, slot, bytes, Format)) return (false, "Impossible de remettre le Pokémon dans la boîte.");
            lines.Add($"{Name} est revenu dans la boîte {box + 1}.");
        }
        if (walk is null) return (true, string.Join("\n", lines));

        var walked = stepsNow - StepsAtSend;
        if (walked >= 5000)
        {
            var friendship = session.ReadEntity(box, slot).Friendship;
            session.ApplyEdit(box, slot, new EntityEdit(Friendship: Math.Min(255, friendship + 1)));
            lines.Add($"Bonheur +1 ({walked} pas).");
        }

        var found = new List<string>();
        var missed = new List<string>();
        var french = PKHeX.Core.GameInfo.GetStrings("fr");
        foreach (var id in walk.Value.Items)
        {
            var name = id < french.itemlist.Length ? french.itemlist[id] : $"objet {id}";
            var pouch = session.Generation == 4 ? session.GetBag().FirstOrDefault(p => session.GetPouchLegalItems(p.Name).Contains(id)) : null;
            if (pouch is null)
            {
                missed.Add(name);
                continue;
            }
            var count = pouch.Items.FirstOrDefault(i => i.Id == id)?.Count ?? 0;
            session.SetItemCount(pouch.Name, id, count + 1);
            found.Add(name);
        }
        var used = new List<(int, int)> { (box, slot) };
        for (var i = 0; i < walk.Value.Species.Length; i++)
        {
            var species = walk.Value.Species[i];
            var name = DexCatalog.All.FirstOrDefault(l => l.Number == species)?.NameFr ?? $"n°{species}";
            var free = FreeSlot(session, used);
            if (free is null || legalizer is null || species > session.MaxSpeciesId)
            {
                missed.Add(name);
                continue;
            }
            var level = walk.Value.Levels[i] is > 0 and <= 100 ? walk.Value.Levels[i] : (int?)null;
            // Poké Ball, no shiny, as the game gives a Pokémon caught on the walker.
            var outcome = legalizer.Generate(session, free.Value.Box, free.Value.Slot, new GenerationRequest(species, level, false, null, null, 4, null));
            if (outcome.Success)
            {
                found.Add($"{name} (boîte {free.Value.Box + 1})");
                used.Add(free.Value);
            }
            else missed.Add(name);
        }
        if (found.Count > 0) lines.Add("Rapporté : " + string.Join(", ", found) + ".");
        if (missed.Count > 0) lines.Add("Pas pu être ajouté : " + string.Join(", ", missed) + ".");
        return (true, string.Join("\n", lines));
    }

    private static (int Box, int Slot)? FreeSlot(ISaveEngineSession session, IReadOnlyCollection<(int, int)> used)
    {
        foreach (var s in session.Snapshot.Slots)
            if (s.Species is null && s.Box >= 0 && !used.Contains((s.Box, s.Slot)) && session.ReadEntity(s.Box, s.Slot).IsEmpty) return (s.Box, s.Slot);
        return null;
    }
}
