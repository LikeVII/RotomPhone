using System.IO.Compression;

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
    public static async Task<string> ExportAsync()
    {
        var path = Path.Combine(FileSystem.CacheDirectory, "site-copie-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".zip");
        if (File.Exists(path)) File.Delete(path);
        await Task.Run(() => ZipFile.CreateFromDirectory(Root, path, CompressionLevel.Fastest, false));
        return path;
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
    private readonly Button _live = new() { BackgroundColor = Color.FromArgb("#475569"), TextColor = Colors.White };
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
        void ShowLive() => _live.Text = OfflineSite.LiveFill ? "Connexion au site : activée (appuie pour couper)" : "Connexion au site : coupée (appuie pour activer)";
        ShowLive();
        _live.Clicked += (_, _) => { OfflineSite.LiveFill = !OfflineSite.LiveFill; ShowLive(); };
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
            Children = { new Label { Text = "Copie locale du site des cartes", TextColor = Colors.White, FontSize = 20, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.Center }, _status, _open, _pick, _live, _save, _erase },
        });

        var body = new Grid();
        body.Add(_web);
        body.Add(_import);
        var root = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        root.Add(bar, 0, 0);
        root.Add(body, 0, 1);
        Content = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (OfflineSite.Installed) { if (!_loaded) Open(); } else ShowImport();
    }

    protected override bool OnBackButtonPressed()
    {
        _ = GoBackAsync();
        return true;
    }

    // The French pages when the copy has them, else the site's own default language.
    private static string StartUrl() =>
        File.Exists(Path.Combine(OfflineSite.Root, "fr", "maps", "index.html")) ? "https://pokemaps.net/fr/maps" : "https://pokemaps.net/maps";

    private void Open()
    {
        _loaded = true;
        _import.IsVisible = false;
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
