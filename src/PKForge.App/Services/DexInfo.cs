using System.Text.Json;

namespace PKForge.App.Services;

/// <summary>One stage of an evolution tree: the species, what it takes to reach it from the previous stage, and the stages after it.</summary>
public sealed record EvoNode(int Species, string Condition, List<EvoNode> Next);

/// <summary>What the Pokémon page needs from the internet: the category, the size and weight, the Pokédex texts per language and game, the evolution tree and the sex ratio.</summary>
public sealed record DexDetail(
    Dictionary<string, string> Genus, double HeightM, double WeightKg,
    Dictionary<string, Dictionary<string, string>> Texts, int GenderRate, EvoNode Evolution, List<DexForm> Forms);

/// <summary>One form of a species (normal, Mega, regional...): its own picture, types, stats, size, weight and abilities. PokemonId is the id of the form on PokeAPI (used for its artwork).</summary>
public sealed record DexForm(string Slug, int PokemonId, string Label, int Type1, int Type2, int[] Stats, double HeightM, double WeightKg, List<string> Abilities, string Hidden);

/// <summary>Fetches the online part of the Pokédex (PokeAPI) once per species and keeps it on the phone.</summary>
public static class DexInfo
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly SemaphoreSlim Gate = new(3);
    private static readonly Dictionary<string, string> Names = [];
    private static string Folder => Path.Combine(FileSystem.AppDataDirectory, "dexinfo");

    public static async Task<DexDetail?> GetAsync(int species)
    {
        var cache = Path.Combine(Folder, $"{species}_v2.json");
        try
        {
            if (File.Exists(cache))
                return JsonSerializer.Deserialize<DexDetail>(await File.ReadAllTextAsync(cache).ConfigureAwait(false));
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Cache of {species} unreadable: {error.Message}");
        }

        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            using var speciesDoc = await FetchAsync($"pokemon-species/{species}").ConfigureAwait(false);
            using var pokemonDoc = await FetchAsync($"pokemon/{species}").ConfigureAwait(false);
            var root = speciesDoc.RootElement;
            var genus = new Dictionary<string, string>();
            foreach (var g in root.GetProperty("genera").EnumerateArray())
            {
                var lang = g.GetProperty("language").GetProperty("name").GetString() ?? "";
                if (lang is "fr" or "en") genus[lang] = g.GetProperty("genus").GetString() ?? "";
            }
            var texts = new Dictionary<string, Dictionary<string, string>> { ["fr"] = [], ["en"] = [] };
            foreach (var t in root.GetProperty("flavor_text_entries").EnumerateArray())
            {
                var lang = t.GetProperty("language").GetProperty("name").GetString() ?? "";
                if (lang is not ("fr" or "en")) continue;
                var version = t.GetProperty("version").GetProperty("name").GetString() ?? "";
                var text = (t.GetProperty("flavor_text").GetString() ?? "").Replace('\n', ' ').Replace('\f', ' ').Replace("  ", " ").Trim();
                texts[lang][version] = text;
            }
            var genderRate = root.GetProperty("gender_rate").GetInt32();
            var height = pokemonDoc.RootElement.GetProperty("height").GetInt32() / 10.0;
            var weight = pokemonDoc.RootElement.GetProperty("weight").GetInt32() / 10.0;

            var chainUrl = root.GetProperty("evolution_chain").GetProperty("url").GetString() ?? "";
            using var chainDoc = await FetchAsync("evolution-chain/" + chainUrl.TrimEnd('/').Split('/')[^1]).ConfigureAwait(false);
            var tree = await ReadNodeAsync(chainDoc.RootElement.GetProperty("chain"), "").ConfigureAwait(false);

            var forms = new List<DexForm>();
            var speciesSlug = root.GetProperty("name").GetString() ?? "";
            foreach (var v in root.GetProperty("varieties").EnumerateArray().Take(24))
            {
                try
                {
                    var pokemon = v.GetProperty("pokemon");
                    var slug = pokemon.GetProperty("name").GetString() ?? "";
                    var id = IdOf(pokemon);
                    using var doc = id == species ? null : await FetchAsync($"pokemon/{id}").ConfigureAwait(false);
                    var r = (doc ?? pokemonDoc).RootElement;
                    if (r.GetProperty("sprites").GetProperty("other").GetProperty("official-artwork").GetProperty("front_default").ValueKind != JsonValueKind.String) continue;
                    var typeIds = new List<int>();
                    foreach (var t in r.GetProperty("types").EnumerateArray())
                        typeIds.Add(Array.IndexOf(TypeSlugs, t.GetProperty("type").GetProperty("name").GetString()));
                    var stats = r.GetProperty("stats").EnumerateArray().Select(x => x.GetProperty("base_stat").GetInt32()).ToArray();
                    var normal = new List<string>();
                    var hiddenName = "";
                    foreach (var a in r.GetProperty("abilities").EnumerateArray())
                    {
                        var name = await FrenchAsync("ability", a.GetProperty("ability").GetProperty("name").GetString() ?? "").ConfigureAwait(false);
                        if (a.GetProperty("is_hidden").GetBoolean()) hiddenName = name;
                        else normal.Add(name);
                    }
                    forms.Add(new DexForm(slug, id, FormLabel(slug, speciesSlug), Math.Max(0, typeIds[0]), Math.Max(0, typeIds.Count > 1 ? typeIds[1] : typeIds[0]),
                        stats, r.GetProperty("height").GetInt32() / 10.0, r.GetProperty("weight").GetInt32() / 10.0, normal, hiddenName));
                }
                catch (Exception error)
                {
                    AppLog.Warn("dex", $"A form of {species} was skipped: {error.Message}");
                }
            }
            forms.Sort((a, b) => (a.PokemonId == species ? 0 : 1).CompareTo(b.PokemonId == species ? 0 : 1));

            var detail = new DexDetail(genus, height, weight, texts, genderRate, tree, forms);
            Directory.CreateDirectory(Folder);
            await File.WriteAllTextAsync(cache, JsonSerializer.Serialize(detail)).ConfigureAwait(false);
            return detail;
        }
        catch (Exception error)
        {
            AppLog.Warn("dex", $"Details of {species} unavailable: {error.Message}");
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static readonly string[] TypeSlugs =
    [
        "normal", "fighting", "flying", "poison", "ground", "rock", "bug", "ghost", "steel",
        "fire", "water", "grass", "electric", "psychic", "ice", "dragon", "dark", "fairy",
    ];

    private static string FormLabel(string slug, string species)
    {
        var suffix = slug.StartsWith(species, StringComparison.Ordinal) ? slug[species.Length..].Trim('-') : slug;
        return suffix switch
        {
            "" => "Forme normale",
            "mega" => "Méga-évolution",
            "mega-x" => "Méga-évolution X",
            "mega-y" => "Méga-évolution Y",
            "gmax" => "Gigamax",
            "alola" => "Forme d'Alola",
            "galar" => "Forme de Galar",
            "hisui" => "Forme de Hisui",
            "paldea" => "Forme de Paldea",
            "primal" => "Primo-résurgence",
            _ => string.Join(' ', suffix.Split('-').Select(w => w.Length > 0 ? char.ToUpperInvariant(w[0]) + w[1..] : w)),
        };
    }

    /// <summary>French version of an English Pokédex text (the old games have no French text on PokeAPI). Translated once by a free online service, then kept.</summary>
    public static async Task<string?> TranslateAsync(int species, string version, string english)
    {
        var path = Path.Combine(FileSystem.AppDataDirectory, "dextrans", $"{species}_{version}.txt");
        try
        {
            if (File.Exists(path)) return await File.ReadAllTextAsync(path).ConfigureAwait(false);
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var json = await Http.GetStringAsync("https://translate.googleapis.com/translate_a/single?client=gtx&sl=en&tl=fr&dt=t&q=" + Uri.EscapeDataString(english)).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var result = string.Concat(doc.RootElement[0].EnumerateArray().Select(x => x[0].GetString()));
                if (result.Length == 0) return null;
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
            AppLog.Warn("dex", $"Translation of {species}/{version} failed: {error.Message}");
            return null;
        }
    }

    private static async Task<JsonDocument> FetchAsync(string path)
    {
        var text = await Http.GetStringAsync("https://pokeapi.co/api/v2/" + path).ConfigureAwait(false);
        return JsonDocument.Parse(text);
    }

    private static int IdOf(JsonElement species) =>
        int.TryParse((species.GetProperty("url").GetString() ?? "").TrimEnd('/').Split('/')[^1], out var id) ? id : 0;

    private static async Task<EvoNode> ReadNodeAsync(JsonElement node, string condition)
    {
        var next = new List<EvoNode>();
        foreach (var child in node.GetProperty("evolves_to").EnumerateArray())
        {
            var text = "Spécial";
            var details = child.GetProperty("evolution_details");
            if (details.GetArrayLength() > 0) text = await ConditionAsync(details[0]).ConfigureAwait(false);
            next.Add(await ReadNodeAsync(child, text).ConfigureAwait(false));
        }
        return new EvoNode(IdOf(node.GetProperty("species")), condition, next);
    }

    private static async Task<string> ConditionAsync(JsonElement d)
    {
        string? NamedOf(string key) =>
            d.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Object ? v.GetProperty("name").GetString() : null;

        var trigger = NamedOf("trigger");
        var parts = new List<string>();
        if (d.TryGetProperty("min_level", out var level) && level.ValueKind == JsonValueKind.Number) parts.Add($"N. {level.GetInt32()}");
        if (NamedOf("item") is { } item) parts.Add(await FrenchAsync("item", item).ConfigureAwait(false));
        if (trigger == "trade") parts.Add("Échange");
        if (NamedOf("held_item") is { } held) parts.Add("Tient " + await FrenchAsync("item", held).ConfigureAwait(false));
        if (d.TryGetProperty("min_happiness", out var happy) && happy.ValueKind == JsonValueKind.Number) parts.Add("Bonheur");
        if (d.TryGetProperty("min_affection", out var love) && love.ValueKind == JsonValueKind.Number) parts.Add("Affection");
        if (NamedOf("known_move") is { } move) parts.Add(await FrenchAsync("move", move).ConfigureAwait(false));
        if (d.TryGetProperty("time_of_day", out var time) && time.ValueKind == JsonValueKind.String && time.GetString() is { Length: > 0 } tod)
            parts.Add(tod == "day" ? "Jour" : tod == "night" ? "Nuit" : tod);
        if (parts.Count == 0) parts.Add(trigger == "level-up" ? "Niveau" : "Spécial");
        return string.Join(" + ", parts);
    }

    private static async Task<string> FrenchAsync(string kind, string name)
    {
        var key = kind + "/" + name;
        lock (Names)
        {
            if (Names.TryGetValue(key, out var known)) return known;
        }
        var result = name.Replace('-', ' ');
        try
        {
            using var doc = await FetchAsync(key).ConfigureAwait(false);
            foreach (var n in doc.RootElement.GetProperty("names").EnumerateArray())
                if (n.GetProperty("language").GetProperty("name").GetString() == "fr") result = n.GetProperty("name").GetString() ?? result;
        }
        catch (Exception)
        {
            // keep the English name
        }
        lock (Names) { Names[key] = result; }
        return result;
    }
}
