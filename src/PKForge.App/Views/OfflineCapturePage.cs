using System.Text;
using System.Text.Json;

namespace PKForge.App.Views;

/// <summary>
/// One careful, final pass over pokemaps.net (used with its owner's permission): the page opens the real site like a browser,
/// reads what is missing from the offline copy, and stores it. Few requests at a time, pauses between them, stops if the site refuses.
/// </summary>
public sealed class OfflineCapturePage : ContentPage
{
    private static readonly string[] Routes =
    [
        "sm/alola", "frlg/sevii", "frlg/kanto", "sv/kitakami", "sv/paldea", "sv/blueberry", "hgss/johto", "dpp/sinnoh", "rby/kanto",
        "rse/hoenn", "b2w2/unova", "xy/kalos", "swsh/galar", "la/hisui", "bdsp/sinnoh", "lza/lumiose", "gsc/johto",
    ];

    private static readonly string[] Seeds =
    [
        "/", "/fr", "/fr/maps", "/maps",
        "/assets/ci/maps-square/winds-waves/dark/rest.webp",
        "/assets/title-templates-DHFy0wgp.js",
        "/assets/fr-DfoFtzjy.js",
        "/assets/answer-pages-chunk-CoQI3oYT.js",
        "/assets/where-it-lives-7Mco3Xfi.js",
        "/assets/where-it-lives-DID9HhII.css",
        "/assets/encounter-catch-link-CGAuc4OM.js",
        "/assets/interior-manifest-CNyeUa6X.js",
        "/assets/ci/maps-square/lumiose/dark/rest.webp",
        "/assets/ci/cartridges/scarlet.webp",
        "/assets/ci/maps-square/kitakami/dark/rest.webp",
        "/assets/ci/maps-square/paldea/dark/rest.webp",
        "/assets/ci/cartridges/legends-za.webp",
        "/assets/ci/cartridges/violet.webp",
        "/assets/ci/maps-square/hisui/dark/rest.webp",
        "/assets/ci/maps-square/blueberry/dark/rest.webp",
        "/assets/ci/maps-square/alola/dark/rest.webp",
        "/assets/ci/maps-square/galar/dark/rest.webp",
        "/assets/ci/maps-square/sinnoh-bdsp/dark/rest.webp",
        "/assets/ci/cartridges/legends-arceus.webp",
        "/assets/ci/maps-square/sinnoh/dark/rest.webp",
        "/assets/ci/cartridges/diamond.webp",
        "/assets/ci/maps-square/unova-b2w2/dark/rest.webp",
        "/assets/ci/cartridges/heartgold.webp",
        "/assets/ci/maps-square/johto-hgss/dark/rest.webp",
        "/assets/ci/cartridges/platinum.webp",
        "/assets/ci/maps-square/hoenn/dark/rest.webp",
        "/assets/ci/cartridges/ruby.webp",
        "/assets/ci/maps-square/kalos/dark/rest.webp",
        "/assets/ci/cartridges/emerald.webp",
        "/assets/ci/cartridges/soulsilver.webp",
        "/assets/ci/cartridges/sapphire.webp",
        "/assets/ci/cartridges/pearl.webp",
        "/assets/ci/cartridges/firered.webp",
        "/assets/ci/maps-square/sevii/dark/rest.webp",
        "/assets/ci/maps-square/johto-gsc/dark/rest.webp",
        "/assets/ci/cartridges/gold.webp",
        "/assets/ci/cartridges/silver.webp",
        "/assets/ci/maps-square/kanto-frlg/dark/rest.webp",
        "/assets/ci/maps-square/kanto-rby/dark/rest.webp",
        "/assets/ci/cartridges/crystal.webp",
        "/assets/ci/cartridges/leafgreen.webp",
        "/assets/ci/cartridges/red.webp",
        "/assets/ci/cartridges/blue.webp",
        "/assets/ci/cartridges/yellow.webp",
        "/assets/ci/maps-square/winds-waves/dark/rest.webp",
        "/assets/maps/gen8-sinnoh/preview-card.webp",
        "/assets/maps/gen8-hisui/preview-card.webp",
        "/assets/maps/gen8-galar/preview-card.webp",
        "/assets/maps/gen6-kalos/preview-card.webp",
        "/assets/maps/gen5-unova/preview-card.webp",
        "/assets/maps/gen7-alola/preview.webp",
        "/assets/maps/gen4-sinnoh/preview-card.webp",
        "/assets/maps/gen3-sevii/preview-card.webp",
        "/assets/maps/gen4-johto/preview-card.webp",
        "/assets/maps/gen3-hoenn/preview-card.webp",
        "/assets/maps/gen1-kanto/preview-card.webp",
        "/assets/maps/gen2-johto/preview-card.webp",
        "/assets/maps/gen3-kanto/preview-card.webp",
        "/assets/ci/maps-square/kanto-frlg/light/rest.webp",
        "/assets/ci/maps-square/unova-b2w2/light/rest.webp",
        "/assets/ci/maps-square/winds-waves/light/rest.webp",
        "/assets/maps/gen5-unova/preview-card.png",
        "/assets/maps/gen6-kalos/preview-card.png",
        "/assets/maps/gen7-alola/preview.png",
        "/assets/maps/gen8-galar/preview-card.png",
        "/assets/maps/gen3-sevii/preview-card.png",
        "/assets/maps/gen4-sinnoh/preview-card.png",
        "/assets/maps/gen8-hisui/preview-card.png",
        "/assets/maps/gen3-hoenn/preview-card.png",
        "/assets/maps/gen2-johto/preview-card.png",
        "/assets/maps/gen8-sinnoh/preview-card.png",
        "/assets/maps/gen4-johto/preview-card.png",
        "/assets/maps/gen3-kanto/preview-card.png",
        "/assets/maps/gen1-kanto/preview-card.png",
        "/assets/ci/maps-square/winds-waves/light/rest.png",
        "/assets/ci/maps-square/unova-b2w2/light/rest.png",
        "/assets/ci/maps-square/kanto-frlg/light/rest.png",
        "/sprites/pokemon/shiny/yveltal.png",
        "/assets/ci/maps/lza/lumiose/region-v1-en.webp",
        "/assets/ci/maps/sv/paldea/region-v1-en.webp",
        "/assets/ci/maps/sv/kitakami/region-v1-en.webp",
        "/assets/ci/maps/sv/blueberry/region-v1-en.webp",
        "/assets/ci/pokeballs/meadow-v2/rest.webp",
        "/assets/ci/maps/swsh/galar/region-v1-en.webp",
        "/assets/ci/maps/bdsp/sinnoh/region-v1-en.webp",
        "/search-preview/guides/catch-rate-calculator-cover-20261223-640.webp",
        "/assets/ci/maps/la/hisui/region-v1-en.webp",
        "/assets/ci/maps/xy/kalos/region-v1-en.webp",
        "/assets/ci/maps/hgss/johto/region-v1-en.webp",
        "/assets/ci/maps/b2w2/unova/region-v1-en.webp",
        "/assets/ci/maps/dpp/sinnoh/region-v1-en.webp",
        "/assets/ci/maps/rse/hoenn/region-v1-en.webp",
        "/assets/ci/maps/sm/alola/region-v1-en.webp",
        "/assets/ci/maps/frlg/kanto/region-v1-en.webp",
        "/assets/ci/maps/gsc/johto/region-v1-en.webp",
        "/assets/ci/maps/frlg/sevii/region-v1-en.webp",
        "/assets/ci/maps/rby/kanto/region-v1-en.webp",
        "/search-preview/guides/catch-rate-calculator-cover-20261223-640.png",
        "/og/games/rse/how-to-catch-feebas-cover-20261223.webp",
        "/og/games/rse/hm-locations-ruby-sapphire-emerald-cover-20261223.webp",
        "/og/guides/catch-rate-calculator-cover-20261223.webp",
        "/og/games/rse/gym-leaders-elite-four-cover-20261223.webp",
        "/assets/brand/quiz-promo-wide-1200.webp",
        "/assets/brand/winds-waves-promo-320.webp",
        "/assets/brand/winds-waves-promo-source.jpg",
        "/assets/y-Bf0hwaV1.svg",
        "/assets/x-K68P4j4r.svg",
        "/assets/pearl-I1OnfjeM.svg",
        "/assets/diamond-BVDBvZJd.svg",
        "/assets/platinum-CIemoc9e.svg",
        "/assets/maps/gen9-lumiose/preview.webp",
        "/assets/maps/gen9-paldea/preview.webp",
        "/assets/maps/gen9-lumiose/preview.png",
        "/assets/maps/gen9-kitakami/preview.webp",
        "/assets/maps/gen9-paldea/preview.png",
        "/assets/maps/gen9-blueberry/preview.webp",
        "/assets/maps/gen9-kitakami/preview.png",
        "/assets/maps/gen9-blueberry/preview.png",
        "/assets/encounter-catch-link-DLrGNiga.js",
        "/assets/celadon-prizes-DDGbN-lG.js",
        "/assets/feature-detail-content-CHZp-bL0.css",
        "/assets/mart-employee-2QmL0YN9.png",
        "/assets/pokefan-m-BTQIPteJ.png"
    ];

