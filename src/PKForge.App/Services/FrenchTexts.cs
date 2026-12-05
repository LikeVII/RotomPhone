namespace PKForge.App.Services;

/// <summary>The French descriptions of moves, talents and items (from the PokeAPI tables, downloaded once and kept on the phone).</summary>
public static class FrenchTexts
{
    private const int French = 5, English = 9;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private static Task<Dictionary<int, string>>? _moves, _abilities;
    private static Task<Dictionary<string, string>>? _items;

    public static async Task<string?> MoveAsync(int id) => (await (_moves ??= FlavorAsync("move_flavor_text.csv", 0, 2, 3)).ConfigureAwait(false)).GetValueOrDefault(id);

    public static async Task<string?> AbilityAsync(int id) => (await (_abilities ??= FlavorAsync("ability_flavor_text.csv", 0, 2, 3)).ConfigureAwait(false)).GetValueOrDefault(id);

    /// <summary>The French description of an item, found from its English name.</summary>
    public static async Task<string?> ItemAsync(string englishName) =>
        (await (_items ??= ItemsAsync()).ConfigureAwait(false)).GetValueOrDefault(Key(englishName));

    private static string Key(string name) => new string([.. name.Where(char.IsLetterOrDigit)]).ToLowerInvariant();

    private static async Task<Dictionary<int, string>> FlavorAsync(string file, int idColumn, int languageColumn, int textColumn)
    {
        var table = new Dictionary<int, string>();
        try
        {
            foreach (var row in await CsvAsync(file).ConfigureAwait(false))
                if (row.Length > textColumn && row[languageColumn] == French.ToString() && int.TryParse(row[idColumn], out var id))
                    table[id] = Clean(row[textColumn]);
        }
        catch (Exception error)
        {
            AppLog.Warn("french", $"Could not load {file}: {error.Message}");
        }
        return table;
    }

    private static async Task<Dictionary<string, string>> ItemsAsync()
    {
        var table = new Dictionary<string, string>();
        try
        {
            var names = new Dictionary<int, string>();
            foreach (var row in await CsvAsync("item_names.csv").ConfigureAwait(false))
                if (row.Length > 2 && row[1] == English.ToString() && int.TryParse(row[0], out var id)) names[id] = Key(row[2]);
            foreach (var row in await CsvAsync("item_flavor_text.csv").ConfigureAwait(false))
                if (row.Length > 3 && row[2] == French.ToString() && int.TryParse(row[0], out var id) && names.TryGetValue(id, out var key))
                    table[key] = Clean(row[3]);
        }
        catch (Exception error)
        {
            AppLog.Warn("french", $"Could not load the item texts: {error.Message}");
        }
        return table;
    }

    private static string Clean(string text) => text.Replace('\n', ' ').Replace('\f', ' ').Replace("­", "").Replace("  ", " ").Trim();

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
        return Parse(text);
    }

    // A real CSV reader: the descriptions hold line breaks inside quotes.
    private static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>();
        var fields = new List<string>();
        var cell = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == ',') { fields.Add(cell.ToString()); cell.Clear(); }
            else if (ch == '\n')
            {
                fields.Add(cell.ToString().TrimEnd('\r'));
                cell.Clear();
                rows.Add([.. fields]);
                fields.Clear();
            }
            else cell.Append(ch);
        }
        if (cell.Length > 0 || fields.Count > 0) { fields.Add(cell.ToString()); rows.Add([.. fields]); }
        return rows;
    }
}
