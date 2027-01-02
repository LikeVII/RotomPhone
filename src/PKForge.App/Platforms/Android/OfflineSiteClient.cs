using System.Security.Cryptography;
using System.Text;
using Android.Webkit;
using PKForge.App.Views;

namespace PKForge.App.Platforms.Android;

/// <summary>Answers every request of the web view from the offline copy of the site; anything else gets a quiet "not found", so nothing leaves the phone.</summary>
public sealed class OfflineSiteClient : WebViewClient
{
    private static readonly string[] OwnHosts = ["pokemaps.net", "www.pokemaps.net"];

    public static void Attach(global::Android.Webkit.WebView view)
    {
        var s = view.Settings;
        s.JavaScriptEnabled = true;
        s.DomStorageEnabled = true;
        s.MediaPlaybackRequiresUserGesture = false;
        s.AllowFileAccess = false;
        s.AllowContentAccess = false;
        view.SetWebViewClient(new OfflineSiteClient());
        view.SetWebChromeClient(new OfflineChrome());
    }

    public override void OnPageFinished(global::Android.Webkit.WebView? view, string? url)
    {
        base.OnPageFinished(view, url);
        if (view is null) return;
        OfflineTweaks.RememberFrom(url);
        if (OfflineTweaks.Enabled) view.EvaluateJavascript(OfflineTweaks.Script(), null);
    }

