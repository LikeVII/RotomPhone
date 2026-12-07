using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>What the Pokédex screens ask of the collection (shared by the shell and the profile).</summary>
public static class DexQueries
{
    /// <summary>The moves currently known by the Pokémon of a species in the collection (a move is "registered" when one of them has it).</summary>
    public static HashSet<int> KnownMoves(IBankService bank, int species)
    {
        var moves = new HashSet<int>();
        try
        {
            foreach (var entry in bank.GetAll().Where(e => e.Info.Species == species))
            {
                var pk = PKForge.Engine.EntityBytes.Parse(entry, bank.GetData(entry.Id));
                if (pk is null) continue;
                foreach (var move in new[] { pk.Move1, pk.Move2, pk.Move3, pk.Move4 })
                    if (move > 0) moves.Add(move);
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Could not read the moves of the collection: {error.Message}");
        }
        return moves;
    }

    // The game each Pokémon of the collection comes from, as PokeAPI version names (PKHeX origin game numbers).
    private static readonly Dictionary<int, string> OriginGames = new()
    {
        [1] = "sapphire", [2] = "ruby", [3] = "emerald", [4] = "firered", [5] = "leafgreen", [7] = "heartgold", [8] = "soulsilver",
        [10] = "diamond", [11] = "pearl", [12] = "platinum", [20] = "white", [21] = "black", [22] = "white-2", [23] = "black-2",
        [24] = "x", [25] = "y", [26] = "alpha-sapphire", [27] = "omega-ruby", [30] = "sun", [31] = "moon", [32] = "ultra-sun", [33] = "ultra-moon",
        [35] = "red", [36] = "red", [37] = "blue", [38] = "yellow", [39] = "gold", [40] = "silver", [41] = "crystal",
        [42] = "lets-go-pikachu", [43] = "lets-go-eevee", [44] = "sword", [45] = "shield", [47] = "legends-arceus",
        [48] = "brilliant-diamond", [49] = "shining-pearl", [50] = "scarlet", [51] = "violet", [52] = "legends-za",
    };

    /// <summary>For each game, the species found in the collection that come from it (a Bulbasaur from Red does not fill Sword's Pokédex).</summary>
    public static Dictionary<string, HashSet<int>> OwnedByGame(IBankService bank)
    {
        var result = new Dictionary<string, HashSet<int>>();
        try
        {
            foreach (var entry in bank.GetAll())
            {
                var pk = PKForge.Engine.EntityBytes.Parse(entry, bank.GetData(entry.Id));
                if (pk is null) continue;
                // Game Boy Pokémon have no usable origin game number: the first two generations count for all their games.
                var games = OriginGames.TryGetValue((int)pk.Version, out var game) ? [game]
                    : entry.Info.Generation == 1 ? new[] { "red", "blue", "yellow" }
                    : entry.Info.Generation == 2 ? ["gold", "silver", "crystal"]
                    : Array.Empty<string>();
                foreach (var name in games)
                {
                    if (!result.TryGetValue(name, out var set)) result[name] = set = [];
                    set.Add(entry.Info.Species);
                }
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Could not read the origin games: {error.Message}");
        }
        return result;
    }

}
