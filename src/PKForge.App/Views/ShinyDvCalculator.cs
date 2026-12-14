using Microsoft.Maui.Controls.Shapes;
using PKHeX.Core;

namespace PKForge.App.Views;

/// <summary>
/// First-generation DV calculator. In Red, Blue and Yellow nothing is shiny, but a Pokémon whose DVs are
/// Defense, Speed and Special 10 and an Attack of 2, 3, 6, 7, 10, 11, 14 or 15 turns shiny in generation 2.
/// The DVs are found back from the stats the game shows (a Pokémon with no stat experience yet).
/// </summary>
public sealed class ShinyDvCalculator : ContentView
{
    private static readonly Color Ink = Color.FromArgb("#ffffff");
    private static readonly Color Panel = Color.FromArgb("#1d2a63");
    private static readonly Color Pink = Color.FromArgb("#ff5a76");

    private readonly ShinyHuntPage _page;
    private readonly int _species;
    private readonly bool _yellow;
    private readonly Entry _level = NewEntry("Niveau");
    private readonly Entry[] _stats = [NewEntry("PV"), NewEntry("Attaque"), NewEntry("Défense"), NewEntry("Vitesse"), NewEntry("Spécial")];
    private readonly Label _result = ShinyUi.Txt("", 18, Ink);

    private static Entry NewEntry(string placeholder) => new()
    {
        Placeholder = placeholder,
        Keyboard = Keyboard.Numeric,
        FontFamily = ShinyUi.FontName,
        TextColor = Colors.White,
        PlaceholderColor = Color.FromArgb("#9aa3d0"),
        BackgroundColor = Color.FromArgb("#2c3b82"),
        HorizontalTextAlignment = TextAlignment.Center,
        MaxLength = 3,
    };

    public ShinyDvCalculator(ShinyHuntPage page, int species, bool yellow)
    {
        _page = page;
        _species = species;
        _yellow = yellow;
        SafeAreaEdges = SafeAreaEdges.None;

        var name = species > 0 ? ShinyUi.SpeciesName(page.Data, species) : "Pokémon";
        var stack = new VerticalStackLayout { Spacing = 10 };
        stack.Add(ShinyUi.Txt("Calculateur de DV", 26, Ink, bold: true, align: TextAlignment.Center));
        stack.Add(ShinyUi.Txt($"{name} · statistiques affichées dans le jeu, pour un Pokémon qui n'a pas encore gagné de points d'expérience de stats.", 15, Color.FromArgb("#c7cdf0"), align: TextAlignment.Center));

        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        for (var c = 0; c < 3; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        View[] cells = [_level, _stats[0], _stats[1], _stats[2], _stats[3], _stats[4]];
        for (var i = 0; i < cells.Length; i++)
        {
            Grid.SetRow(cells[i], i / 3);
            Grid.SetColumn(cells[i], i % 3);
            grid.Add(cells[i]);
        }
        stack.Add(grid);

        var compute = new Button { Text = "Calculer", FontFamily = ShinyUi.FontName, FontSize = 18, TextColor = Colors.White, BackgroundColor = Pink, CornerRadius = 22, HeightRequest = 46 };
        compute.Clicked += (_, _) => Compute();
        stack.Add(compute);
        _result.HorizontalTextAlignment = TextAlignment.Center;
        stack.Add(_result);
        var close = new Button { Text = "Fermer", FontFamily = ShinyUi.FontName, FontSize = 16, TextColor = Colors.White, BackgroundColor = Color.FromArgb("#2c3b82"), CornerRadius = 20, HeightRequest = 42 };
        close.Clicked += (_, _) => _page.HideOverlay();
        stack.Add(close);

        var card = new Border
        {
            BackgroundColor = Panel,
            Stroke = Colors.White,
            StrokeThickness = 2,
            StrokeShape = new RoundRectangle { CornerRadius = 26 },
            Padding = new Thickness(18, 20),
            Margin = new Thickness(22, 0),
            VerticalOptions = LayoutOptions.Center,
            Content = new ScrollView { SafeAreaEdges = SafeAreaEdges.None, Content = stack },
        };
        var dim = new BoxView { Color = Color.FromArgb("#99000000") };
        Content = new Grid { SafeAreaEdges = SafeAreaEdges.None, Children = { dim, card } };
    }

    /// <summary>The DVs a stat can come from: the game's formula with no stat experience.</summary>
    private static List<int> Candidates(int stat, int baseStat, int level, bool hp)
    {
        var found = new List<int>();
        for (var dv = 0; dv <= 15; dv++)
        {
            var value = (baseStat + dv) * 2 * level / 100 + (hp ? level + 10 : 5);
            if (value == stat) found.Add(dv);
        }
        return found;
    }

    private static bool IsShinyInGen2(int attack, int defense, int speed, int special) =>
        defense == 10 && speed == 10 && special == 10 && (attack & 2) != 0;

    private void Compute()
    {
        if (_species is < 1 or > 151)
        {
            _result.Text = "Ce Pokémon n'existe pas en première génération.";
            return;
        }
        if (!int.TryParse(_level.Text, out var level) || level is < 1 or > 100)
        {
            _result.Text = "Écris le niveau (1 à 100).";
            return;
        }
        var stats = new int[5];
        for (var i = 0; i < 5; i++)
        {
            if (!int.TryParse(_stats[i].Text, out stats[i]) || stats[i] < 1)
            {
                _result.Text = "Écris les cinq statistiques (PV, Attaque, Défense, Vitesse, Spécial).";
                return;
            }
        }

        var table = _yellow ? PersonalTable.Y : PersonalTable.RB;
        var info = table[_species];
        var hp = Candidates(stats[0], info.HP, level, true);
        var attack = Candidates(stats[1], info.ATK, level, false);
        var defense = Candidates(stats[2], info.DEF, level, false);
        var speed = Candidates(stats[3], info.SPE, level, false);
        var special = Candidates(stats[4], info.SPA, level, false);

        // The HP DV is not free: it is made of the last bit of the four others.
        var combos = new List<(int A, int D, int S, int C)>();
        foreach (var a in attack)
            foreach (var d in defense)
                foreach (var s in speed)
                    foreach (var c in special)
                        if (hp.Contains((a & 1) << 3 | (d & 1) << 2 | (s & 1) << 1 | (c & 1)))
                            combos.Add((a, d, s, c));

        if (combos.Count == 0)
        {
            _result.Text = "Ces valeurs ne correspondent à aucun DV. Vérifie le niveau et les statistiques : un Pokémon qui a déjà combattu a gagné des points d'expérience de stats.";
            return;
        }

        static string Range(IEnumerable<int> values)
        {
            var list = values.Distinct().Order().ToList();
            return list.Count == 1 ? $"{list[0]}" : $"{list[0]} à {list[^1]}";
        }

        var shiny = combos.Count(x => IsShinyInGen2(x.A, x.D, x.S, x.C));
        var verdict = shiny == combos.Count ? "Il sera chromatique en 2e génération !"
            : shiny > 0 ? $"Il peut être chromatique en 2e génération ({shiny} cas sur {combos.Count})."
            : "Il ne sera pas chromatique en 2e génération.";
        _result.Text = $"DV Attaque : {Range(combos.Select(x => x.A))}\nDV Défense : {Range(combos.Select(x => x.D))}\nDV Vitesse : {Range(combos.Select(x => x.S))}\nDV Spécial : {Range(combos.Select(x => x.C))}\n\n{verdict}";
        _result.TextColor = shiny > 0 ? Color.FromArgb("#ffd54a") : Colors.White;
    }
}
