using System.Text.Json;
using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>What the automatic counter needs to remember: which hunt it counts for and the keywords of each hunt.</summary>
public static class AutoCounterSettings
{
    private const string Key = "auto_counter";

    private sealed class Data
    {
        public Guid? HuntId { get; set; }
        public Dictionary<Guid, List<string>> Keywords { get; set; } = new();
    }

    private static Data Load()
    {
        try { return JsonSerializer.Deserialize<Data>(Preferences.Default.Get(Key, "")) ?? new Data(); }
        catch (Exception) { return new Data(); }
    }

    private static void Save(Data data) => Preferences.Default.Set(Key, JsonSerializer.Serialize(data));

    public static Guid? HuntId
    {
        get => Load().HuntId;
        set { var data = Load(); data.HuntId = value; Save(data); }
    }

    public static IReadOnlyList<string> KeywordsOf(Guid hunt) => Load().Keywords.TryGetValue(hunt, out var list) ? list : [];

    public static void SetKeywords(Guid hunt, IEnumerable<string> keywords)
    {
        var data = Load();
        data.Keywords[hunt] = [.. keywords.Select(k => k.Trim()).Where(k => KeywordMatcher.Normalize(k).Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        Save(data);
    }
}
