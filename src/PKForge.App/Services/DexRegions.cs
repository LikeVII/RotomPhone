namespace PKForge.App.Services;

/// <summary>A regional Pokédex of a game: its name and the species it lists in order.</summary>
public sealed record RegionDex(int Id, string Name, IReadOnlyList<int> Species, string Identifier = "");

/// <summary>A game (or pair of games) with its Pokédexes. Versions are the PokeAPI version names, used for the stamps.</summary>
public sealed record GameGroup(int Id, string Name, IReadOnlyList<string> Versions, IReadOnlyList<RegionDex> Dexes);

/// <summary>The regional Pokédexes of every game, from PokeAPI's open data (small CSV files downloaded once).</summary>
public static class DexRegions
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private const string Base = "https://raw.githubusercontent.com/PokeAPI/pokeapi/master/data/v2/csv/";
    private static Task<List<GameGroup>?>? _loading;

    public static string? LastError { get; private set; }

    public static Task<List<GameGroup>?> LoadAsync() => _loading ??= BuildAsync();

    /// <summary>One line of the "Pokédex par jeu" menu, as designed: its name, the games whose stamps show, and the PokeAPI Pokédexes it opens.</summary>
    private sealed record Entry(string Name, string[] Versions, string[] Dexes);

    private static readonly Entry[] Entries =
    [
        new("Pokédex de Kanto Originale", ["red", "blue", "yellow"], ["kanto"]),
        new("Pokédex de Johto Originale", ["gold", "silver", "crystal"], ["original-johto"]),
        new("Pokédex de Hoenn Originale", ["ruby", "sapphire", "emerald"], ["hoenn"]),
        new("Pokédex de Kanto Remake", ["firered", "leafgreen"], ["kanto"]),
        new("Pokédex de Sinnoh Originale", ["diamond", "pearl"], ["original-sinnoh"]),
        new("Pokédex de Sinnoh Platine", ["platinum"], ["extended-sinnoh"]),
        new("Pokédex de Johto Remake", ["heartgold", "soulsilver"], ["updated-johto"]),
        new("Pokédex d'Unys", ["black", "white"], ["original-unova"]),
        new("Pokédex d'Unys 2", ["black-2", "white-2"], ["updated-unova"]),
        new("Pokédex de Kalos", ["x", "y"], ["kalos-central", "kalos-coastal", "kalos-mountain"]),
        new("Pokédex de Hoenn Remake", ["omega-ruby", "alpha-sapphire"], ["updated-hoenn"]),
        new("Pokédex d'Alola", ["sun", "moon"], ["original-alola", "original-melemele", "original-akala", "original-ulaula", "original-poni"]),
        new("Pokédex d'Alola Ultra", ["ultra-sun", "ultra-moon"], ["updated-alola", "updated-melemele", "updated-akala", "updated-ulaula", "updated-poni"]),
        new("Pokédex de Kanto Let's Go", ["lets-go-pikachu", "lets-go-eevee"], ["letsgo-kanto"]),
        new("Pokédex de Galar", ["sword", "shield"], ["galar"]),
        new("Pokédex d'Isolarmure", ["sword", "shield"], ["isle-of-armor"]),
        new("Pokédex de Couronneige", ["sword", "shield"], ["crown-tundra"]),
        new("Pokédex de Sinnoh Remake", ["brilliant-diamond", "shining-pearl"], ["original-sinnoh"]),
        new("Pokédex d'Hisui", ["legends-arceus"], ["hisui"]),
        new("Pokédex de Paldea", ["scarlet", "violet"], ["paldea"]),
        new("Pokédex de Septentrila", ["scarlet", "violet"], ["kitakami"]),
        new("Pokédex de Myrtille", ["scarlet", "violet"], ["blueberry"]),
        new("Pokédex d'Illumis", ["legends-za"], ["lumiose-city"]),
        new("Extra Dex", ["legends-za"], ["hyperspace"]),
        new("Pokédex de Go", [], []),
    ];

    /// <summary>The menu lines of the design, each with its Pokédexes (none for Pokémon GO, whose list is not in the open data).</summary>
    public static async Task<List<GameGroup>?> MenuAsync()
    {
        var groups = await LoadAsync().ConfigureAwait(false);
        if (groups is null) return null;
        var byName = new Dictionary<string, RegionDex>();
        foreach (var dex in groups.SelectMany(g => g.Dexes))
            if (dex.Identifier.Length > 0) byName[dex.Identifier] = dex;
        var result = new List<GameGroup>();
        for (var i = 0; i < Entries.Length; i++)
        {
            var entry = Entries[i];
            result.Add(new GameGroup(i + 1, entry.Name, entry.Versions, entry.Dexes.Where(byName.ContainsKey).Select(d => byName[d]).ToList()));
        }
        return result;
    }

    private static async Task<List<GameGroup>?> BuildAsync()
    {
        try
        {
            var dexes = await CsvAsync("pokedexes.csv");
            var prose = await CsvAsync("pokedex_prose.csv");
            var links = await CsvAsync("pokedex_version_groups.csv");
            var groups = await CsvAsync("version_groups.csv");
            var versions = await CsvAsync("versions.csv");
            var numbers = await CsvAsync("pokemon_dex_numbers.csv");

            var main = new Dictionary<int, string>();
            foreach (var r in dexes.Skip(1))
                if (r.Length >= 4 && int.TryParse(r[0], out var id) && r[3] == "1" && id != 1) main[id] = r[2];
            var names = new Dictionary<int, string>();
            foreach (var r in prose.Skip(1))
                if (r.Length >= 3 && r[1] == "5" && int.TryParse(r[0], out var id)) names[id] = r[2];

            var species = new Dictionary<int, List<(int Number, int Species)>>();
            foreach (var r in numbers.Skip(1))
            {
                if (r.Length < 3 || !int.TryParse(r[1], out var dex) || !main.ContainsKey(dex)) continue;
                if (!int.TryParse(r[0], out var sp) || !int.TryParse(r[2], out var number)) continue;
                if (!species.TryGetValue(dex, out var list)) species[dex] = list = [];
                list.Add((number, sp));
            }

            var order = new Dictionary<int, int>();
            var groupNames = new Dictionary<int, string>();
            foreach (var r in groups.Skip(1))
            {
                if (r.Length < 4 || !int.TryParse(r[0], out var id)) continue;
                groupNames[id] = r[1];
                order[id] = int.TryParse(r[3], out var o) ? o : id;
            }
            var versionsOf = new Dictionary<int, List<string>>();
            foreach (var r in versions.Skip(1))
            {
                if (r.Length < 3 || !int.TryParse(r[1], out var group)) continue;
                if (!versionsOf.TryGetValue(group, out var list)) versionsOf[group] = list = [];
                list.Add(r[2]);
            }
            var dexesOf = new Dictionary<int, List<int>>();
            foreach (var r in links.Skip(1))
            {
                if (r.Length < 2 || !int.TryParse(r[0], out var dex) || !int.TryParse(r[1], out var group)) continue;
                if (!main.ContainsKey(dex) || !species.ContainsKey(dex)) continue;
                if (!dexesOf.TryGetValue(group, out var list)) dexesOf[group] = list = [];
                list.Add(dex);
            }

            var result = new List<GameGroup>();
            foreach (var (group, dexIds) in dexesOf.OrderBy(x => order.GetValueOrDefault(x.Key, x.Key)))
            {
                var items = dexIds.Distinct().OrderBy(x => x).Select(id =>
                    new RegionDex(id, names.TryGetValue(id, out var n) && n.Length > 0 ? n : Capital(main[id].Replace('-', ' ')),
                        species[id].OrderBy(x => x.Number).Select(x => x.Species).ToList(), main[id])).ToList();
                var label = string.Join(" / ", (versionsOf.GetValueOrDefault(group) ?? []).Select(v => Capital(v.Replace('-', ' '))));
                result.Add(new GameGroup(group, label.Length > 0 ? label : Capital(groupNames[group].Replace('-', ' ')), versionsOf.GetValueOrDefault(group) ?? [], items));
            }
            return result;
        }
        catch (Exception error)
        {
            LastError = error.Message;
            AppLog.Warn("dex", $"Regional Pokédexes unavailable: {error.Message}");
            _loading = null;
            return null;
        }
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private static async Task<List<string[]>> CsvAsync(string file)
    {
        var folder = Path.Combine(FileSystem.AppDataDirectory, "dextable");
        var path = Path.Combine(folder, file);
        string text;
        if (File.Exists(path)) text = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        else
        {
            text = await Http.GetStringAsync(Base + file).ConfigureAwait(false);
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(path, text).ConfigureAwait(false);
        }
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(Parse).ToList();
    }

    private static string[] Parse(string line)
    {
        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var ch in line.TrimEnd('\r'))
        {
            if (ch == '"') quoted = !quoted;
            else if (ch == ',' && !quoted) { fields.Add(current.ToString()); current.Clear(); }
            else current.Append(ch);
        }
        fields.Add(current.ToString());
        return [.. fields];
    }
}
