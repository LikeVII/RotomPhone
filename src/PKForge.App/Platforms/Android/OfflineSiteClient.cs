using System.Security.Cryptography;
using System.Text;
using Android.Webkit;
using Java.IO;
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
    }

    public override WebResourceResponse? ShouldInterceptRequest(global::Android.Webkit.WebView? view, IWebResourceRequest? request)
    {
        var url = request?.Url;
        if (url is null) return null;
        var host = (url.Host ?? "").ToLowerInvariant();
        var path = url.EncodedPath ?? "/";
        var own = OwnHosts.Contains(host);
        var file = Locate(host, own, path, own ? null : url.EncodedQuery);
        var spa = false;
        if (file is null && own && !HasExtension(path)) { file = Locate(host, true, "/", null); spa = file is not null; }
        if (file is null) return NotFound();
        try
        {
            var mime = spa ? "text/html" : MimeOf(host, file);
            var text = mime.StartsWith("text/", StringComparison.Ordinal) || mime is "application/json" or "image/svg+xml" or "application/manifest+json";
            var headers = new Dictionary<string, string> { ["Access-Control-Allow-Origin"] = "*", ["Cache-Control"] = "no-store" };
            return new WebResourceResponse(mime, text ? "utf-8" : null, 200, "OK", headers, new FileInputStream(file));
        }
        catch (Exception) { return NotFound(); }
    }

    private static WebResourceResponse NotFound() =>
        new("text/plain", "utf-8", 404, "Not Found", new Dictionary<string, string>(), new ByteArrayInputStream([]));

    private static bool HasExtension(string path) => Path.GetFileName(path.TrimEnd('/')).Contains('.');

    // The same naming as the extractor's mirror_path().
    private static string? Locate(string host, bool own, string rawPath, string? query)
    {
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
        }
        return null;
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
