using System.Globalization;
using System.Text;
using PKHeX.Core;

namespace PKForge.App.Services;

/// <summary>The eight HeartGold/SoulSilver routes available before the National Pokédex: their Pokémon (two candidates per group, one is drawn at each send)
/// and their items, with the step gates and chances of Bulbapedia / the HGSS Pokéwalker data. Names are the French game names.</summary>
internal static class WalkerRoutes
{
    internal sealed record Candidate(int Species, int Sex, int Level, int Steps, int Chance, string[] Moves);
    internal sealed record Route(string Name, int Watts, int Background, Candidate[][] Groups, (string Item, int Steps, int Chance)[] Items);

    // species number, sex (0 male, 1 female, 2 none)
    private static Candidate C(int species, int sex, int level, int steps, int chance, string moves) => new(species, sex, level, steps, chance, moves.Split(','));

    public static readonly Route[] All =
    [
        new("Plaine Sereine", 0, 1,
            [[C(115, 1, 8, 3000, 50, "Comet Punch,Leer,Fake Out"), C(84, 1, 8, 2000, 70, "Peck,Growl,Quick Attack")],
             [C(29, 1, 5, 500, 75, "Growl,Scratch"), C(32, 0, 5, 2000, 75, "Leer,Peck")],
             [C(16, 0, 5, 0, 100, "Tackle,Sand-Attack"), C(161, 1, 5, 0, 100, "Scratch,Foresight,Defense Curl")]],
            [("Revive", 2500, 20), ("Full Heal", 2000, 20), ("Burn Heal", 1000, 30), ("Ice Heal", 900, 30), ("Chesto Berry", 800, 30), ("Awakening", 700, 40), ("Cheri Berry", 600, 50), ("Parlyz Heal", 500, 50), ("Oran Berry", 300, 50), ("Potion", 0, 100)]),
        new("Bois Bruissant", 0, 2,
            [[C(202, 1, 15, 4000, 30, "Counter,Mirror Coat,Safeguard,Destiny Bond"), C(69, 1, 8, 3000, 70, "Vine Whip,Growth")],
             [C(48, 0, 6, 700, 89, "Tackle,Disable,Foresight,Supersonic"), C(46, 1, 6, 700, 89, "Scratch,Stun Spore,PoisonPowder")],
             [C(43, 1, 5, 0, 100, "Absorb,Sweet Scent"), C(21, 0, 5, 0, 100, "Peck,Growl,Leer")]],
            [("Net Ball", 5000, 30), ("Revive", 2500, 20), ("Green Shard", 2000, 20), ("Ether", 1000, 5), ("Energy Root", 900, 10), ("EnergyPowder", 800, 50), ("Big Mushroom", 700, 10), ("Pecha Berry", 500, 50), ("TinyMushroom", 200, 50), ("Cheri Berry", 0, 100)]),
        new("Chemin Pierreux", 50, 3,
            [[C(240, 0, 9, 5000, 50, "Smog,Leer,Ember,Sunny Day"), C(95, 0, 9, 4000, 80, "Harden,Bind,Screech,Rock Throw")],
             [C(66, 1, 7, 1000, 92, "Low Kick,Leer,Focus Energy"), C(77, 1, 7, 1000, 92, "Growl,Tackle,Tail Whip")],
             [C(163, 1, 6, 0, 100, "Tackle,Growl,Foresight,Hypnosis"), C(74, 1, 8, 0, 100, "Defense Curl,Mud-Slap,Rock Polish")]],
            [("PP Up", 7000, 3), ("Hard Stone", 5000, 10), ("Red Shard", 3000, 20), ("Star Piece", 2000, 20), ("Full Heal", 1500, 20), ("Super Repel", 1000, 20), ("Burn Heal", 800, 20), ("Antidote", 500, 40), ("Escape Rope", 100, 50), ("Repel", 0, 100)]),
        new("Jolie Plage", 200, 4,
            [[C(54, 1, 10, 4000, 70, "Water Sport,Scratch,Tail Whip,Water Gun"), C(120, 2, 10, 5000, 60, "Tackle,Harden,Water Gun,Rapid Spin")],
             [C(79, 0, 8, 1000, 87, "Curse,Yawn,Tackle,Growl"), C(60, 0, 8, 1500, 87, "Water Sport,Bubble,Hypnosis")],
             [C(191, 1, 6, 0, 100, "Absorb,Growth,Mega Drain"), C(194, 0, 6, 0, 100, "Water Gun,Tail Whip,Mud Sport")]],
            [("Dive Ball", 5000, 30), ("Big Pearl", 4000, 20), ("Blue Shard", 3000, 20), ("Heart Scale", 2000, 20), ("Leppa Berry", 1800, 20), ("Full Heal", 1500, 30), ("Aspear Berry", 1000, 20), ("Soda Pop", 800, 50), ("Rawst Berry", 100, 40), ("Fresh Water", 0, 100)]),
        new("Coin Résidentiel", 500, 5,
            [[C(239, 0, 11, 5000, 15, "Quick Attack,Leer,Low Kick,ThunderPunch"), C(81, 2, 11, 4000, 40, "Metal Sound,Tackle,ThunderShock,Supersonic")],
             [C(81, 2, 8, 1000, 85, "Metal Sound,Tackle,ThunderShock"), C(198, 1, 11, 1000, 45, "Peck,Astonish,Pursuit,Haze")],
             [C(163, 1, 7, 0, 100, "Tackle,Growl,Foresight,Hypnosis"), C(19, 1, 7, 0, 100, "Tackle,Tail Whip,Quick Attack,Focus Energy")]],
            [("PP Up", 5000, 3), ("Guard Spec.", 2000, 30), ("X Sp. Def", 1500, 30), ("X Special", 1250, 30), ("Dire Hit", 1000, 30), ("X Accuracy", 750, 30), ("X Speed", 500, 30), ("X Defend", 250, 30), ("X Attack", 100, 30), ("Potion", 0, 100)]),
        new("Caverne Sombre", 1000, 6,
            [[C(238, 1, 12, 5000, 50, "Pound,Lick,Sweet Kiss,Avalanche"), C(92, 1, 15, 5000, 20, "Hypnosis,Spite,Curse,Destiny Bond")],
             [C(92, 1, 10, 1000, 92, "Hypnosis,Lick,Spite,Mean Look"), C(95, 0, 10, 1000, 92, "Harden,Bind,Screech,Rock Throw")],
             [C(41, 0, 8, 0, 100, "Leech Life,Supersonic"), C(66, 0, 8, 0, 100, "Low Kick,Leer,Focus Energy")]],
            [("TM18", 6000, 20), ("SilverPowder", 5000, 5), ("Yellow Shard", 4500, 20), ("Elixir", 3000, 5), ("Persim Berry", 2500, 20), ("Max Potion", 2000, 10), ("Max Ether", 1500, 5), ("Hyper Potion", 1000, 20), ("Ether", 500, 20), ("Sitrus Berry", 0, 100)]),
        new("Lac Bleu", 2000, 7,
            [[C(147, 1, 10, 5000, 30, "Wrap,Leer,Thunder Wave"), C(60, 1, 15, 4000, 60, "Water Sport,Hypnosis,DoubleSlap,Belly Drum")],
             [C(98, 0, 12, 500, 72, "ViceGrip,Leer,Harden,Crabhammer"), C(90, 1, 12, 500, 92, "Tackle,Withdraw,Supersonic")],
             [C(118, 1, 9, 0, 100, "Peck,Tail Whip,Water Sport,Supersonic"), C(72, 1, 9, 0, 100, "Poison Sting,Supersonic,Constrict")]],
            [("TM11", 5000, 20), ("Net Ball", 4000, 10), ("Dive Ball", 3500, 10), ("Lum Berry", 3000, 15), ("Star Piece", 2500, 5), ("Stardust", 2000, 20), ("Sitrus Berry", 1000, 20), ("Pearl", 500, 5), ("Leppa Berry", 100, 20), ("Fresh Water", 0, 100)]),
        new("Faubourgs", 3000, 8,
            [[C(63, 1, 15, 5000, 40, "Teleport"), C(100, 2, 15, 3000, 60, "Tackle,SonicBoom,Spark,Rollout")],
             [C(109, 1, 13, 1500, 75, "Tackle,Smog,SmokeScreen,Selfdestruct"), C(88, 0, 13, 1500, 92, "Pound,Harden,Mud-Slap,Disable")],
             [C(19, 1, 16, 0, 100, "Focus Energy,Bite,Pursuit,Hyper Fang"), C(162, 0, 15, 0, 100, "Foresight,Defense Curl,Quick Attack,Fury Swipes")]],
            [("TM37", 5000, 20), ("Guard Spec.", 3000, 20), ("X Sp. Def", 2500, 10), ("Ultra Ball", 2000, 20), ("Lum Berry", 1500, 20), ("X Attack", 1000, 20), ("Great Ball", 750, 10), ("X Accuracy", 500, 20), ("Dire Hit", 100, 20), ("Poké Ball", 0, 100)]),
    ];

    private static string Key(string text)
    {
        var d = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark && char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString();
    }

    private static Dictionary<string, int>? _moves, _items;

    private static Dictionary<string, int> Index(IReadOnlyList<string> names, int limit)
    {
        var map = new Dictionary<string, int>();
        for (var i = 0; i < names.Count && i < limit; i++)
        {
            var key = Key(names[i]);
            if (key.Length > 0) map.TryAdd(key, i);
        }
        return map;
    }

    public static int MoveId(string name)
    {
        _moves ??= Index(GameInfo.GetStrings("en").movelist, 468);
        var key = Key(name);
        if (key == "vicegrip") key = "visegrip";
        return _moves.TryGetValue(key, out var id) ? id : 0;
    }

    public static int ItemId(string name)
    {
        _items ??= Index(GameInfo.GetStrings("en").itemlist, 540);
        return _items.TryGetValue(Key(name), out var id) ? id : 0;
    }
}
