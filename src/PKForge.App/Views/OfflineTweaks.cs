using System.Text;
using System.Text.RegularExpressions;

namespace PKForge.App.Views;

/// <summary>
/// What we hide or change on the site's pages, kept in one place so it can all be switched off at once
/// ("Affichage simplifié" in the Cartes panel) and the original site appears again.
/// </summary>
public static class OfflineTweaks
{
    public const string DefaultMap = "/fr/maps/rby/kanto";

    /// <summary>Things hidden with CSS: id, what it is, the CSS that hides it. Each one is a line that can be removed alone.</summary>
    public static readonly (string Id, string Label, string Css)[] Rules = [];

    /// <summary>Hidden sections: pages that send back to the last map, and links to them that disappear. One word each, removable alone.</summary>
    public static readonly string[] HiddenSections =
        ["blog", "press", "help", "news", "nuzlocke", "winds-waves", "internal"];

    public static bool Enabled
    {
        get { try { return Preferences.Default.Get("site_tweaks", true); } catch (Exception) { return true; } }
        set { try { Preferences.Default.Set("site_tweaks", value); } catch (Exception) { /* not kept */ } }
    }

    public static string LastMap
    {
        get { try { return Preferences.Default.Get("site_last_map", ""); } catch (Exception) { return ""; } }
        set { try { Preferences.Default.Set("site_last_map", value); } catch (Exception) { /* not kept */ } }
    }

    /// <summary>The page the screen opens on: the last map seen, or Kanto gen 1 the first time.</summary>
    public static string StartPath() => LastMap.Length > 0 ? LastMap : DefaultMap;

    private static readonly Regex MapPath = new(@"^/(fr/)?maps/[a-z0-9-]+/[a-z0-9-]+(/[a-z0-9-]+)*$", RegexOptions.Compiled);

    /// <summary>Remembers the map shown in <paramref name="url"/> (ignores the home page, the list of games and other pages).</summary>
    public static void RememberFrom(string? url)
    {
        if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return;
        if (!u.Host.EndsWith("pokemaps.net", StringComparison.OrdinalIgnoreCase)) return;
        var p = u.AbsolutePath.TrimEnd('/');
        if (!MapPath.IsMatch(p)) return;
        if (!p.StartsWith("/fr/", StringComparison.Ordinal)) p = "/fr" + p;
        if (p != LastMap) LastMap = p;
    }

    private static string HiddenJs() => "[" + string.Join(",", HiddenSections.Select(x => "'" + x + "'")) + "]";

    /// <summary>The script put in every page: sends the home page (and the logo) to the last map, and adds the hiding CSS.</summary>
    public static string Script()
    {
        var css = new StringBuilder();
        foreach (var r in Rules) css.Append(r.Css).Append('\n');
        var home = StartPath().Replace("\\", "\\\\").Replace("'", "\\'");
        var cssJs = css.ToString().Replace("\\", "\\\\").Replace("'", "\\'").Replace("\n", "\\n");
        return "(function(){window.__rpHome='" + home + "';"
            + "var isHome=function(p){p=p.replace(/\\/+$/,'');return p===''||p==='/fr'||p==='/en';};"
            + "var hid=" + HiddenJs() + ";"
            + "var isHid=function(p){var m=p.match(/^\\/(?:fr\\/|en\\/)?([^\\/]+)/);return !!m&&hid.indexOf(m[1])>=0;};"
            + "if(isHome(location.pathname)||isHid(location.pathname)){location.replace(window.__rpHome);return;}"
            + "var hideLinks=function(){document.querySelectorAll('a[href]').forEach(function(a){var u;try{u=new URL(a.href,location.href);}catch(x){return;}if(u.origin===location.origin&&isHid(u.pathname)){var li=a.closest('li')||a;li.style.display='none';}});};"
            + "hideLinks();if(!window.__rpO){window.__rpO=1;new MutationObserver(hideLinks).observe(document.documentElement,{childList:true,subtree:true});}"
            + "if(!window.__rpT){window.__rpT=1;document.addEventListener('click',function(e){var a=e.target&&e.target.closest?e.target.closest('a[href]'):null;if(!a)return;var u;try{u=new URL(a.href,location.href);}catch(x){return;}"
            + "if(u.origin!==location.origin||!isHome(u.pathname))return;e.preventDefault();e.stopPropagation();location.assign(window.__rpHome);},true);}"
            + "var s=document.getElementById('rp-tweaks');if(!s){s=document.createElement('style');s.id='rp-tweaks';(document.head||document.documentElement).appendChild(s);}s.textContent='" + cssJs + "';})();";
    }
}
