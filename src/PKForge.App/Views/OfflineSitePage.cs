using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace PKForge.App.Views;

/// <summary>A web view that plays the person's own offline copy of the maps site (nothing is fetched from the internet).</summary>
public sealed class OfflineWebView : WebView;

/// <summary>What the site asked for and did not find, and the errors it reported: shown by the "Journal" button so a gap in the copy can be found.</summary>
public static class OfflineLog
{
    private static readonly object Gate = new();
    private static readonly List<string> Lines = [];
    private static readonly HashSet<string> Seen = [];

    public static void Add(string kind, string text)
    {
        lock (Gate)
        {
            var line = kind + " " + text;
            if (Lines.Count < 700 && Seen.Add(line)) Lines.Add(line);
        }
    }

    public static string Dump() { lock (Gate) return Lines.Count == 0 ? "(rien)" : string.Join("\n", Lines); }
    public static void Clear() { lock (Gate) { Lines.Clear(); Seen.Clear(); } }
}

/// <summary>Where the offline copy lives and how the zips made by the extractor are put into it.</summary>
public static class OfflineSite
{
    public static string Root => Path.Combine(FileSystem.AppDataDirectory, "site");
    public static string PacksFile => Path.Combine(Root, "_packs_installed.txt");
    /// <summary>Removes the whole offline copy so fresh zips can be imported.</summary>
    public static void Erase()
    {
        try { if (Directory.Exists(Root)) Directory.Delete(Root, true); } catch (IOException) { /* what stays is overwritten by the next import */ }
        OfflineLog.Clear();
    }

    /// <summary>When on, a file the copy lacks is taken once from the live site. Turn it off to prove the copy stands alone.</summary>
    public static bool LiveFill
    {
        get { try { return Preferences.Default.Get("site_live_fill", true); } catch (Exception) { return true; } }
        set { try { Preferences.Default.Set("site_live_fill", value); } catch (Exception) { /* not kept */ } }
    }

    /// <summary>Packs the whole copy (including what was taken live) into one zip in the cache, ready to be shared or saved.</summary>
    private static readonly object MissGate = new();
    private static HashSet<string>? _miss;
    public static string MissingFile => Path.Combine(FileSystem.AppDataDirectory, "site-missing.txt");

    /// <summary>Remembers a file the site asked for and the copy lacked, so the next "Compléter" fetches exactly those.</summary>
    public static void NoteMissing(string path)
    {
        try
        {
            lock (MissGate)
            {
                _miss ??= File.Exists(MissingFile) ? new HashSet<string>(File.ReadAllLines(MissingFile)) : [];
                if (_miss.Count < 30000 && path.StartsWith('/') && _miss.Add(path)) File.AppendAllText(MissingFile, path + "\n");
            }
        }
        catch (Exception) { /* the note is only a convenience */ }
    }

    public static List<string> ReadMissing()
    {
        try { lock (MissGate) return File.Exists(MissingFile) ? File.ReadAllLines(MissingFile).Where(x => x.StartsWith('/')).Distinct().ToList() : []; }
        catch (Exception) { return []; }
    }