    public override WebResourceResponse? ShouldInterceptRequest(global::Android.Webkit.WebView? view, IWebResourceRequest? request)
    {
        var url = request?.Url;
        if (url is null) return null;
        var host = (url.Host ?? "").ToLowerInvariant();
        var path = url.EncodedPath ?? "/";
        var own = OwnHosts.Contains(host);
        var file = Locate(host, own, path, own ? null : url.EncodedQuery);
        // A picture asked as .png may only exist as .webp (and the other way round): same picture, other wrapper.
        if (file is null && own)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            foreach (var other in ext == ".png" ? new[] { ".webp" } : ext == ".webp" ? new[] { ".png" } : Array.Empty<string>())
                file ??= Locate(host, true, path[..^ext.Length] + other, null);
        }
        var spa = false;
        // Only a page the person navigates to falls back to the site's home page; a data request must get a real "not found".
        if (file is null && own && !HasExtension(path)) { file = Locate(host, true, "/", null); spa = file is not null; }
        // What the copy lacks is left to the web view itself, as when the person visits the site normally (needs a connection).
        if (file is null && own && OfflineSite.LiveFill) { OfflineLog.Add("NET", path); return null; }
        if (file is null) { if (own) OfflineSite.NoteMissing(path); OfflineLog.Add("404", path.Contains("/tiles/", StringComparison.Ordinal) ? "tiles " + path[..path.LastIndexOf('/')] + " " + Path.GetExtension(path) : host + path + (own || string.IsNullOrEmpty(url.EncodedQuery) ? "" : "?" + url.EncodedQuery)); return NotFound(); }
        try
        {
            var mime = spa ? "text/html" : MimeOf(host, file);
            var text = mime.StartsWith("text/", StringComparison.Ordinal) || mime is "application/json" or "image/svg+xml" or "application/manifest+json";
            var headers = new Dictionary<string, string> { ["Access-Control-Allow-Origin"] = "*", ["Cache-Control"] = "no-store" };
            OfflineLog.Add("OK", spa ? "page " + path : path.Contains("/tiles/", StringComparison.Ordinal) ? "tiles " + path[..path.LastIndexOf('/')] : host + path);
            return new WebResourceResponse(mime, text ? "utf-8" : null, 200, "OK", headers, System.IO.File.OpenRead(file));
        }
        catch (Exception ex) { OfflineLog.Add("ERR", path + " " + ex.Message); return NotFound(); }
    }

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("RotomPhone-offline-fill/1.0 (personal use)");
        return c;
    }

    private static string? FillFromSite(string rawPath, string? query, bool allowHtml)
    {
        if (!OfflineSite.LiveFill) return null;     // strict offline mode: nothing is ever taken from the site
        try
        {
            var target = PathFor("pokemaps.net", true, rawPath, null);
            if (target is null) return null;
            using var response = Http.GetAsync("https://pokemaps.net" + rawPath + (string.IsNullOrEmpty(query) ? "" : "?" + query)).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode) { OfflineLog.Add("FAIL", (int)response.StatusCode + " " + rawPath); return null; }
            var type = response.Content.Headers.ContentType?.MediaType ?? "";
            if (!allowHtml && type.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)) return null; // the site's home page standing in for a missing file
            var bytes = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            if (bytes.Length == 0) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temp = target + ".part";
            System.IO.File.WriteAllBytes(temp, bytes);
            System.IO.File.Move(temp, target, true);
            OfflineLog.Add("NET", rawPath);
            return target;
        }
        catch (Exception ex) { OfflineLog.Add("FAIL", ex.GetType().Name + " " + rawPath); return null; }
    }

    private static WebResourceResponse NotFound() =>
        new("text/plain", "utf-8", 404, "Not Found", new Dictionary<string, string>(), new MemoryStream());

    // A page (as opposed to a data request): the person navigated to it, or the request asks for HTML.
    private static bool WantsPage(IWebResourceRequest request)
    {
        if (request.IsForMainFrame) return true;
        var headers = request.RequestHeaders;
        return headers is not null && headers.TryGetValue("Accept", out var accept) && accept is not null && accept.Contains("text/html", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasExtension(string path) => Path.GetFileName(path.TrimEnd('/')).Contains('.');

    // The same naming as the extractor's mirror_path().
    private static string? Locate(string host, bool own, string rawPath, string? query)
    {
        var full = PathFor(host, own, rawPath, query);
        return full is not null && System.IO.File.Exists(full) ? full : null;
    }

    private static string? PathFor(string host, bool own, string rawPath, string? query)
    {
        string? first = null;
        foreach (var candidate in new[] { rawPath, Uri.UnescapeDataString(rawPath) }.Distinct())
        {
            var path = candidate.Length == 0 ? "/" : candidate;
            if (path.EndsWith('/') || !Path.GetFileName(path).Contains('.')) path = path.TrimEnd('/') + "/index.html";
            var segs = path.Split('/').Where(x => x.Length > 0 && x != "." && x != "..").Select(Clean).ToList();
            if (segs.Count == 0) continue;
            if (!own)
            {
                if (!string.IsNullOrEmpty(query)) segs[^1] += "__" + Hash(query);
                segs.InsertRange(0, ["_external", host]);
            }
            var full = Path.Combine(new[] { OfflineSite.Root }.Concat(segs).ToArray());
            if (System.IO.File.Exists(full)) return full;
            first ??= full;
        }
        return first;
    }

    private static string Clean(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var c in s) b.Append("<>:\"|?*\\".Contains(c) ? '_' : c);
        return b.ToString();
    }

    private static string Hash(string query) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(query))).ToLowerInvariant()[..8];

    private static string MimeOf(string host, string file)
    {
        if (host == "fonts.googleapis.com") return "text/css";
        return Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".html" or ".htm" => "text/html",
            ".js" or ".mjs" => "text/javascript",
            ".css" => "text/css",
            ".json" or ".map" => "application/json",
            ".webmanifest" => "application/manifest+json",
            ".webp" => "image/webp",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".avif" => "image/avif",
            ".svg" => "image/svg+xml",
            ".ico" => "image/x-icon",
            ".woff2" => "font/woff2",
            ".woff" => "font/woff",
            ".ttf" => "font/ttf",
            ".otf" => "font/otf",
            ".wasm" => "application/wasm",
            ".glb" => "model/gltf-binary",
            ".gltf" => "model/gltf+json",
            ".mp3" => "audio/mpeg",
            ".ogg" => "audio/ogg",
            ".wav" => "audio/wav",
            ".mp4" => "video/mp4",
            ".webm" => "video/webm",
            ".txt" => "text/plain",
            ".xml" => "text/xml",
            _ => "application/octet-stream",
        };
    }
}


/// <summary>Keeps the errors the site's scripts report, for the journal.</summary>
public sealed class OfflineChrome : WebChromeClient
{
    public override bool OnConsoleMessage(ConsoleMessage? message)
    {
        if (message is not null)
            OfflineLog.Add("JS-" + (message.InvokeMessageLevel()?.Name() ?? "?"), (message.Message() ?? "") + " @" + Path.GetFileName(message.SourceId() ?? "") + ":" + message.LineNumber());
        return true;
    }
}
