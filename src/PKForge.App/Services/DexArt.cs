namespace PKForge.App.Services;

/// <summary>
/// The official artwork (Ken Sugimori style) of a species from the PokeAPI sprite database. Fetched the first time it is shown,
/// then kept on the phone. A miss is remembered for a day so a network blip does not blind a Pokémon forever.
/// </summary>
public static class DexArt
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly SemaphoreSlim Gate = new(6);
    private static readonly TimeSpan MissTtl = TimeSpan.FromHours(20);

    private static string Folder => Path.Combine(FileSystem.AppDataDirectory, "dexart");

    public static string? CachedPath(int species)
    {
        var path = Path.Combine(Folder, $"{species}.png");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Local path of the artwork, or null (offline the first time, or unknown).</summary>
    public static async Task<string?> GetAsync(int species, bool shiny = false, bool female = false, bool home = false)
    {
        var cache = Path.Combine(Folder, $"{species}{(female ? "_f" : "")}{(shiny ? "_s" : "")}{(home && !female ? "_h" : "")}.png");
        var miss = cache + ".miss";
        if (File.Exists(cache)) return cache;
        if (IsFreshMiss(miss)) return null;

        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (File.Exists(cache)) return cache;
            System.IO.Directory.CreateDirectory(Folder);
            var bytes = await Http.GetByteArrayAsync(
                (female
                    ? $"https://raw.githubusercontent.com/PokeAPI/sprites/master/sprites/pokemon/other/home/{(shiny ? "shiny/" : "")}female/{species}.png"
                    : home
                        ? $"https://raw.githubusercontent.com/PokeAPI/sprites/master/sprites/pokemon/other/home/{(shiny ? "shiny/" : "")}{species}.png"
                        : $"https://raw.githubusercontent.com/PokeAPI/sprites/master/sprites/pokemon/other/official-artwork/{(shiny ? "shiny/" : "")}{species}.png")).ConfigureAwait(false);
            await File.WriteAllBytesAsync(cache, bytes).ConfigureAwait(false);
            return cache;
        }
        catch (Exception)
        {
            try { await File.WriteAllTextAsync(miss, DateTimeOffset.UtcNow.ToString("O")).ConfigureAwait(false); }
            catch (Exception) { /* nothing to remember */ }
            return null;
        }
        finally
        {
            Gate.Release();
        }
    }

    private static bool IsFreshMiss(string miss)
    {
        try
        {
            if (!File.Exists(miss)) return false;
            var written = DateTimeOffset.Parse(File.ReadAllText(miss), System.Globalization.CultureInfo.InvariantCulture);
            if (DateTimeOffset.UtcNow - written < MissTtl) return true;
            File.Delete(miss);
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