    public static async Task<string> ExportAsync()
    {
        var path = Path.Combine(FileSystem.CacheDirectory, "site-copie-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".zip");
        if (File.Exists(path)) File.Delete(path);
        await Task.Run(() => ZipFile.CreateFromDirectory(Root, path, CompressionLevel.Fastest, false));
        return path;
    }

    /// <summary>The newest two copies of every script and text table (Kanto gen 1 and gen 3 only), cut into zips small enough to send.</summary>
    public static async Task<List<string>> ExportTextsAsync()
    {
        var parts = new List<string>();
        await Task.Run(() =>
        {
            foreach (var old in Directory.EnumerateFiles(FileSystem.CacheDirectory, "textes-kanto-*.zip")) { try { File.Delete(old); } catch (IOException) { /* left */ } }
            var assets = Path.Combine(Root, "assets");
            if (!Directory.Exists(assets)) return;
            var files = new List<FileInfo>();
            foreach (var f in Directory.EnumerateFiles(assets, "*", SearchOption.TopDirectoryOnly))
            {
                var n = Path.GetFileName(f);
                var ok = n.EndsWith(".js", StringComparison.Ordinal)
                    || (n.EndsWith(".json", StringComparison.Ordinal) && (!n.StartsWith("gen", StringComparison.Ordinal) || n.StartsWith("gen1-", StringComparison.Ordinal) || n.StartsWith("gen3-kanto", StringComparison.Ordinal)));
                if (ok) files.Add(new FileInfo(f));
            }
            static string Family(string n) => Regex.Replace(n, @"-[A-Za-z0-9_\-]{8}(\.[a-z]+)$", "$1");
            var keep = files.GroupBy(f => Family(f.Name)).SelectMany(g => g.OrderByDescending(f => f.LastWriteTimeUtc).Take(2)).OrderBy(f => f.Name).ToList();
            ZipArchive? zip = null; long used = 0; var idx = 0;
            try
            {
                foreach (var f in keep)
                {
                    if (zip is null || used > 45_000_000)
                    {
                        zip?.Dispose();
                        var path = Path.Combine(FileSystem.CacheDirectory, $"textes-kanto-{++idx}.zip");
                        parts.Add(path);
                        zip = ZipFile.Open(path, ZipArchiveMode.Create);
                        used = 0;
                    }
                    zip.CreateEntryFromFile(f.FullName, "assets/" + f.Name, CompressionLevel.Optimal);
                    used += f.Length;
                }
            }
            finally { zip?.Dispose(); }
        });
        return parts;
    }

    private static string Begin(string tag) => ",\"~gen1-begin-" + tag + "\":\"\"";
    private static string End(string tag) => ",\"~gen1-end-" + tag + "\":\"\"";

    private static string StripPatch(string text, string tag)
    {
        var b = text.IndexOf(Begin(tag), StringComparison.Ordinal);
        if (b < 0) return text;
        var e = text.IndexOf(End(tag), b, StringComparison.Ordinal);
        return e < 0 ? text : text.Remove(b, e + End(tag).Length - b);
    }

    /// <summary>
    /// Adds the French texts of Kanto gen 1 (our own table, shipped with the app) to the site's French term lists, so the map shows them.
    /// Safe to repeat: the block it inserts is replaced, not duplicated.
    /// </summary>
    public static void ApplyFrenchPatch()
    {
        try
        {
            var assets = Path.Combine(Root, "assets");
            if (!Directory.Exists(assets)) return;
            string json;
            using (var st = FileSystem.OpenAppPackageFileAsync("offline/fr-gen1.json").GetAwaiter().GetResult())
            using (var rd = new StreamReader(st)) json = rd.ReadToEnd();
            var table = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];
            var opts = new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
            string Block(string tag)
            {
                var sb = new StringBuilder(Begin(tag));
                foreach (var (k, v) in table) sb.Append(',').Append(System.Text.Json.JsonSerializer.Serialize(k, opts)).Append(':').Append(System.Text.Json.JsonSerializer.Serialize(v, opts));
                return sb.Append(End(tag)).ToString();
            }
            var plain = Block("p");
            var inTemplate = Block("t").Replace("\\", "\\\\").Replace("`", "\\`").Replace("${", "\\${");
            // The site only offers French for the maps it lists; Kanto gen 1 is not in that list, so it sends the page back to English.
            const string listStart = "[\"/maps/b2w2/unova\",\"/maps/bdsp/sinnoh\"";
            foreach (var file in Directory.EnumerateFiles(assets, "languages-*.js"))
            {
                var text = File.ReadAllText(file);
                var at = text.IndexOf(listStart, StringComparison.Ordinal);
                if (at < 0 || text.Contains("[\"/maps/rby/kanto\",\"/maps/b2w2/unova\"", StringComparison.Ordinal)) continue;
                File.WriteAllText(file, text.Remove(at, 1).Insert(at, "[\"/maps/rby/kanto\","));
            }
            foreach (var file in Directory.EnumerateFiles(assets, "fr-*.js"))
            {
                var text = File.ReadAllText(file);
                var original = text;
                // 1) the table of whole interface strings (a JSON text inside a template literal)
                var at = text.IndexOf("\"Only location\":\"Seul lieu\"", StringComparison.Ordinal);
                if (at >= 0)
                {
                    var start = text.LastIndexOf("JSON.parse(`", at, StringComparison.Ordinal);
                    var end = text.IndexOf("`)", at, StringComparison.Ordinal);
                    if (start >= 0 && end >= 0)
                    {
                        start += "JSON.parse(`".Length;
                        var inner = StripPatch(text[start..end], "t");
                        var close = inner.LastIndexOf('}');
                        if (close >= 0) text = text[..start] + inner.Insert(close, inTemplate) + text[end..];
                    }
                }
                // 2) the map terms (a plain object written in the script): find its closing brace from a key known to be inside it
                text = StripPatch(text, "p");
                var key = text.IndexOf("\"Aquacorde Town shop 1\":", StringComparison.Ordinal);
                if (key >= 0)
                {
                    var inStr = false;
                    for (var i = key; i < text.Length; i++)
                    {
                        var c = text[i];
                        if (inStr) { if (c == '\\') i++; else if (c == '"') inStr = false; continue; }
                        if (c == '"') { inStr = true; continue; }
                        if (c == '}') { text = text.Insert(i, plain); break; }
                    }
                }
                if (text != original) File.WriteAllText(file, text);
            }
        }
        catch (Exception) { /* the site still works in English for those texts */ }
    }

