using System.Text.Json;
using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>A Pokémon caught on a walk, waiting for a box.</summary>
internal sealed class BagMon
{
    public int Species { get; set; }
    public int Level { get; set; }
}

/// <summary>
/// The walker's bag ("sac"): what the walks brought back that could not go into a save yet (items, Pokémon caught on the way).
/// It waits here until a save that can take it is open.
/// </summary>
internal sealed class WalkerBag
{
    private const string Key = "walker_bag";

    public List<int> Items { get; set; } = [];
    public List<BagMon> Mons { get; set; } = [];

    public int Count => Items.Count + Mons.Count;

    public static WalkerBag Load()
    {
        try
        {
            var text = Preferences.Default.Get(Key, "");
            return text.Length == 0 ? new WalkerBag() : JsonSerializer.Deserialize<WalkerBag>(text) ?? new WalkerBag();
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            return new WalkerBag();
        }
    }

    public void Save() => Preferences.Default.Set(Key, JsonSerializer.Serialize(this));

    public static string ItemName(int id)
    {
        var french = PKHeX.Core.GameInfo.GetStrings("fr");
        return id < french.itemlist.Length ? french.itemlist[id] : $"objet {id}";
    }

    public static string MonName(int species) => DexCatalog.All.FirstOrDefault(l => l.Number == species)?.NameFr ?? $"n°{species}";

    /// <summary>What the bag holds, one line per thing.</summary>
    public string Describe()
    {
        var lines = Items.GroupBy(i => i).Select(g => $"{ItemName(g.Key)} ×{g.Count()}")
            .Concat(Mons.Select(m => m.Level > 0 ? $"{MonName(m.Species)} (niv. {m.Level})" : MonName(m.Species)));
        return string.Join("\n", lines);
    }

    /// <summary>
    /// Puts what it can into the open save (items into the bag of a Gen 4 save, Pokémon into free box slots, Poké Ball, never shiny).
    /// What does not fit stays in the bag. Returns what was placed and what stayed.
    /// </summary>
    public (List<string> Placed, List<string> Left) PlaceInto(ISaveEngineSession session, ILegalizerService? legalizer)
    {
        var placed = new List<string>();
        var left = new List<string>();
        var keptItems = new List<int>();
        foreach (var id in Items)
        {
            var pouch = session.Generation == 4 ? session.GetBag().FirstOrDefault(p => session.GetPouchLegalItems(p.Name).Contains(id)) : null;
            if (pouch is null)
            {
                keptItems.Add(id);
                left.Add(ItemName(id));
                continue;
            }
            var count = pouch.Items.FirstOrDefault(i => i.Id == id)?.Count ?? 0;
            session.SetItemCount(pouch.Name, id, count + 1);
            placed.Add(ItemName(id));
        }
        var keptMons = new List<BagMon>();
        var used = new List<(int, int)>();
        foreach (var mon in Mons)
        {
            var free = FreeSlot(session, used);
            if (free is null || legalizer is null || mon.Species > session.MaxSpeciesId)
            {
                keptMons.Add(mon);
                left.Add(MonName(mon.Species));
                continue;
            }
            var level = mon.Level is > 0 and <= 100 ? mon.Level : (int?)null;
            var outcome = legalizer.Generate(session, free.Value.Box, free.Value.Slot, new GenerationRequest(mon.Species, level, false, null, null, 4, null));
            if (outcome.Success)
            {
                placed.Add($"{MonName(mon.Species)} (boîte {free.Value.Box + 1})");
                used.Add(free.Value);
            }
            else
            {
                keptMons.Add(mon);
                left.Add(MonName(mon.Species));
            }
        }
        Items = keptItems;
        Mons = keptMons;
        Save();
        return (placed, left);
    }

    public static (int Box, int Slot)? FreeSlot(ISaveEngineSession session, IReadOnlyCollection<(int, int)> used)
    {
        foreach (var s in session.Snapshot.Slots)
            if (s.Species is null && s.Box >= 0 && !used.Contains((s.Box, s.Slot)) && session.ReadEntity(s.Box, s.Slot).IsEmpty) return (s.Box, s.Slot);
        return null;
    }
}