    private static readonly string[] Squares = ["lumiose", "kitakami", "paldea", "hisui", "blueberry", "alola", "galar", "sinnoh-bdsp", "sinnoh", "unova-b2w2", "johto-hgss", "hoenn", "kalos", "sevii", "johto-gsc", "kanto-frlg", "kanto-rby", "winds-waves"];

    private const string Lib = """
(function(){
if(window.__cap)return;
var C=window.__cap={q:[],seen:{},skipSet:{},out:[],active:0,busy:0,saved:0,failed:0,blocked:0,n:0,abort:false,started:false};
var SKIP=/\/(tiles|og|search-preview)\//;
var EXT=/\.(js|css|png|svg|webp|jpe?g|gif|woff2?|json|mp3|ogg|ico|txt|xml|webmanifest|mp4|webm)$/i;
var NAME=/[A-Za-z0-9_.\-]+-[A-Za-z0-9_\-]{4,12}\.(?:js|css|png|svg|webp|jpe?g|woff2?|json)/g;
var REF=/["'`(]((?:\/)?(?:assets|sprites|icons|images|ci|maps)\/[A-Za-z0-9_\-\/.]+\.(?:js|css|png|svg|webp|jpe?g|woff2?|json|mp3|ogg))/g;
function sleep(ms){return new Promise(function(r){setTimeout(r,ms);});}
function b64(buf){var u=new Uint8Array(buf),s='',i=0,H=0x8000;for(;i<u.length;i+=H)s+=String.fromCharCode.apply(null,u.subarray(i,i+H));return btoa(s).replace(/\+/g,'-').replace(/\//g,'_').replace(/=+$/,'');}
function add(p){if(!p||C.seen[p]||C.skipSet[p]||SKIP.test(p)||C.n>20000)return;C.seen[p]=1;C.n++;C.q.push(p);}
function scan(t){var m;NAME.lastIndex=0;while((m=NAME.exec(t)))add('/assets/'+m[0]);REF.lastIndex=0;while((m=REF.exec(t))){var x=m[1];add(x.charAt(0)=='/'?x:'/'+x);}}
async function one(p,noscan){
 var r;
 try{r=await fetch(p,{credentials:'same-origin'});}catch(e){C.failed++;return 'nf';}
 if(r.status==403||r.status==429){C.blocked++;if(C.blocked>=5)C.abort=true;return 'blk';}
 if(!r.ok){C.failed++;if(/^\/assets\/maps\/.*\.png$/.test(p))add(p.replace(/\.png$/,'.webp'));return 'nf';}
 C.blocked=0;
 var ct=(r.headers.get('content-type')||'').toLowerCase();
 var page=!EXT.test(p);
 if(!page&&ct.indexOf('text/html')>=0){C.failed++;return 'nf';}
 var buf=await r.arrayBuffer();
 if(!noscan&&(page||/\.(js|css|json|html)$/i.test(p)))scan(new TextDecoder().decode(buf));
 while(C.out.length>12&&!C.abort)await sleep(100);
 var enc=encodeURIComponent(p),CH=400000,n=Math.max(1,Math.ceil(buf.byteLength/CH));
 for(var i=0;i<n;i++)C.out.push(enc+'|'+i+'|'+n+'|'+b64(buf.slice(i*CH,(i+1)*CH)));
 C.saved++;
 return 'ok';
}
function pad(n){return ('000'+n).slice(-3);}
async function tiles(job){
 var f=job.split('|'),base=f[0],name=f[1],size=f[2];
 var dir=base+'/tiles/'+size+'/'+name+'_'+size+'_';
 var ext='.webp';
 var st=await one(dir+'000_000'+ext,true);
 if(st=='nf'){ext='.png';await sleep(100);st=await one(dir+'000_000'+ext,true);}
 if(st!='ok')return;
 for(var r=0;r<60&&!C.abort;r++){
  for(var c=0;c<60&&!C.abort;c++){
   if(r==0&&c==0)continue;
   await sleep(100);
   var s2=await one(dir+pad(r)+'_'+pad(c)+ext,true);
   if(s2!='ok'){if(c==0)return;break;}
  }
 }
}
async function worker(){
 C.active++;
 try{while(!C.abort){var p=C.q.shift();if(!p){if(C.busy==0)break;await sleep(200);continue;}C.busy++;try{if(p.indexOf('T:')==0)await tiles(p.slice(2));else await one(p);}finally{C.busy--;}await sleep(150);}}
 finally{C.active--;}
}
C.go=function(){C.started=true;if(C.active==0){worker();worker();}};
C.skip=function(l){l.forEach(function(p){C.skipSet[p]=1;});};
C.start=function(l){l.forEach(add);C.go();};
C.grab=function(){add(location.pathname);performance.getEntriesByType('resource').forEach(function(e){try{var u=new URL(e.name);if(u.origin==location.origin)add(u.pathname);}catch(x){}});C.go();};
C.stop=function(){C.abort=true;};
C.pop=function(){var s=C.saved+'|'+C.failed+'|'+C.blocked+'|'+C.q.length+'|'+((C.active==0&&C.started)?1:0)+'#';var size=0,r=[];while(C.out.length&&size<1200000){var x=C.out.shift();size+=x.length;r.push(x);}return s+r.join(';');};
})();
""";