    private static readonly HttpClient Http = MakeHttp();
    private static HttpClient MakeHttp()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("RotomPhone-offline-fill/1.0 (personal use)");
        return c;
    }

    private static readonly Regex NameRx = new(@"[A-Za-z0-9_.\-]+-[A-Za-z0-9_\-]{4,12}\.(?:js|css|png|svg|webp|jpe?g|woff2?|json)", RegexOptions.Compiled);

    private static string LocalPath(string rawPath) => PathUnder(Root, rawPath);

    /// <summary>The file a site path is stored in under <paramref name="root"/> (same rules as the extractor and the request interceptor).</summary>
    public static string PathUnder(string root, string rawPath)
    {
        var path = rawPath.Length == 0 ? "/" : rawPath;
        if (path.EndsWith('/') || !Path.GetFileName(path).Contains('.')) path = path.TrimEnd('/') + "/index.html";
        var segs = path.Split('/').Where(x => x.Length > 0 && x != "." && x != "..").Select(x => new string(x.Select(c => "<>:\"|?*\\".Contains(c) ? '_' : c).ToArray()));
        return Path.Combine(new[] { root }.Concat(segs).ToArray());
    }

    private static async Task<bool> TakeAsync(string rawPath, bool allowHtml)
    {
        try
        {
            var target = LocalPath(rawPath);
            if (File.Exists(target)) return false;
            using var response = await Http.GetAsync("https://pokemaps.net" + rawPath);
            if (!response.IsSuccessStatusCode) { OfflineLog.Add("FAIL", (int)response.StatusCode + " " + rawPath); return false; }
            if (!allowHtml && (response.Content.Headers.ContentType?.MediaType ?? "").StartsWith("text/html", StringComparison.OrdinalIgnoreCase)) return false;
            var bytes = await response.Content.ReadAsByteArrayAsync();
            if (bytes.Length == 0) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllBytesAsync(target + ".part", bytes);
            File.Move(target + ".part", target, true);
            OfflineLog.Add("PRE", rawPath);
            return true;
        }
        catch (Exception ex) { OfflineLog.Add("FAIL", ex.GetType().Name + " " + rawPath); return false; }
    }

    /// <summary>Walks the copy like a browser would, without the person visiting anything: opens the map pages (French and default),
    /// reads every script, style and page for the files they name, takes what is missing from the site, and repeats until nothing new shows up.</summary>
    public static async Task<int> PreloadAsync(Action<string> progress)
    {
        var scopes = new[] { "gen1-kanto", "gen2-johto", "gen3-hoenn", "gen3-kanto", "gen3-orre", "gen3-sevii", "gen4-johto", "gen4-sinnoh", "gen5-unova", "gen6-kalos", "gen7-alola", "gen8-galar", "gen8-hisui", "gen8-sinnoh", "gen9-blueberry", "gen9-kitakami", "gen9-lumiose", "gen9-paldea" };
        var added = 0;
        var seeds = new List<string> { "/", "/maps", "/fr", "/fr/maps" };
        foreach (var sc in scopes) { seeds.Add("/maps/" + sc); seeds.Add("/fr/maps/" + sc); }
        foreach (var page in seeds)
            if (await TakeAsync(page, true)) added++;
        var read = new HashSet<string>();
        for (var round = 1; round <= 8; round++)
        {
            var want = new HashSet<string>();
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is not (".js" or ".css" or ".html") || !read.Add(file)) continue;
                string text;
                try { text = await File.ReadAllTextAsync(file, Encoding.UTF8); } catch (IOException) { continue; }
                foreach (Match m in NameRx.Matches(text))
                {
                    var path = "/assets/" + m.Value;
                    if (!File.Exists(LocalPath(path))) want.Add(path);
                }
            }
            if (want.Count == 0) break;
            var found = 0;
            var queue = new Queue<string>(want);
            var workers = Enumerable.Range(0, 3).Select(async _ =>
            {
                while (true)
                {
                    string next;
                    lock (queue) { if (queue.Count == 0) return; next = queue.Dequeue(); }
                    if (await TakeAsync(next, false)) Interlocked.Increment(ref found);
                    progress($"Tour {round} : {found} fichiers pris, {queue.Count} à voir…");
                }
            }).ToArray();
            await Task.WhenAll(workers);
            added += found;
            if (found == 0) break;
        }
        return added;
    }

    public static bool Installed => File.Exists(Path.Combine(Root, "index.html")) || InstalledPacks().Count > 0;

    public static IReadOnlyList<string> InstalledPacks()
    {
        try { return File.Exists(PacksFile) ? File.ReadAllLines(PacksFile).Where(l => l.Length > 0).Distinct().ToList() : []; }
        catch (IOException) { return []; }
    }

    /// <summary>Lets the person pick one or several zips (base pack, map packs, shiny pack) and unpacks them all into the same folder.</summary>
    public static async Task<int> ImportAsync(Action<string> progress)
    {
        var zipType = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            [DevicePlatform.Android] = ["application/zip", "application/x-zip-compressed", "application/octet-stream"],
            [DevicePlatform.WinUI] = [".zip"],
            [DevicePlatform.iOS] = ["public.zip-archive"],
            [DevicePlatform.MacCatalyst] = ["public.zip-archive"],
        });
        var picked = (await FilePicker.Default.PickMultipleAsync(new PickOptions { PickerTitle = "Choisis les zips du site", FileTypes = zipType }))?.ToList();
        if (picked is null || picked.Count == 0) return 0;
        Directory.CreateDirectory(Root);
        var rootFull = Path.GetFullPath(Root) + Path.DirectorySeparatorChar;
        var total = 0;
        var failed = new List<string>();
        foreach (var file in picked)
        {
            try
            {
            await using (var stream = await file.OpenReadAsync())
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var n = 0;
                foreach (var entry in zip.Entries)
                {
                    var name = entry.FullName.Replace('\\', '/');
                    if (name.StartsWith("_site/", StringComparison.Ordinal)) name = name["_site/".Length..];
                    if (name.Length == 0 || name.EndsWith('/')) continue;
                    var target = Path.GetFullPath(Path.Combine(Root, name.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(rootFull, StringComparison.Ordinal)) continue; // never write outside the site folder
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    await using (var source = entry.Open())
                    await using (var output = File.Create(target)) await source.CopyToAsync(output);
                    n++;
                    if (n % 250 == 0) progress($"{file.FileName} : {n} fichiers…");
                }
                total += n;
            }
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                failed.Add(file.FileName + " (" + (ex is InvalidDataException ? "zip incomplet, recopie-le" : ex.Message) + ")");
                try { if (file.FullPath.StartsWith(FileSystem.CacheDirectory, StringComparison.Ordinal)) File.Delete(file.FullPath); } catch (Exception) { /* left for the system */ }
                continue;
            }
            try { File.AppendAllText(PacksFile, file.FileName + Environment.NewLine); } catch (IOException) { /* only a memo */ }
            // The picker made its own copy in the cache: free the room.
            try { if (file.FullPath.StartsWith(FileSystem.CacheDirectory, StringComparison.Ordinal)) File.Delete(file.FullPath); } catch (Exception) { /* left for the system */ }
        }
        if (failed.Count > 0) throw new InvalidDataException("Pas importés : " + string.Join(" ; ", failed) + (total > 0 ? $". Les autres sont bons ({total} fichiers)." : ""));
        return total;
    }
}

