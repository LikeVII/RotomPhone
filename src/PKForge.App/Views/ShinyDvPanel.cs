using Microsoft.Maui.Controls.Shapes;
using PKForge.App.Services;
using PKHeX.Core;

namespace PKForge.App.Views;

/// <summary>
/// First-generation DV calculator, shown on the hunt card itself so the counter stays visible below it.
/// Nothing is shiny in Red, Blue or Yellow, but a Pokémon whose DVs are Defense, Speed and Special 10 and an Attack of
/// 2, 3, 6, 7, 10, 11, 14 or 15 turns shiny once it is traded to generation 2. The DVs are found back from the stats the game
/// shows, which only works for a Pokémon with no stat experience: it is levelled with Rare Candies, never by battling.
/// Like the Blue Moon Falls tool, one level rarely gives a single answer, so every new level narrows the possible spreads
/// and the panel says which level to check next.
/// </summary>
public sealed class ShinyDvPanel : Border
{
    private readonly ShinyHuntPage _page;
    private readonly Hunt _hunt;
    private readonly Entry _level = NewEntry("Niv.");
    private readonly Entry[] _stats = [NewEntry("PV"), NewEntry("Atq"), NewEntry("Déf"), NewEntry("Vit"), NewEntry("Spé")];
    private readonly Label _summary = ShinyUi.Txt("", 15, Colors.White);
    private readonly Label _verdict = ShinyUi.Txt("", 17, Colors.White, bold: true);
    private readonly Label _next = ShinyUi.Txt("", 14, Color.FromArgb("#c7cdf0"));
    private List<(int A, int D, int S, int C)>? _candidates;
    private int _species;

    private static Entry NewEntry(string placeholder) => new()
    {
        Placeholder = placeholder,
        Keyboard = Keyboard.Numeric,
        FontFamily = ShinyUi.FontName,
        FontSize = 15,
        TextColor = Colors.White,
        PlaceholderColor = Color.FromArgb("#9aa3d0"),
        BackgroundColor = Color.FromArgb("#40ffffff"),
        HorizontalTextAlignment = TextAlignment.Center,
        MaxLength = 3,
    };

    public ShinyDvPanel(ShinyHuntPage page, Hunt hunt, Action close, Action showOdds)
    {
        _page = page;
        _hunt = hunt;
        IsVisible = false;
        StrokeThickness = 0;
        StrokeShape = new RoundRectangle { CornerRadius = 36 };
        Background = new LinearGradientBrush(
            new GradientStopCollection { new GradientStop(Color.FromArgb("#3a2d63"), 0f), new GradientStop(Color.FromArgb("#27526f"), 1f) },
            new Point(0, 0), new Point(1, 1));

        var tabs = new HorizontalStackLayout { Spacing = 18 };
        var odds = ShinyUi.Txt("CHANCES", 17, Color.FromArgb("#c7cdf0"), bold: true);
        var tapOdds = new TapGestureRecognizer();
        tapOdds.Tapped += (_, _) => showOdds();
        odds.GestureRecognizers.Add(tapOdds);
        tabs.Add(odds);
        tabs.Add(ShinyUi.Txt("CALCULATEUR DE DV", 17, Colors.White, bold: true));
        var closeButton = new Button { Text = "✕", FontSize = 18, TextColor = Colors.White, BackgroundColor = Colors.Transparent, WidthRequest = 44, HeightRequest = 36, Padding = 0 };
        closeButton.Clicked += (_, _) => close();
        var header = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        header.Add(tabs);
        Grid.SetColumn(closeButton, 1);
        header.Add(closeButton);

        var entries = new Grid { ColumnSpacing = 5 };
        Entry[] all = [_level, .. _stats];
        for (var i = 0; i < all.Length; i++)
        {
            entries.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Grid.SetColumn(all[i], i);
            entries.Add(all[i]);
        }

        var validate = Button("Valider", "#ff5a76");
        validate.Clicked += (_, _) => Validate();
        var reset = Button("Recommencer", "#40ffffff");
        reset.Clicked += (_, _) => Reset();
        var buttons = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        buttons.Add(validate);
        Grid.SetColumn(reset, 1);
        buttons.Add(reset);

        var help = ShinyUi.Txt("Niveau et statistiques affichés dans le jeu. Monte avec des Super Bonbons, jamais en combattant : les combats ajoutent de l'expérience de stats et faussent le calcul.", 12, Color.FromArgb("#c7cdf0"));
        help.LineBreakMode = LineBreakMode.WordWrap;
        _summary.LineBreakMode = LineBreakMode.WordWrap;
        _verdict.LineBreakMode = LineBreakMode.WordWrap;
        _next.LineBreakMode = LineBreakMode.WordWrap;

        var stack = new VerticalStackLayout { Spacing = 7, Padding = new Thickness(20, 14), Children = { header, help, entries, buttons, _summary, _verdict, _next } };
        Content = new ScrollView { SafeAreaEdges = SafeAreaEdges.None, Content = stack };
    }

    private static Button Button(string text, string color) => new()
    {
        Text = text,
        FontFamily = ShinyUi.FontName,
        FontSize = 15,
        TextColor = Colors.White,
        BackgroundColor = Color.FromArgb(color),
        CornerRadius = 18,
        HeightRequest = 36,
        Padding = 0,
    };

    private static int Stat(int baseStat, int dv, int level, bool hp) => (baseStat + dv) * 2 * level / 100 + (hp ? level + 10 : 5);