    private readonly WebView _web = new() { BackgroundColor = Color.FromArgb("#101820") };
    private readonly Label _status = new() { TextColor = Colors.White, FontSize = 14, Margin = new Thickness(12, 8) };
    private readonly Button _go = new() { Text = "Lancer la collecte", BackgroundColor = Color.FromArgb("#7C3AED"), TextColor = Colors.White, Margin = new Thickness(12, 0) };
    private readonly Button _stop = new() { Text = "Arrêter", BackgroundColor = Color.FromArgb("#B91C1C"), TextColor = Colors.White, Margin = new Thickness(12, 0), IsVisible = false };
    private readonly string _stage = Path.Combine(FileSystem.AppDataDirectory, "site-capture");
    private readonly HashSet<string> _known = [];
    private readonly Dictionary<string, List<byte[]>> _parts = [];
    private TaskCompletionSource<bool>? _nav;
    private bool _stopRequested;
    private bool _running;
    private int _written;
    private long _bytes;
    private int _failed;
    private int _blocked;

    public OfflineCapturePage()
    {
        NavigationPage.SetHasNavigationBar(this, false);
        BackgroundColor = Color.FromArgb("#101820");
        _status.Text = "Une seule passe, douce (2 demandes à la fois, avec des pauses). Garde l'écran allumé et la connexion active. Cartes : pokemaps.net, avec l'accord de son propriétaire.";
        _web.Navigated += (_, e) => _nav?.TrySetResult(e.Result == WebNavigationResult.Success);
        _go.Clicked += async (_, _) => await RunAsync();
        _stop.Clicked += (_, _) => _stopRequested = true;
        var back = new Button { Text = "‹ Retour", BackgroundColor = Colors.Transparent, TextColor = Colors.White, HeightRequest = 40, HorizontalOptions = LayoutOptions.Start };
        back.Clicked += async (_, _) => { if (!_running) await Navigation.PopAsync(); };
        var root = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        root.Add(back, 0, 0);
        root.Add(_status, 0, 1);
        root.Add(_go, 0, 2);
        root.Add(_stop, 0, 3);
        root.Add(_web, 0, 4);
        Content = root;
    }