public sealed class OfflineSitePage : ContentPage
{
    private readonly OfflineWebView _web = new() { BackgroundColor = Color.FromArgb("#101820") };
    private readonly Grid _import = new() { BackgroundColor = Color.FromArgb("#101820"), IsVisible = false };
    private readonly Label _status = new() { TextColor = Colors.White, FontSize = 15, HorizontalTextAlignment = TextAlignment.Center };
    private readonly Button _pick = new() { Text = "Importer les zips du site", BackgroundColor = Color.FromArgb("#3B82F6"), TextColor = Colors.White };
    private readonly Button _open = new() { Text = "Ouvrir les cartes", BackgroundColor = Color.FromArgb("#16A34A"), TextColor = Colors.White, IsVisible = false };
    private readonly Button _tweaks = new() { BackgroundColor = Color.FromArgb("#475569"), TextColor = Colors.White };
    private readonly Button _live = new() { BackgroundColor = Color.FromArgb("#475569"), TextColor = Colors.White };
    private readonly Button _pre = new() { Text = "Tout précharger (connexion requise)", BackgroundColor = Color.FromArgb("#7C3AED"), TextColor = Colors.White };
    private readonly Button _collect = new() { Text = "Collecte finale (connexion requise)", BackgroundColor = Color.FromArgb("#7C3AED"), TextColor = Colors.White };
    private readonly Button _texts = new() { Text = "Exporter les textes Kanto (traduction)", BackgroundColor = Color.FromArgb("#475569"), TextColor = Colors.White };
    private readonly Button _save = new() { Text = "Sauvegarder la copie", BackgroundColor = Color.FromArgb("#475569"), TextColor = Colors.White };
    private readonly Button _erase = new() { Text = "Tout effacer", BackgroundColor = Color.FromArgb("#B91C1C"), TextColor = Colors.White };
    private bool _loaded;

