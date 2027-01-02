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

    private static readonly string[] ItemSprites =
    [
        "/sprites/items/medicine/awakening.png",
        "/sprites/items/medicine/antidote.png",
        "/sprites/items/medicine/carbos.png",
        "/sprites/items/medicine/burn-heal.png",
        "/sprites/items/medicine/elixir.png",
        "/sprites/items/battle-item/dire-hit.png",
        "/sprites/items/medicine/calcium.png",
        "/sprites/items/medicine/ether.png",
        "/sprites/items/exp-candy/xs.png",
        "/sprites/items/medicine/full-heal.png",
        "/sprites/items/medicine/hp-up.png",
        "/sprites/items/medicine/max-revive.png",
        "/sprites/items/medicine/paralyze-heal.png",
        "/sprites/items/medicine/potion.png",
        "/sprites/items/medicine/rare-candy.png",
        "/sprites/items/medicine/revive.png",
        "/sprites/items/medicine/zinc.png",
        "/sprites/items/other-item/bottle-cap.png",
        "/sprites/items/valuable-item/nugget.png",
        "/sprites/items/other-item/poke-doll.png",
        "/sprites/items/other-item/soothe-bell.png",
        "/sprites/items/mint/attack.png",
        "/sprites/items/mint/defense.png",
        "/sprites/items/mint/special-defense.png",
        "/sprites/items/evo-item/cracked-pot.png",
        "/sprites/items/valuable-item/comet-shard.png",
        "/sprites/items/exp-candy/m.png",
        "/sprites/items/exp-candy/l.png",
        "/sprites/items/medicine/fresh-water.png",
        "/sprites/items/evo-item/fire-stone.png",
        "/sprites/items/battle-item/guard-spec.png",
        "/sprites/items/mint/speed.png",
        "/sprites/items/medicine/hyper-potion.png",
        "/sprites/items/medicine/ice-heal.png",
        "/sprites/items/medicine/full-restore.png",
        "/sprites/items/valuable-item/big-nugget.png",
        "/sprites/items/valuable-item/big-pearl.png",
        "/sprites/items/medicine/protein.png",
        "/sprites/items/valuable-item/pearl.png",
        "/assets/scarlet-violet-BCjxipcn.json",
    ];

    private const string Lib = """
(function(){
if(window.__cap)return;
var C=window.__cap={q:[],seen:{},skipSet:{},out:[],active:0,busy:0,saved:0,failed:0,blocked:0,n:0,abort:false,started:false};
var SKIP=/\/(tiles|og|search-preview)\//;
var EXT=/\.(gz|jsonl|js|mjs|glb|gltf|bin|wasm|ktx2|hdr|css|png|svg|webp|jpe?g|gif|woff2?|json|mp3|ogg|ico|txt|xml|webmanifest|mp4|webm)$/i;
var NAME=/[A-Za-z0-9_.\-]+-[A-Za-z0-9_\-]{8}\.(?:js|css|png|svg|webp|jpe?g|woff2?|json)/g;
var REF=/["'`(]((?:\/)?(?:assets|sprites|icons|images|ci|maps)\/[A-Za-z0-9_\-\/.]+\.(?:js|css|png|svg|webp|jpe?g|woff2?|json|mp3|ogg))/g;
function sleep(ms){return new Promise(function(r){setTimeout(r,ms);});}
function b64(buf){var u=new Uint8Array(buf),s='',i=0,H=0x8000;for(;i<u.length;i+=H)s+=String.fromCharCode.apply(null,u.subarray(i,i+H));return btoa(s).replace(/\+/g,'-').replace(/\//g,'_').replace(/=+$/,'');}
function add(p){if(!p||C.seen[p]||C.skipSet[p]||(p.charAt(1)!=':'&&SKIP.test(p))||C.n>20000)return;C.seen[p]=1;C.n++;C.q.push(p);}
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
 if(!noscan&&!C.noscan&&(page||/\.(js|mjs|css|json|html)$/i.test(p)))scan(new TextDecoder().decode(buf));
 while(C.out.length>12&&!C.abort)await sleep(100);
 var enc=encodeURIComponent(p),CH=400000,n=Math.max(1,Math.ceil(buf.byteLength/CH));
 for(var i=0;i<n;i++)C.out.push(enc+'|'+i+'|'+n+'|'+b64(buf.slice(i*CH,(i+1)*CH)));
 C.saved++;
 return 'ok';
}
function pad(n){return ('000'+n).slice(-3);}
async function gridScan(dir){
 var ext=null,got={},maxC=-1,r0=0;
 async function cell(r,c){
  var b=dir+pad(r)+'_'+pad(c),ex=ext?[ext]:['.webp','.png'];
  for(var i=0;i<ex.length;i++){
   var p=b+ex[i];
   if(C.skipSet[p]){ext=ex[i];return true;}
   await sleep(100);
   var s=await one(p,true);
   if(s=='ok'){ext=ex[i];return true;}
   if(s=='blk')return false;
  }
  return false;
 }
 var found=false;
 for(var r=0;r<20&&!found&&!C.abort;r+=2)for(var c=0;c<20&&!found&&!C.abort;c+=2)if(await cell(r,c)){found=true;got[r+'_'+c]=1;r0=r;maxC=c;}
 if(!found)return;
 var empty=0;
 for(var r=0;r<80&&!C.abort;r++){
  var rowHit=false,miss=0;
  for(var c=0;c<80&&!C.abort;c++){
   var ok=got[r+'_'+c]||await cell(r,c);
   if(ok){rowHit=true;miss=0;if(c>maxC)maxC=c;}
   else{miss++;if(miss>=6||(c>maxC+5))break;}
  }
  if(rowHit)empty=0;else{empty++;if(empty>=5&&r>r0)break;}
 }
}
async function tiles(job){
 var f=job.split('|'),dir;
 if(f[0].indexOf('G:')==0){await gridScan(f[0].slice(2)+'/'+f[1]);return;}
 dir=f[0]+'/tiles/'+f[2]+'/'+f[1]+'_'+f[2]+'_';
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
 try{while(!C.abort){var p=C.q.shift();if(!p){if(C.busy==0)break;await sleep(200);continue;}C.busy++;try{if(p.indexOf('F:')==0){var fp=p.slice(2);if(!C.skipSet[fp])await one(fp,true);}else if(p.indexOf('T:')==0||p.indexOf('G:')==0)await tiles(p.indexOf('G:')==0?p:p.slice(2));else await one(p);}finally{C.busy--;}await sleep(150);}}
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
    private readonly Button _go = new() { Text = "Compléter le site (rapide)", BackgroundColor = Color.FromArgb("#7C3AED"), TextColor = Colors.White, Margin = new Thickness(12, 0) };
    private readonly Button _go2 = new() { Text = "Intérieurs des bâtiments (long, à faire après)", BackgroundColor = Color.FromArgb("#475569"), TextColor = Colors.White, Margin = new Thickness(12, 0) };
    private readonly Button _stop = new() { Text = "Arrêter", BackgroundColor = Color.FromArgb("#B91C1C"), TextColor = Colors.White, Margin = new Thickness(12, 0), IsVisible = false };
    private readonly string _stage = Path.Combine(FileSystem.AppDataDirectory, "site-capture");
    private readonly HashSet<string> _known = [];
    private readonly Dictionary<string, List<byte[]>> _parts = [];
    private TaskCompletionSource<bool>? _nav;
    private bool _stopRequested;
    private bool _running;
    private int _written;
    private long _bytes;
    private int _blocked;

    public OfflineCapturePage()
    {
        NavigationPage.SetHasNavigationBar(this, false);
        BackgroundColor = Color.FromArgb("#101820");
        _status.Text = "Une seule passe, douce (2 demandes à la fois, avec des pauses). Garde l'écran allumé et la connexion active. Cartes : pokemaps.net, avec l'accord de son propriétaire.";
        _web.Navigated += (_, e) => _nav?.TrySetResult(e.Result == WebNavigationResult.Success);
        _go.Clicked += async (_, _) => await RunAsync(false);
        _go2.Clicked += async (_, _) => await RunAsync(true);
        _stop.Clicked += (_, _) => _stopRequested = true;
        var back = new Button { Text = "‹ Retour", BackgroundColor = Colors.Transparent, TextColor = Colors.White, HeightRequest = 40, HorizontalOptions = LayoutOptions.Start };
        back.Clicked += async (_, _) => { if (!_running) await Navigation.PopAsync(); };
        var root = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        root.Add(back, 0, 0);
        root.Add(_status, 0, 1);
        root.Add(_go, 0, 2);
        root.Add(_go2, 0, 3);
        root.Add(_stop, 0, 4);
        root.Add(_web, 0, 5);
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

    private static readonly System.Text.RegularExpressions.Regex NameRx = new(@"[A-Za-z0-9_.\-]+-[A-Za-z0-9_\-]{8}\.(?:js|css|png|svg|webp|jpe?g|woff2?|json)", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex RefRx = new(@"[""'`(]((?:/)?(?:assets|sprites|icons|images|ci|maps|area-zero-renderer)/[A-Za-z0-9_\-/.]+\.(?:js|mjs|css|png|svg|webp|jpe?g|gif|glb|gltf|bin|wasm|ktx2|hdr|gz|woff2?|json|mp3|ogg))", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex RelRx = new(@"[""'`]((?:\.{1,2}/|/)?[A-Za-z0-9_\-/.]+\.(?:js|mjs|json|glb|gltf|bin|wasm|ktx2|hdr|gz|jsonl|png|jpe?g|webp|gif|svg))[""'`]", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex TileRx = new(@"^(/assets/maps/.+)/tiles/(small|medium|large)/(.+)_(?:small|medium|large)_\d{3}_\d{3}\.(?:webp|png)$", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex AnyFileRx = new(@"""((?:\.{1,2}/)?[A-Za-z0-9_\-/.]+\.[A-Za-z0-9]{2,5})""", System.Text.RegularExpressions.RegexOptions.Compiled);
    private static readonly System.Text.RegularExpressions.Regex GridRx = new(@"^(/assets/maps/.+/tiles/[A-Za-z\-]+)/((?:[A-Za-z0-9_\-]*_)?)\d{3}_\d{3}\.(?:webp|png)$", System.Text.RegularExpressions.RegexOptions.Compiled);
    private readonly HashSet<string> _dead = [];

    // Walks the copy from the site's entry pages through every script/style they name, and lists what is named but not stored (so nothing is guessed).
    private List<string> MissingCode(out int reached)
    {
        reached = 0;
        var missing = new List<string>();
        var seen = new HashSet<string>();
        var queue = new Queue<string>();
        void Add(string path)
        {
            if (path.Contains("/tiles/") || path.StartsWith("/og/") || path.StartsWith("/search-preview/") || path.Contains("/og/")) return;
            if (seen.Add(path)) queue.Enqueue(path);
        }
        foreach (var e in new[] { "/", "/fr", "/fr/maps", "/maps" }.Concat(Routes.Select(r => "/fr/maps/" + r))) Add(e);
        while (queue.Count > 0)
        {
            var path = queue.Dequeue();
            var file = OfflineSite.PathUnder(OfflineSite.Root, path);
            if (!File.Exists(file) && !File.Exists(Path.ChangeExtension(file, ".webp")) && !File.Exists(Path.ChangeExtension(file, ".png")))
            {
                if (!_dead.Contains(path)) missing.Add(path);
                continue;
            }
            reached++;
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".gz" && path.StartsWith("/area-zero-renderer/") && !path.EndsWith(".bin.gz"))
            {
                try
                {
                    using var gz = new System.IO.Compression.GZipStream(File.OpenRead(file), System.IO.Compression.CompressionMode.Decompress);
                    using var rd = new StreamReader(gz);
                    var body = rd.ReadToEnd();
                    var gdir = path[..(path.LastIndexOf('/') + 1)];
                    foreach (System.Text.RegularExpressions.Match m in AnyFileRx.Matches(body.Length > 30_000_000 ? body[..30_000_000] : body))
                        try { Add(new Uri(new Uri("https://x" + gdir), m.Groups[1].Value).AbsolutePath); } catch (UriFormatException) { /* not a path */ }
                }
                catch (Exception) { /* not a gzip text file */ }
                continue;
            }
            if (ext is not ("" or ".html" or ".js" or ".mjs" or ".css") && !(ext == ".json" && path.StartsWith("/area-zero-renderer/"))) continue;
            string text;
            try { text = File.ReadAllText(file); } catch (Exception) { continue; }
            foreach (System.Text.RegularExpressions.Match m in NameRx.Matches(text)) Add("/assets/" + m.Value);
            if (path.StartsWith("/area-zero-renderer/"))
            {
                var dir = path[..(path.LastIndexOf('/') + 1)];
                foreach (System.Text.RegularExpressions.Match m in (ext == ".json" ? AnyFileRx : RelRx).Matches(text))
                {
                    var rel = m.Groups[1].Value;
                    try { Add(new Uri(new Uri("https://x" + dir), rel).AbsolutePath); } catch (UriFormatException) { /* not a path */ }
                }
            }
            foreach (System.Text.RegularExpressions.Match m in RefRx.Matches(text)) Add(m.Groups[1].Value.StartsWith('/') ? m.Groups[1].Value : "/" + m.Groups[1].Value);
        }
        return missing;
    }

    private async Task<bool> FreshPageAsync()
    {
        if (!await LoadAsync("https://pokemaps.net/fr/maps")) return false;
        await Task.Delay(3000);
        await EvalAsync(Lib);
        await EvalAsync("window.__cap.noscan=true;");
        return true;
    }

    // Repeats: list what the copy names but lacks, fetch exactly that, until nothing is left (or only what the site itself does not have).
    private async Task CompleteCodeAsync(string label)
    {
        for (var round = 1; round <= 12 && !_stopRequested && _blocked < 5; round++)
        {
            Merge();
            var missing = MissingCode(out var reached);
            if (missing.Count == 0) { Say($"{label} : tout est là ({reached} fichiers reliés)."); return; }
            if (missing.Count > 2500) missing = missing.GetRange(0, 2500);
            Say($"{label} : tour {round}, {missing.Count} fichiers à chercher…");
            await EvalAsync("window.__cap.start(" + JsonSerializer.Serialize(missing) + ");");
            await PumpUntilDoneAsync($"{label} (tour {round}, {missing.Count} fichiers)", 420);
            Merge();
            foreach (var m in missing)
            {
                var f = OfflineSite.PathUnder(OfflineSite.Root, m);
                if (!File.Exists(f) && !File.Exists(Path.ChangeExtension(f, ".webp"))) _dead.Add(m);
            }
        }
    }

    private async Task RunAsync(bool interiors)
    {
        _running = true; _stopRequested = false; _go.IsVisible = false; _go2.IsVisible = false; _stop.IsVisible = true;
        _blocked = 0;
        try
        {
            Directory.CreateDirectory(_stage);
            Say("Ouverture du site…");
            if (!await FreshPageAsync()) { Say("Le site ne s'ouvre pas (connexion ?). Rien n'a été changé."); return; }

            if (!interiors)
            {
                var seeds = new List<string> { "/", "/fr", "/fr/maps", "/maps" };
                foreach (var r in Routes) { seeds.Add("/fr/maps/" + r); seeds.Add("/maps/" + r); }
                seeds.AddRange(ExtraImages());
                foreach (var miss in OfflineSite.ReadMissing())
                {
                    if (File.Exists(OfflineSite.PathUnder(OfflineSite.Root, miss))) continue;
                    var tm = TileRx.Match(miss);
                    var gm = GridRx.Match(miss);
                    if (tm.Success) foreach (var sz in new[] { "small", "medium", "large" }) seeds.Add($"T:{tm.Groups[1].Value}|{tm.Groups[3].Value}|{sz}");
                    else if (gm.Success) { seeds.Add("F:" + miss); seeds.Add($"G:{gm.Groups[1].Value}|{gm.Groups[2].Value}"); }
                    else seeds.Add(miss);
                }
                seeds.AddRange(ItemSprites.Where(x => !File.Exists(OfflineSite.PathUnder(OfflineSite.Root, x))));
                seeds.Add("/fr/maps/sv/paldea/area-zero");
                var mapsDir = Path.Combine(OfflineSite.Root, "assets", "maps");
                var have = new List<string>();
                if (Directory.Exists(mapsDir))
                    foreach (var sd in Directory.EnumerateDirectories(mapsDir))
                    {
                        var scope = Path.GetFileName(sd);
                        foreach (var ov in new[] { "overview", "overview-dense", "small", "medium", "large" })
                        {
                            var dirOnDisk = Path.Combine(sd, "tiles", ov);
                            if (Directory.Exists(dirOnDisk))
                                foreach (var f in Directory.EnumerateFiles(dirOnDisk))
                                    have.Add($"/assets/maps/{scope}/tiles/{ov}/{Path.GetFileName(f)}");
                            var first = $"/assets/maps/{scope}/tiles/{ov}/000_000.webp";
                            if (!File.Exists(OfflineSite.PathUnder(OfflineSite.Root, first)) && !File.Exists(OfflineSite.PathUnder(OfflineSite.Root, first[..^5] + ".png")))
                                seeds.Add($"G:/assets/maps/{scope}/tiles/{ov}|");
                        }
                    }
                for (var hi = 0; hi < have.Count; hi += 1500) await EvalAsync("window.__cap.skip(" + JsonSerializer.Serialize(have.Skip(hi).Take(1500)) + ");");
                await EvalAsync("window.__cap.start(" + JsonSerializer.Serialize(seeds.Distinct().ToList()) + ");");
                await PumpUntilDoneAsync("Pages de base", 3600);
                await CompleteCodeAsync("Code du site");

                for (var i = 0; i < Routes.Length && !_stopRequested && _blocked < 5; i++)
                {
                    Say($"Carte {i + 1}/{Routes.Length} : {Routes[i]}");
                    if (!await LoadAsync("https://pokemaps.net/fr/maps/" + Routes[i])) continue;
                    await Task.Delay(7000);
                    await EvalAsync(Lib);
                    await EvalAsync("window.__cap.noscan=true;window.__cap.skip(" + JsonSerializer.Serialize(_known) + ");window.__cap.grab();");
                    await PumpUntilDoneAsync($"Carte {i + 1}/{Routes.Length}", 90);
                    await Task.Delay(1500);
                }
                if (!_stopRequested && _blocked < 5)
                {
                    Say("Zone Zéro (vue 3D)…");
                    if (await LoadAsync("https://pokemaps.net/fr/maps/sv/paldea/area-zero"))
                    {
                        await Task.Delay(20000);
                        await EvalAsync(Lib);
                        await EvalAsync("window.__cap.noscan=true;window.__cap.grab();");
                        await PumpUntilDoneAsync("Zone Zéro", 240);
                        await Task.Delay(15000);
                        await EvalAsync("window.__cap.abort=false;window.__cap.grab();");
                        await PumpUntilDoneAsync("Zone Zéro (suite)", 240);
                    }
                }
                if (!_stopRequested && _blocked < 5 && await FreshPageAsync()) await CompleteCodeAsync("Vérification finale");
            }
            else
            {
                var jobs = InteriorTileJobs();
                if (jobs.Count == 0) Say("Les tuiles des intérieurs sont déjà toutes là.");
                else
                {
                    await EvalAsync("window.__cap.start(" + JsonSerializer.Serialize(jobs) + ");");
                    await PumpUntilDoneAsync($"Intérieurs ({jobs.Count} plans)", 7200);
                }
            }

            var moved = Merge();
            foreach (var d in _dead.Take(60)) OfflineLog.Add("INTROUVABLE", d);
            var why = _blocked >= 5 ? " Le site a refusé plusieurs demandes : j'ai arrêté pour ne pas l'embêter." : _stopRequested ? " Arrêté par toi." : "";
            var left = interiors ? "" : $" {MissingCode(out _).Count} fichiers nommés mais absents.";
            Say($"Terminé : {moved} fichiers ajoutés à la copie ({_bytes / 1048576} Mo reçus).{left}{why}\n\nRetourne, coupe la connexion et teste. Puis envoie-moi le Journal.");
        }
        catch (Exception ex) { Say("Interrompu : " + ex.Message + "\nCe qui était déjà reçu est gardé."); try { Merge(); } catch (Exception) { /* nothing more to do */ } }
        finally { _running = false; _stop.IsVisible = false; _go.IsVisible = true; _go2.IsVisible = true; }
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
                    var prev = baseUrl + "/preview.webp";
                    if (!File.Exists(OfflineSite.PathUnder(OfflineSite.Root, prev)) && seen.Add(prev)) jobs.Add(prev);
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
        return list.Where(x => !File.Exists(OfflineSite.PathUnder(OfflineSite.Root, x))).ToList();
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