    protected override bool OnBackButtonPressed() => _running;

    private void Say(string text) => MainThread.BeginInvokeOnMainThread(() => _status.Text = text);

    private async Task<bool> LoadAsync(string url)
    {
        _nav = new TaskCompletionSource<bool>();
        _web.Source = url;
        var done = await Task.WhenAny(_nav.Task, Task.Delay(45000));
        return done == _nav.Task && _nav.Task.Result;
    }

    private async Task<string> EvalAsync(string js)
    {
        try
        {
            var r = await _web.EvaluateJavaScriptAsync(js);
            if (string.IsNullOrEmpty(r) || r == "null") return "";
            if (r.Length >= 2 && r[0] == '"' && r[^1] == '"') r = r[1..^1];
            return r;
        }
        catch (Exception) { return ""; }
    }

    private async Task RunAsync()
    {
        _running = true; _stopRequested = false; _go.IsVisible = false; _stop.IsVisible = true;
        try
        {
            Directory.CreateDirectory(_stage);
            Say("Ouverture du site…");
            if (!await LoadAsync("https://pokemaps.net/fr/maps")) { Say("Le site ne s'ouvre pas (connexion ?). Rien n'a été changé."); return; }
            await Task.Delay(4000);

            var seeds = new List<string>(Seeds);
            foreach (var sq in Squares)
                foreach (var th in new[] { "dark", "light" })
                    foreach (var st in new[] { "rest", "hover", "pressed" }) seeds.Add($"/assets/ci/maps-square/{sq}/{th}/{st}.webp");
            foreach (var r in Routes) { seeds.Add("/fr/maps/" + r); seeds.Add("/maps/" + r); }

            await EvalAsync(Lib);
            await EvalAsync("window.__cap.start(" + JsonSerializer.Serialize(seeds) + ");");
            await PumpUntilDoneAsync("Collecte du site", 600);

            for (var i = 0; i < Routes.Length && !_stopRequested && _blocked < 5; i++)
            {
                Say($"Carte {i + 1}/{Routes.Length} : {Routes[i]}");
                if (!await LoadAsync("https://pokemaps.net/fr/maps/" + Routes[i])) continue;
                await Task.Delay(7000);
                await EvalAsync(Lib);
                await EvalAsync("window.__cap.skip(" + JsonSerializer.Serialize(_known) + ");window.__cap.grab();");
                await PumpUntilDoneAsync($"Carte {i + 1}/{Routes.Length}", 120);
                await Task.Delay(1500);
            }

            if (!_stopRequested && _blocked < 5)
            {
                var todo = ExtraImages();
                todo.AddRange(InteriorTileJobs());
                if (todo.Count > 0 && await LoadAsync("https://pokemaps.net/fr/maps"))
                {
                    await Task.Delay(3000);
                    await EvalAsync(Lib);
                    await EvalAsync("window.__cap.start(" + JsonSerializer.Serialize(todo) + ");");
                    await PumpUntilDoneAsync($"Intérieurs et images ({todo.Count} lots)", 5400);
                }
            }

            var moved = Merge();
            var why = _blocked >= 5 ? " Le site a refusé plusieurs demandes : j'ai arrêté pour ne pas l'embêter." : _stopRequested ? " Arrêté par toi." : "";
            Say($"Terminé : {moved} fichiers ajoutés à la copie ({_bytes / 1048576} Mo reçus, {_failed} introuvables).{why}\n\nRetourne, mets l'interrupteur « hors ligne strict », coupe la connexion et teste les cartes. Puis envoie-moi le Journal.");
        }
        catch (Exception ex) { Say("Interrompu : " + ex.Message + "\nCe qui était déjà reçu est gardé."); try { Merge(); } catch (Exception) { /* nothing more to do */ } }
        finally { _running = false; _stop.IsVisible = false; _go.Text = "Relancer la collecte"; _go.IsVisible = true; }
    }

