using System.Text.Json;

namespace PKForge.App.Services;

/// <summary>A colour category the user made for the summary screen ("À échanger", "Équipe de combat"…).</summary>
public sealed record SummaryCategory(string Id, string Name, string Color);

/// <summary>What the summary screen remembers about each Pokémon of the collection, kept in the app (not in the Pokémon file):
/// the six marking shapes and the five colour slots, each slot pointing to a category (the same colour may be used by several categories).</summary>
public sealed class SummaryNotes
{
    private sealed class Data
    {
        public List<SummaryCategory> Categories { get; set; } = [];
        public Dictionary<string, int> Marks { get; set; } = [];
        public Dictionary<string, string[]> Tags { get; set; } = [];
        public Dictionary<string, List<string>> Forms { get; set; } = [];
    }

    public const int Slots = 5;

    private static readonly Lazy<SummaryNotes> Single = new(() => new SummaryNotes());
    private readonly string _path = Path.Combine(FileSystem.AppDataDirectory, "summary_notes.json");
    private Data _data = new();

    public static SummaryNotes Shared => Single.Value;

    private SummaryNotes()
    {
        try
        {
            if (File.Exists(_path)) _data = JsonSerializer.Deserialize<Data>(File.ReadAllText(_path)) ?? new Data();
        }
        catch (Exception error)
        {
            AppLog.Warn("summary", $"Could not read the summary notes: {error.Message}");
        }
    }

    public IReadOnlyList<SummaryCategory> Categories => _data.Categories;

    public SummaryCategory? Find(string id) => _data.Categories.FirstOrDefault(c => c.Id == id);

    public SummaryCategory AddCategory(string name, string color)
    {
        var category = new SummaryCategory(Guid.NewGuid().ToString("N"), name, color);
        _data.Categories.Add(category);
        Save();
        return category;
    }

    /// <summary>The category ids of the five colour slots of a Pokémon (empty text = nothing).</summary>
    public string[] TagsOf(Guid id)
    {
        var tags = new string[Slots];
        Array.Fill(tags, "");
        if (_data.Tags.TryGetValue(id.ToString("N"), out var saved))
            for (var i = 0; i < Slots && i < saved.Length; i++) tags[i] = saved[i] ?? "";
        return tags;
    }

    public void SetTag(Guid id, int slot, string categoryId)
    {
        var tags = TagsOf(id);
        tags[slot] = categoryId;
        _data.Tags[id.ToString("N")] = tags;
        Save();
    }

    public HashSet<Guid> EntriesWith(string categoryId)
    {
        var found = new HashSet<Guid>();
        foreach (var (key, tags) in _data.Tags)
            if (tags.Contains(categoryId) && Guid.TryParseExact(key, "N", out var id)) found.Add(id);
        return found;
    }

    /// <summary>The marking shapes of a Pokémon as a bit mask (circle, triangle, square, heart, star, diamond); the file's own marks until the user changes them.</summary>
    public int MarksOf(Guid id, int fromFile) => _data.Marks.TryGetValue(id.ToString("N"), out var mask) ? mask : fromFile;

    public void SetMarks(Guid id, int mask)
    {
        _data.Marks[id.ToString("N")] = mask;
        Save();
    }

    /// <summary>The special forms a Pokémon has taken ("megax", "megay", "mega", "gmax"), remembered by the app.</summary>
    public IReadOnlyList<string> FormsOf(Guid id) => _data.Forms.TryGetValue(id.ToString("N"), out var forms) ? forms : [];

    public void AddForm(Guid id, string form)
    {
        var key = id.ToString("N");
        if (!_data.Forms.TryGetValue(key, out var forms)) _data.Forms[key] = forms = [];
        if (forms.Contains(form)) return;
        forms.Add(form);
        Save();
    }

    private void Save()
    {
        try { File.WriteAllText(_path, JsonSerializer.Serialize(_data)); }
        catch (Exception error) { AppLog.Warn("summary", $"Could not save the summary notes: {error.Message}"); }
    }
}
