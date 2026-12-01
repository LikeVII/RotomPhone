namespace PKForge.App.Services;

/// <summary>
/// The offline-friendly tables of the Pokédex taken from PokeAPI's open data (a few small CSV files, downloaded once and kept): size and weight,
/// colour and body shape of every species, which species have a sex difference, and which have Mega, Gigamax or regional forms.
/// </summary>
public sealed class DexTable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private const string Base = "https://raw.githubusercontent.com/PokeAPI/pokeapi/master/data/v2/csv/";
    private static int _started;

    public static DexTable? Current { get; private set; }

    public static event Action? Loaded;

    public Dictionary<int, double> Height { get; } = [];
    public Dictionary<int, double> Weight { get; } = [];
    public Dictionary<int, int> Color { get; } = [];
    public Dictionary<int, int> Shape { get; } = [];
    public Dictionary<int, string> ColorNames { get; } = [];
    public Dictionary<int, string> ShapeNames { get; } = [];
    public HashSet<int> GenderDifference { get; } = [];
    public Dictionary<int, HashSet<string>> FormKinds { get; } = [];
    public Dictionary<int, string> SpeciesSlug { get; } = [];
    public Dictionary<int, List<(int Id, string Slug)>> Forms { get; } = [];

    public static async Task LoadAsync()
    {
        if (Current is not null || Interlocked.Exchange(ref _started, 1) == 1) return;
        try
        {
            var species = await CsvAsync("pokemon_species.csv");
            var pokemon = await CsvAsync("pokemon.csv");
            var colors = await CsvAsync("pokemon_color_names.csv");
            var shapes = await CsvAsync("pokemon_shape_names.csv");
            var table = new DexTable();
            var slug = new Dictionary<int, string>();
            foreach (var r in species.Skip(1))
            {
                if (r.Length < 15 || !int.TryParse(r[0], out var id)) continue;
                slug[id] = r[1];
                table.SpeciesSlug[id] = r[1];
                if (int.TryParse(r[5], out var c)) table.Color[id] = c;
                if (int.TryParse(r[6], out var s)) table.Shape[id] = s;
                if (r[13] == "1") table.GenderDifference.Add(id);
            }
            foreach (var r in pokemon.Skip(1))
            {
                if (r.Length < 8 || !int.TryParse(r[0], out var id) || !int.TryParse(r[2], out var sp)) continue;
                var isDefault = r[7] == "1";
                if (isDefault)
                {
                    if (double.TryParse(r[3], out var h)) table.Height[sp] = h / 10.0;
                    if (double.TryParse(r[4], out var w)) table.Weight[sp] = w / 10.0;
                    continue;
                }
                var name = r[1];
                var kind = name.Contains("-mega") || name.EndsWith("-primal") ? "mega"
                    : name.Contains("-gmax") ? "gmax"
                    : name.Contains("-alola") || name.Contains("-galar") || name.Contains("-hisui") || name.Contains("-paldea") ? "regional"
                    : "other";
                if (!table.FormKinds.TryGetValue(sp, out var set)) table.FormKinds[sp] = set = [];
                set.Add(kind);
                if (kind != "other")
                {
                    if (!table.Forms.TryGetValue(sp, out var list)) table.Forms[sp] = list = [];
                    list.Add((id, name));
                }
            }
            foreach (var r in colors.Skip(1))
                if (r.Length >= 3 && r[1] == "5" && int.TryParse(r[0], out var id)) table.ColorNames[id] = Capital(r[2]);
            foreach (var r in shapes.Skip(1))
                if (r.Length >= 3 && r[1] == "5" && int.TryParse(r[0], out var id)) table.ShapeNames[id] = Capital(r[2]);
            Current = table;
            MainThread.BeginInvokeOnMainThread(() => Loaded?.Invoke());
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Tables unavailable: {error.Message}");
            Interlocked.Exchange(ref _started, 0);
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