    // Every interior listed in the copy's own tables: probe jobs for its map tiles (medium and large), unless the first tile is already stored.
    private static List<string> InteriorTileJobs()
    {
        var jobs = new List<string>();
        var dir = Path.Combine(OfflineSite.Root, "assets");
        if (!Directory.Exists(dir)) return jobs;
        var seen = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.interiorConnections-*.json"))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
                var root = doc.RootElement;
                if (!root.TryGetProperty("mapScopeSlug", out var sc) || sc.GetString() is not { Length: > 0 } scope) continue;
                if (!root.TryGetProperty("assets", out var arr) || arr.ValueKind != JsonValueKind.Array) continue;
                foreach (var it in arr.EnumerateArray())
                {
                    if (!it.TryGetProperty("slug", out var sl) || sl.GetString() is not { Length: > 0 } slug) continue;
                    var name = slug.Replace('/', '_').Replace('-', '_');
                    var baseUrl = $"/assets/maps/{scope}/interiors/{slug}";
                    foreach (var size in new[] { "medium", "large" })
                    {
                        var first = $"{baseUrl}/tiles/{size}/{name}_{size}_000_000";
                        var local = OfflineSite.PathUnder(OfflineSite.Root, first + ".webp");
                        if (File.Exists(local) || File.Exists(Path.ChangeExtension(local, ".png"))) continue;
                        var job = $"T:{baseUrl}|{name}|{size}";
                        if (seen.Add(job)) jobs.Add(job);
                    }
                }
            }
            catch (Exception) { /* an unreadable table is skipped */ }
        }
        return jobs;
    }

    // Small fixed lists the journal showed missing: game boxes, ball icons, shiny sprites of every Pokémon whose normal sprite is stored.
    private static List<string> ExtraImages()
    {
        var list = new List<string>();
        string[] games = ["red", "blue", "yellow", "gold", "silver", "crystal", "ruby", "sapphire", "emerald", "firered", "leafgreen", "diamond", "pearl", "platinum", "heartgold", "soulsilver", "black", "white", "black-2", "white-2", "x", "y", "sun", "moon", "ultra-sun", "ultra-moon", "sword", "shield", "brilliant-diamond", "shining-pearl", "legends-arceus", "scarlet", "violet", "legends-za", "lets-go-pikachu", "lets-go-eevee"];
        foreach (var g in games) list.Add($"/assets/cartridges/{g}.webp");
        string[] balls = ["poke", "great", "ultra", "master", "safari", "luxury", "nest", "net", "dive", "timer", "repeat", "quick", "dusk", "heal", "premier", "level", "lure", "moon", "friend", "love", "heavy", "fast", "sport", "park", "dream", "beast", "cherish"];
        foreach (var b in balls) { list.Add($"/sprites/items/ball/{b}.png"); list.Add($"/assets/article-design/ball-page-icons/{b}-64.webp"); }
        list.Add("/sprites/items/medicine/super-potion.png");
        var reg = Path.Combine(OfflineSite.Root, "sprites", "pokemon", "regular");
        if (Directory.Exists(reg))
            foreach (var f in Directory.EnumerateFiles(reg, "*.png"))
            {
                var n = Path.GetFileName(f);
                if (!File.Exists(Path.Combine(OfflineSite.Root, "sprites", "pokemon", "shiny", n))) list.Add("/sprites/pokemon/shiny/" + n);
            }
        return list;
    }

    private async Task PumpUntilDoneAsync(string label, int timeoutSeconds)
    {
        var until = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < until)
        {
            var r = await EvalAsync("window.__cap?window.__cap.pop():''");
            if (r.Length == 0) return; // the page was replaced
            var hash = r.IndexOf('#');
            if (hash < 0) return;
            var st = r[..hash].Split('|');
            var empty = hash == r.Length - 1;
            if (!empty) Absorb(r[(hash + 1)..]);
            if (st.Length >= 5)
            {
                if (int.TryParse(st[1], out var fl)) _failed = fl;
                int.TryParse(st[2], out var bl);
                if (bl > _blocked) _blocked = bl;
                Say($"{label} : {_written} fichiers reçus, {st[3]} en attente…");
                if (st[4] == "1" && empty) return;
                if (_blocked >= 5) { await EvalAsync("window.__cap.stop();"); return; }
            }
            if (_stopRequested) { await EvalAsync("window.__cap.stop();"); return; }
            if (empty) await Task.Delay(300);
        }
        await EvalAsync("window.__cap&&window.__cap.stop();");
    }

    private void Absorb(string data)
    {
        foreach (var rec in data.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = rec.Split('|');
            if (f.Length != 4 || !int.TryParse(f[1], out var i) || !int.TryParse(f[2], out var n)) continue;
            var path = Uri.UnescapeDataString(f[0]);
            if (!_parts.TryGetValue(path, out var list)) _parts[path] = list = [];
            list.Add(FromB64Url(f[3]));
            if (i < n - 1) continue;
            _parts.Remove(path);
            var file = OfflineSite.PathUnder(_stage, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using (var fs = File.Create(file)) foreach (var part in list) { fs.Write(part); _bytes += part.Length; }
            _known.Add(path);
            _written++;
        }
    }

    private static byte[] FromB64Url(string s)
    {
        var t = s.Replace('-', '+').Replace('_', '/');
        t = t.PadRight(t.Length + (4 - t.Length % 4) % 4, '=');
        return Convert.FromBase64String(t);
    }

    private int Merge()
    {
        var n = 0;
        if (!Directory.Exists(_stage)) return 0;
        foreach (var file in Directory.EnumerateFiles(_stage, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(OfflineSite.Root, Path.GetRelativePath(_stage, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Move(file, dest, true);
            n++;
        }
        try { Directory.Delete(_stage, true); } catch (Exception) { /* leftovers are harmless */ }
        return n;
    }
}
