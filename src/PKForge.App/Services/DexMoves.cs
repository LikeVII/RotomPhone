using System.Text.Json;

namespace PKForge.App.Services;

/// <summary>A move: category is 1 status, 2 physical, 3 special.</summary>
public sealed record MoveInfo(int Id, string NameFr, int Type, int Power, int Accuracy, int Pp, int Category);

/// <summary>One way a Pokémon learns a move in a generation (method: level-up, machine, egg or tutor).</summary>
public sealed record LearnEntry(int MoveId, string Method, int Level, int Generation);

/// <summary>Moves: the table of all moves (open data, downloaded once) and what each Pokémon learns (PokeAPI, kept per Pokémon).</summary>
public static class DexMoves
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly SemaphoreSlim Gate = new(3);
    private static Dictionary<int, MoveInfo>? _table;
    private static readonly Dictionary<int, int> Generations = [];
    private static Task<Dictionary<int, MoveInfo>?>? _loading;

    private static readonly Dictionary<string, int> Groups = new()
    {
        ["red-blue"] = 1, ["yellow"] = 1, ["gold-silver"] = 2, ["crystal"] = 2, ["ruby-sapphire"] = 3, ["emerald"] = 3, ["firered-leafgreen"] = 3,
        ["colosseum"] = 3, ["xd"] = 3, ["diamond-pearl"] = 4, ["platinum"] = 4, ["heartgold-soulsilver"] = 4, ["black-white"] = 5, ["black-2-white-2"] = 5,
        ["x-y"] = 6, ["omega-ruby-alpha-sapphire"] = 6, ["sun-moon"] = 7, ["ultra-sun-ultra-moon"] = 7, ["lets-go-pikachu-lets-go-eevee"] = 7,
        ["sword-shield"] = 8, ["the-isle-of-armor"] = 8, ["the-crown-tundra"] = 8, ["brilliant-diamond-and-shining-pearl"] = 8, ["legends-arceus"] = 8,
        ["scarlet-violet"] = 9, ["the-teal-mask"] = 9, ["the-indigo-disk"] = 9, ["legends-za"] = 9, ["mega-dimension"] = 9,
    };

    public static Task<Dictionary<int, MoveInfo>?> TableAsync() => _loading ??= LoadTableAsync();

    private static async Task<Dictionary<int, MoveInfo>?> LoadTableAsync()
    {
        try
        {
            var moves = await CsvAsync("moves.csv");
            var names = await CsvAsync("move_names.csv");
            var french = new Dictionary<int, string>();
            foreach (var r in names.Skip(1))
                if (r.Length >= 3 && r[1] == "5" && int.TryParse(r[0], out var id)) french[id] = r[2];
            var table = new Dictionary<int, MoveInfo>();
            foreach (var r in moves.Skip(1))
            {
                if (r.Length < 10 || !int.TryParse(r[0], out var id)) continue;
                int.TryParse(r[3], out var type);
                int.TryParse(r[4], out var power);
                int.TryParse(r[5], out var pp);
                int.TryParse(r[6], out var accuracy);
                int.TryParse(r[9], out var category);
                if (int.TryParse(r[2], out var generation)) Generations[id] = generation;
                table[id] = new MoveInfo(id, french.GetValueOrDefault(id, r[1].Replace('-', ' ')), type is >= 1 and <= 18 ? type - 1 : 0, power, accuracy, pp, category);
            }
            _table = table;
            return table;
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Moves table unavailable: {error.Message}");
            _loading = null;
            return null;
        }
    }

    /// <summary>The generation a move appeared in (1 when unknown).</summary>
    public static int GenerationOf(int id) => Generations.GetValueOrDefault(id, 1);

    /// <summary>Every regular move (the special battle-only ones with ids above 10000 are left out).</summary>
    public static IEnumerable<MoveInfo> All => _table?.Values.Where(m => m.Id < 10000) ?? [];

    public static MoveInfo? Move(int id) => _table?.GetValueOrDefault(id);

    public static async Task<List<LearnEntry>?> LearnsetAsync(int pokemonId)
    {
        var path = Path.Combine(FileSystem.AppDataDirectory, "dexmoves", $"{pokemonId}.json");
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<List<LearnEntry>>(await File.ReadAllTextAsync(path).ConfigureAwait(false));
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var json = await Http.GetStringAsync($"https://pokeapi.co/api/v2/pokemon/{pokemonId}").ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var best = new Dictionary<(int, string, int), int>();
                foreach (var m in doc.RootElement.GetProperty("moves").EnumerateArray())
                {
                    var url = m.GetProperty("move").GetProperty("url").GetString() ?? "";
                    if (!int.TryParse(url.TrimEnd('/').Split('/')[^1], out var moveId)) continue;
                    foreach (var d in m.GetProperty("version_group_details").EnumerateArray())
                    {
                        var method = d.GetProperty("move_learn_method").GetProperty("name").GetString() ?? "";
                        if (method is not ("level-up" or "machine" or "egg" or "tutor")) continue;
                        if (!Groups.TryGetValue(d.GetProperty("version_group").GetProperty("name").GetString() ?? "", out var generation)) continue;
                        var level = d.GetProperty("level_learned_at").GetInt32();
                        var key = (moveId, method, generation);
                        best[key] = best.TryGetValue(key, out var old) ? Math.Min(old, level) : level;
                    }
                }
                var list = best.Select(x => new LearnEntry(x.Key.Item1, x.Key.Item2, x.Value, x.Key.Item3)).ToList();
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, JsonSerializer.Serialize(list)).ConfigureAwait(false);
                return list;
            }
            finally
            {
                Gate.Release();
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Moves of {pokemonId} unavailable: {error.Message}");
            return null;
        }
    }

    /// <summary>The in-game description of a move (French when it exists, else English), kept after the first time.</summary>
    public static async Task<string?> DescriptionAsync(int moveId)
    {
        var path = Path.Combine(FileSystem.AppDataDirectory, "dexmoves", $"m{moveId}.txt");
        try
        {
            if (File.Exists(path)) return await File.ReadAllTextAsync(path).ConfigureAwait(false);
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var json = await Http.GetStringAsync($"https://pokeapi.co/api/v2/move/{moveId}").ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                string? french = null, english = null;
                foreach (var e in doc.RootElement.GetProperty("flavor_text_entries").EnumerateArray())
                {
                    var text = (e.GetProperty("flavor_text").GetString() ?? "").Replace('\n', ' ').Replace('\f', ' ').Trim();
                    var lang = e.GetProperty("language").GetProperty("name").GetString();
                    if (lang == "fr") french = text;
                    else if (lang == "en") english = text;
                }
                var result = french ?? (english is null ? null : english + " (texte en anglais)");
                if (result is null) return null;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, result).ConfigureAwait(false);
                return result;
            }
            finally
            {
                Gate.Release();
            }
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Description of move {moveId} unavailable: {error.Message}");
            return null;
        }
    }

    private static async Task<List<string[]>> CsvAsync(string file)
    {
        var folder = Path.Combine(FileSystem.AppDataDirectory, "dextable");
        var path = Path.Combine(folder, file);
        string text;
        if (File.Exists(path)) text = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        else
        {
            text = await Http.GetStringAsync("https://raw.githubusercontent.com/PokeAPI/pokeapi/master/data/v2/csv/" + file).ConfigureAwait(false);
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