    public OfflineSitePage()
    {
        NavigationPage.SetHasNavigationBar(this, false);
        BackgroundColor = Color.FromArgb("#101820");
        var back = new Button { Text = "‹ Retour", BackgroundColor = Colors.Transparent, TextColor = Colors.White, HeightRequest = 40, Padding = new Thickness(12, 0) };
        back.Clicked += async (_, _) => await GoBackAsync();
        var packs = new Button { Text = "Zips", BackgroundColor = Colors.Transparent, TextColor = Colors.White, HeightRequest = 40, Padding = new Thickness(12, 0) };
        packs.Clicked += (_, _) => ShowImport();
        var journal = new Button { Text = "Journal", BackgroundColor = Colors.Transparent, TextColor = Colors.White, HeightRequest = 40, Padding = new Thickness(12, 0) };
        journal.Clicked += async (_, _) =>
        {
            var text = OfflineLog.Dump();
            try { await Clipboard.Default.SetTextAsync(text); } catch (Exception) { /* shown anyway */ }
            await DisplayAlertAsync("Journal copié", text.Length > 1500 ? text[..1500] + "\n…" : text, "OK");
        };
        var reload = new Button { Text = "Recharger", BackgroundColor = Colors.Transparent, TextColor = Colors.White, HeightRequest = 40, Padding = new Thickness(12, 0) };
        reload.Clicked += (_, _) =>
        {
#if ANDROID
            if (_web.Handler?.PlatformView is global::Android.Webkit.WebView wv) { wv.LoadUrl(StartUrl()); return; }
#endif
            _web.Source = StartUrl();
        };
        var bar = new Grid { BackgroundColor = Color.FromArgb("#101820"), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) } };
        bar.Add(back, 0); bar.Add(reload, 1); bar.Add(journal, 2); bar.Add(packs, 3);

        _open.Clicked += (_, _) => Open();
        void ShowLive() => _live.Text = OfflineSite.LiveFill ? "Quand il manque un fichier : le charger en ligne (activé)" : "Quand il manque un fichier : ne rien charger (hors ligne strict)";
        ShowLive();
        _live.Clicked += (_, _) => { OfflineSite.LiveFill = !OfflineSite.LiveFill; ShowLive(); };
        void ShowTweaks() => _tweaks.Text = OfflineTweaks.Enabled ? "Affichage simplifié (activé) : touche pour revoir le site d'origine" : "Site d'origine (affichage simplifié désactivé) : touche pour l'activer";
        ShowTweaks();
        _tweaks.Clicked += (_, _) => { OfflineTweaks.Enabled = !OfflineTweaks.Enabled; ShowTweaks(); };
        _pre.Clicked += async (_, _) =>
        {
            _pre.IsEnabled = false;
            try
            {
                var n = await OfflineSite.PreloadAsync(t => MainThread.BeginInvokeOnMainThread(() => _status.Text = t));
                _status.Text = $"Préchargement fini : {n} fichiers ajoutés. Coupe la connexion au site et fais un tour pour vérifier.";
            }
            catch (Exception ex) { _status.Text = "Préchargement interrompu : " + ex.Message; }
            finally { _pre.IsEnabled = true; }
        };
        _collect.Clicked += async (_, _) => await Navigation.PushAsync(new OfflineCapturePage());
        _save.Clicked += async (_, _) =>
        {
            _save.IsEnabled = false;
            try
            {
                _status.Text = "Préparation du zip de la copie…";
                var zip = await OfflineSite.ExportAsync();
                await Share.Default.RequestAsync(new ShareFileRequest { Title = "Copie du site des cartes", File = new ShareFile(zip) });
                ShowImport();
            }
            catch (Exception ex) { _status.Text = "Sauvegarde impossible : " + ex.Message; }
            finally { _save.IsEnabled = true; }
        };
        _texts.Clicked += async (_, _) =>
        {
            _texts.IsEnabled = false;
            try
            {
                _status.Text = "Préparation des textes…";
                var zips = await OfflineSite.ExportTextsAsync();
                if (zips.Count == 0) { _status.Text = "Aucun texte à exporter."; return; }
                await Share.Default.RequestAsync(new ShareMultipleFilesRequest { Title = "Textes Kanto", Files = zips.Select(z => new ShareFile(z)).ToList() });
                ShowImport();
            }
            catch (Exception ex) { _status.Text = "Export impossible : " + ex.Message; }
            finally { _texts.IsEnabled = true; }
        };
        _pick.Clicked += async (_, _) => await ImportAsync();
        _erase.Clicked += async (_, _) =>
        {
            if (!await DisplayAlertAsync("Tout effacer ?", "Le site hors ligne sera supprimé de l'app. Tu devras réimporter les zips.", "Effacer", "Annuler")) return;
            OfflineSite.Erase();
            _loaded = false;
            _web.Source = "about:blank";
            ShowImport();
        };
        _import.Add(new VerticalStackLayout
        {
            Spacing = 16, Padding = 24, VerticalOptions = LayoutOptions.Center,
            Children = { new Label { Text = "Copie locale du site des cartes", TextColor = Colors.White, FontSize = 20, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center }, _status, _open, _pick, _collect, _live, _tweaks, _save, _texts, _erase, new Label { Text = "Cartes : pokemaps.net, utilisé avec l'accord de son propriétaire.", TextColor = Color.FromArgb("#94A3B8"), FontSize = 12, HorizontalTextAlignment = TextAlignment.Center } },
        });

        var body = new Grid();
        body.Add(_web);
        body.Add(_import);
        var root = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        root.Add(bar, 0, 0);
        root.Add(body, 0, 1);
        Content = root;
    }

    private bool _watching;

    private void RememberMap()
    {
#if ANDROID
        if (_web.Handler?.PlatformView is global::Android.Webkit.WebView wv) OfflineTweaks.RememberFrom(wv.Url);
#endif
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (OfflineSite.Installed) { if (!_loaded) Open(); } else ShowImport();
        _watching = true;
        Dispatcher.StartTimer(TimeSpan.FromSeconds(2), () => { RememberMap(); return _watching; });
    }

    protected override void OnDisappearing()
    {
        _watching = false;
        RememberMap();
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed()
    {
        _ = GoBackAsync();
        return true;
    }

    // The French pages when the copy has them, else the site's own default language.
    private static string StartUrl() =>
        OfflineTweaks.Enabled ? "https://pokemaps.net" + OfflineTweaks.StartPath()
        : File.Exists(Path.Combine(OfflineSite.Root, "fr", "maps", "index.html")) ? "https://pokemaps.net/fr/maps" : "https://pokemaps.net/maps";

    private void Open()
    {
        _loaded = true;
        _import.IsVisible = false;
        _ = OpenAfterPatchAsync();
    }

    private async Task OpenAfterPatchAsync()
    {
        await Task.Run(OfflineSite.ApplyFrenchPatch);
        _web.Source = StartUrl();
    }

    private void ShowImport()
    {
        var packs = OfflineSite.InstalledPacks();
        _status.Text = packs.Count == 0
            ? "Aucun site importé. Choisis d'abord « site-base.zip », puis les cartes que tu veux (site-map-….zip)."
            : $"{packs.Count} zips importés.\n\nTu peux en ajouter d'autres, ou ouvrir les cartes.";
        _open.IsVisible = packs.Count > 0;
        _import.IsVisible = true;
    }

    private async Task ImportAsync()
    {
        _pick.IsEnabled = false;
        try
        {
            var n = await OfflineSite.ImportAsync(s => MainThread.BeginInvokeOnMainThread(() => _status.Text = s));
            if (n > 0 && OfflineSite.Installed) { Open(); try { await _web.EvaluateJavaScriptAsync("location.reload()"); } catch (Exception) { /* page not ready */ } }
            else ShowImport();
        }
        catch (Exception ex) { _status.Text = "Import impossible : " + ex.Message; }
        finally { _pick.IsEnabled = true; }
    }

    private async Task GoBackAsync()
    {
        if (_import.IsVisible && OfflineSite.Installed) { _import.IsVisible = false; return; }
#if ANDROID
        if (_web.Handler?.PlatformView is global::Android.Webkit.WebView wv && wv.CanGoBack()) { wv.GoBack(); return; }
#endif
        await Navigation.PopAsync();
    }
}