    private static int HpDv(int a, int d, int s, int c) => (a & 1) << 3 | (d & 1) << 2 | (s & 1) << 1 | (c & 1);

    private static bool IsShiny((int A, int D, int S, int C) x) => x.D == 10 && x.S == 10 && x.C == 10 && (x.A & 2) != 0;

    private static List<int> Candidates(int stat, int baseStat, int level, bool hp)
    {
        var found = new List<int>();
        for (var dv = 0; dv <= 15; dv++)
            if (Stat(baseStat, dv, level, hp) == stat) found.Add(dv);
        return found;
    }

    private int[]? BaseStats()
    {
        if (_hunt.Species is < 1 or > 151) return null;
        var info = (_hunt.GameId == "yellow" ? PersonalTable.Y : PersonalTable.RB)[_hunt.Species];
        return [info.HP, info.ATK, info.DEF, info.SPE, info.SPA];
    }

    /// <summary>Starts again for the species of the hunt.</summary>
    public void Reset()
    {
        _candidates = null;
        _species = _hunt.Species;
        foreach (var entry in _stats) entry.Text = "";
        _level.Text = "";
        _summary.Text = _verdict.Text = _next.Text = "";
    }

    public void Refresh()
    {
        if (_species != _hunt.Species) Reset();
    }

    private void Validate()
    {
        if (BaseStats() is not { } b)
        {
            _summary.Text = "Ce Pokémon n'existe pas en première génération.";
            _verdict.Text = _next.Text = "";
            return;
        }
        if (!int.TryParse(_level.Text, out var level) || level is < 1 or > 100)
        {
            _summary.Text = "Écris le niveau (1 à 100).";
            return;
        }
        var s = new int[5];
        for (var i = 0; i < 5; i++)
        {
            if (!int.TryParse(_stats[i].Text, out s[i]) || s[i] < 1)
            {
                _summary.Text = "Écris les cinq statistiques : PV, Attaque, Défense, Vitesse, Spécial.";
                return;
            }
        }

        var hp = Candidates(s[0], b[0], level, true);
        var fresh = new List<(int A, int D, int S, int C)>();
        var kept = _candidates is null ? null : new HashSet<(int A, int D, int S, int C)>(_candidates);
        foreach (var a in Candidates(s[1], b[1], level, false))
            foreach (var d in Candidates(s[2], b[2], level, false))
                foreach (var sp in Candidates(s[3], b[3], level, false))
                    foreach (var c in Candidates(s[4], b[4], level, false))
                        if (hp.Contains(HpDv(a, d, sp, c)) && (kept is null || kept.Contains((a, d, sp, c))))
                            fresh.Add((a, d, sp, c));

        if (fresh.Count == 0)
        {
            _summary.Text = "Aucun DV ne correspond à ces valeurs (ou à celles déjà saisies). Vérifie le niveau et les stats, ou touche Recommencer.";
            _verdict.Text = _next.Text = "";
            return;
        }
        _candidates = fresh;
        Show(level, b);
    }

    private void Show(int level, int[] b)
    {
        var list = _candidates!;
        static string Range(IEnumerable<int> values)
        {
            var sorted = values.Distinct().Order().ToList();
            return sorted.Count == 1 ? $"{sorted[0]}" : $"{sorted[0]}–{sorted[^1]}";
        }

        var shiny = list.Count(IsShiny);
        _summary.Text = $"{list.Count} combinaison{(list.Count > 1 ? "s" : "")} possible{(list.Count > 1 ? "s" : "")}\nAtq {Range(list.Select(x => x.A))} · Déf {Range(list.Select(x => x.D))} · Vit {Range(list.Select(x => x.S))} · Spé {Range(list.Select(x => x.C))}";
        if (shiny == list.Count)
        {
            _verdict.Text = "CHROMATIQUE ! (en 2e génération)";
            _verdict.TextColor = Color.FromArgb("#ffd54a");
            _next.Text = "";
        }
        else if (shiny == 0)
        {
            _verdict.Text = "Pas chromatique.";
            _verdict.TextColor = Colors.White;
            _next.Text = "";
        }
        else
        {
            _verdict.Text = $"Chance d'être chromatique : {100.0 * shiny / list.Count:0.#} %";
            _verdict.TextColor = Color.FromArgb("#ffd54a");
            var next = NextLevel(level, b);
            _next.Text = next is null
                ? "Aucun niveau ne départage davantage ces combinaisons."
                : $"Monte au niveau {next} avec des Super Bonbons, puis entre les nouvelles stats pour affiner.";
        }
    }

    /// <summary>The level above this one that tells the most spreads apart.</summary>
    private int? NextLevel(int level, int[] b)
    {
        var list = _candidates!;
        if (list.Count > 20000) return Math.Min(100, level + 10);
        int? best = null;
        var bestCount = 1;
        for (var next = level + 1; next <= 100; next++)
        {
            var seen = new HashSet<long>();
            foreach (var x in list)
            {
                long key = Stat(b[0], HpDv(x.A, x.D, x.S, x.C), next, true);
                key = key * 1000 + Stat(b[1], x.A, next, false);
                key = key * 1000 + Stat(b[2], x.D, next, false);
                key = key * 1000 + Stat(b[3], x.S, next, false);
                key = key * 1000 + Stat(b[4], x.C, next, false);
                seen.Add(key);
            }
            if (seen.Count > bestCount)
            {
                bestCount = seen.Count;
                best = next;
            }
        }
        return best;
    }
}
