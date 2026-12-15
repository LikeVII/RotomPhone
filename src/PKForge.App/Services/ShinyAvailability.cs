using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>
/// The Pokémon that can really be obtained in a game, in any way (wild, gift, egg, evolution): green in the hunt menu, red otherwise.
/// Worked out once per game by PKHeX's encounter data, then kept on the phone.
/// </summary>
public static class ShinyAvailability
{
    private const string Tag = "v1";
    private static readonly Dictionary<string, HashSet<int>> Cache = [];
    private static readonly Lock Gate = new();

    /// <summary>Blocks while it is worked out: call it from a background task. Null when the game cannot be analysed.</summary>
    public static HashSet<int>? Get(IEncounterLookup lookup, HuntGame game)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(game.Id, out var cached)) return cached;
        }
        var file = Path.Combine(FileSystem.AppDataDirectory, $"obtainable_{Tag}_{game.Id}.txt");
        HashSet<int>? set = null;
        try
        {
            if (File.Exists(file))
                set = [.. File.ReadAllText(file).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];
        }
        catch (Exception)
        {
            set = null;
        }
        if (set is null)
        {
            try
            {
                var found = lookup.ObtainableSpecies((int)game.Icon);
                if (found.Count > 0)
                {
                    set = [.. found];
                    try { File.WriteAllText(file, string.Join(',', set)); }
                    catch (Exception) { /* the answer is still good for this session */ }
                }
            }
            catch (Exception)
            {
                set = null;
            }
        }
        if (set is not null)
            lock (Gate) Cache[game.Id] = set;
        return set;
    }
}
