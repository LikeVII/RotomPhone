using System.Text.Json;

namespace PKForge.App.Services;

/// <summary>An ability: its French name and the generation it appeared in.</summary>
public sealed record AbilityInfo(int Id, string NameFr, int Generation);

/// <summary>All abilities (open data, downloaded once) and their in-game descriptions (PokeAPI, kept after the first time).</summary>
public static class DexAbilities
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static Task<List<AbilityInfo>?>? _loading;

    public static Task<List<AbilityInfo>?> AllAsync() => _loading ??= LoadAsync();

    private static async Task<List<AbilityInfo>?> LoadAsync()
    {
        try
        {
            var abilities = await CsvAsync("abilities.csv");
            var names = await CsvAsync("ability_names.csv");
            var french = new Dictionary<int, string>();
            foreach (var r in names.Skip(1))
                if (r.Length >= 3 && r[1] == "5" && int.TryParse(r[0], out var id)) french[id] = r[2];
            var list = new List<AbilityInfo>();
            foreach (var r in abilities.Skip(1))
            {
                if (r.Length < 4 || !int.TryParse(r[0], out var id) || r[3] != "1") continue;
                int.TryParse(r[2], out var generation);
                list.Add(new AbilityInfo(id, french.GetValueOrDefault(id, r[1].Replace('-', ' ')), generation == 0 ? 3 : generation));
            }
            return list;
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Abilities table unavailable: {error.Message}");
            _loading = null;
            return null;
        }
    }

    /// <summary>The in-game description of an ability (French when it exists, else English).</summary>
    public static async Task<string?> DescriptionAsync(int abilityId)
    {
        var path = Path.Combine(FileSystem.AppDataDirectory, "dexmoves", $"a{abilityId}.txt");
        try
        {
            if (File.Exists(path)) return await File.ReadAllTextAsync(path).ConfigureAwait(false);
            var json = await Http.GetStringAsync($"https://pokeapi.co/api/v2/ability/{abilityId}").ConfigureAwait(false);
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
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Description of ability {abilityId} unavailable: {error.Message}");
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
