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
        new("Plaine de Hoenn", 5000, 1,
            [[C(300, 1, 30, 7500, 50, "Attract,Assist,Charm,Faint Attack"), C(264, 1, 30, 5000, 75, "Sand-Attack,Odor Sleuth,Mud Sport,Fury Swipes")],
             [C(314, 1, 25, 2000, 84, "Charm,Moonlight,Wish,Encore"), C(313, 0, 25, 2000, 84, "Moonlight,Quick Attack,Tail Glow,Signal Beam")],
             [C(263, 1, 17, 0, 100, "Tail Whip,Headbutt,Sand-Attack,Odor Sleuth"), C(265, 1, 15, 0, 100, "Tackle,String Shot,Poison Sting,Bug Bite")]],
            [("Ganlon Berry", 8000, 5), ("Wacan Berry", 3500, 10), ("Passho Berry", 3000, 10), ("Occa Berry", 2500, 20), ("Qualot Berry", 2000, 20), ("Kelpsy Berry", 1500, 20), ("Pomeg Berry", 1000, 20), ("Nanab Berry", 500, 20), ("Bluk Berry", 250, 20), ("Razz Berry", 0, 100)]),
        new("Plage Brûlante", 7500, 4,
            [[C(321, 1, 31, 7000, 50, "Water Pulse,Mist,Rest,Brine"), C(298, 1, 20, 5000, 50, "Tail Whip,Bubble,Slam,Water Gun")],
             [C(116, 1, 20, 1500, 84, "Leer,Water Gun,Focus Energy,BubbleBeam"), C(318, 1, 26, 1500, 84, "Ice Fang,Screech,Swagger,Assurance")],
             [C(118, 1, 22, 0, 100, "Water Sport,Supersonic,Horn Attack,Aqua Tail"), C(129, 1, 15, 0, 100, "Splash,Tackle")]],
            [("Liechi Berry", 8000, 5), ("Fire Stone", 5000, 5), ("Yellow Shard", 4900, 20), ("Blue Shard", 4000, 20), ("Heart Scale", 3000, 5), ("Big Pearl", 2500, 5), ("Revive", 2000, 40), ("Pearl", 1000, 10), ("Wepear Berry", 100, 20), ("Fresh Water", 0, 100)]),
        new("Sente de Volcan", 10000, 3,
            [[C(218, 1, 31, 5000, 70, "Ember,Recover,AncientPower,Amnesia"), C(307, 0, 32, 5000, 60, "Feint,Calm Mind,Force Palm,Hi Jump Kick")],
             [C(228, 0, 27, 2000, 85, "Roar,Bite,Odor Sleuth,Beat Up"), C(111, 0, 25, 2000, 85, "Stomp,Fury Attack,Scary Face,Rock Blast")],
             [C(77, 1, 19, 0, 100, "Tail Whip,Ember,Flame Wheel,Stomp"), C(74, 0, 29, 0, 100, "Selfdestruct,Rollout,Rock Blast,Earthquake")]],
            [("Apicot Berry", 8000, 5), ("Sun Stone", 5500, 5), ("Moon Stone", 5000, 20), ("Flame Orb", 4000, 5), ("Lava Cookie", 3000, 5), ("Revive", 2000, 30), ("Pinap Berry", 1000, 20), ("Red Shard", 500, 20), ("Ice Heal", 100, 50), ("Potion", 0, 100)]),
        new("Sylvania", 15000, 2,
            [[C(352, 0, 30, 5000, 30, "Feint,Psybeam,Shadow Sneak,Slash"), C(351, 1, 30, 5000, 30, "Rain Dance,Sunny Day,Hail,Weather Ball")],
             [C(203, 1, 28, 1000, 85, "Agility,Psybeam,Baton Pass,Assurance"), C(234, 1, 28, 1000, 85, "Hypnosis,Stomp,Confuse Ray,Calm Mind")],
             [C(44, 1, 14, 0, 100, "Absorb,Sweet Scent,Acid,PoisonPowder"), C(70, 0, 13, 0, 100, "Vine Whip,Growth,Wrap,Sleep Powder")]],
            [("Salac Berry", 8000, 5), ("Calcium", 4500, 10), ("Max Elixir", 4000, 3), ("Max Ether", 3000, 5), ("Max Potion", 3500, 20), ("Ether", 2000, 5), ("Revival Herb", 1000, 20), ("Heal Powder", 500, 20), ("Energy Root", 100, 20), ("EnergyPowder", 0, 100)]),
        new("Grotte Terreur", 20000, 6,
            [[C(105, 1, 30, 5000, 45, "Bonemerang,Rage,False Swipe,Thrash"), C(128, 0, 30, 5000, 45, "Pursuit,Rest,Payback,Zen Headbutt")],
             [C(42, 0, 33, 500, 65, "Wing Attack,Confuse Ray,Air Cutter,Mean Look"), C(177, 1, 24, 1000, 55, "Teleport,Miracle Eye,Me First,Confuse Ray")],
             [C(66, 0, 13, 0, 100, "Leer,Focus Energy,Karate Chop,Bullet Punch"), C(92, 1, 15, 0, 100, "Mean Look,Curse,Night Shade,Spite")]],
            [("Petaya Berry", 8000, 5), ("Iron", 4900, 5), ("Thick Club", 4500, 5), ("Dusk Ball", 4000, 20), ("Blue Shard", 3900, 20), ("Old Gateau", 3500, 5), ("Green Shard", 2000, 20), ("Yellow Shard", 1500, 20), ("Red Shard", 1000, 20), ("Repel", 0, 100)]),
        new("Plaine Sinnoh", 25000, 1,
            [[C(439, 0, 29, 7000, 40, "Light Screen,Reflect,Psybeam,Substitute"), C(415, 0, 30, 7000, 45, "Sweet Scent,Gust,Bug Bite")],
             [C(403, 1, 33, 3000, 55, "Roar,Swagger,Thunder Fang,Crunch"), C(406, 0, 30, 3000, 55, "Water Sport,Stun Spore,Mega Drain,Worry Seed")],
             [C(399, 1, 13, 0, 100, "Tackle,Growl,Defense Curl,Rollout"), C(401, 0, 15, 0, 100, "Growl,Bide,Bug Bite")]],
            [("Rare Candy", 5000, 10), ("Full Restore", 4000, 10), ("Max Potion", 3800, 20), ("Repeat Ball", 3000, 20), ("Timer Ball", 2500, 20), ("Revive", 2000, 20), ("Hyper Potion", 1500, 20), ("Full Heal", 1000, 20), ("Nest Ball", 500, 20), ("Super Potion", 0, 100)]),
        new("Pente Glaciale", 30000, 3,
            [[C(459, 0, 31, 10000, 50, "Wood Hammer,Mist,Ice Shard,Ingrain"), C(361, 1, 28, 10000, 50, "Icy Wind,Headbutt,Protect,Ice Fang")],
             [C(215, 0, 28, 3000, 55, "Faint Attack,Crush Claw,Agility,Icy Wind"), C(436, 2, 20, 3000, 75, "Hypnosis,Imprison,Confuse Ray,Extrasensory")],
             [C(220, 1, 16, 0, 100, "Mud Sport,Powder Snow,Mud-Slap,Endure"), C(179, 1, 15, 0, 100, "Tackle,Growl,ThunderShock,Thunder Wave")]],
            [("TM07", 6000, 20), ("Yache Berry", 5000, 10), ("Rindo Berry", 4500, 10), ("Icy Rock", 4000, 5), ("Smooth Rock", 3500, 5), ("Heat Rock", 3000, 5), ("Damp Rock", 2500, 5), ("Max Repel", 1000, 30), ("Full Heal", 100, 40), ("X Defend", 0, 100)]),
        new("Grande Forêt", 40000, 2,
            [[C(357, 1, 35, 6000, 50, "Stomp,Sweet Scent,Whirlwind,Magical Leaf"), C(438, 0, 30, 5000, 40, "Mimic,Block,Faint Attack,Rock Tomb")],
             [C(114, 1, 30, 1000, 55, "Vine Whip,Bind,Mega Drain,Stun Spore"), C(400, 1, 30, 1000, 55, "Water Gun,Headbutt,Hyper Fang,Yawn")],
             [C(179, 0, 19, 0, 100, "Growl,ThunderShock,Thunder Wave,Cotton Spore"), C(102, 1, 17, 0, 100, "Hypnosis,Reflect,Leech Seed,Bullet Seed")]],
            [("Hondew Berry", 5000, 10), ("Qualot Berry", 4500, 10), ("Bluk Berry", 4000, 10), ("Durin Berry", 3500, 20), ("Big Mushroom", 3000, 50), ("Belue Berry", 2500, 20), ("Honey", 2000, 20), ("Tamato Berry", 1000, 20), ("Grepa Berry", 500, 20), ("TinyMushroom", 0, 100)]),
        new("Lac Brumeux", 50000, 7,
            [[C(433, 0, 22, 5000, 50, "Astonish,Recover,Uproar,Last Resort"), C(200, 1, 32, 6000, 50, "Destiny Bond,Psybeam,Pain Split,Payback")],
             [C(93, 0, 25, 500, 55, "Night Shade,Confuse Ray,Sucker Punch,Shadow Punch"), C(418, 0, 28, 1000, 65, "Pursuit,Swift,Aqua Jet,Baton Pass")],
             [C(223, 1, 19, 0, 100, "Lock-On,Psybeam,Aurora Beam,BubbleBeam"), C(170, 1, 17, 0, 100, "Thunder Wave,Flail,Water Gun,Confuse Ray")]],
            [("TM68", 10000, 1), ("Kebia Berry", 5000, 10), ("Chople Berry", 4500, 10), ("Watmel Berry", 4000, 20), ("Pamtre Berry", 3500, 20), ("Spelon Berry", 3000, 20), ("Nomel Berry", 2500, 20), ("Rabuta Berry", 2000, 20), ("Magost Berry", 1000, 20), ("Cornn Berry", 0, 100)]),
        new("Plage Orageuse", 65000, 4,
            [[C(456, 1, 26, 4000, 30, "Rain Dance,Gust,Water Pulse,Captivate"), C(422, 1, 30, 5000, 55, "Mud Bomb,Mirror Coat,Rain Dance,Body Slam")],
             [C(129, 1, 30, 500, 65, "Splash,Tackle,Flail,Bounce"), C(86, 1, 27, 1500, 65, "Encore,Rest,Aqua Ring,Aurora Beam")],
             [C(54, 1, 22, 0, 100, "Ice Punch,Disable,Confusion,Yawn"), C(90, 0, 20, 0, 100, "Supersonic,Icicle Spear,Protect,Leer")]],
            [("PP Up", 5000, 10), ("Payapa Berry", 4500, 10), ("Coba Berry", 4000, 10), ("Shuca Berry", 3500, 10), ("Tanga Berry", 3000, 10), ("Charti Berry", 2500, 10), ("Heal Ball", 2000, 20), ("Quick Ball", 1500, 20), ("Heart Scale", 800, 40), ("Fresh Water", 0, 100)]),
        new("Zone de Vacances", 80000, 5,
            [[C(417, 1, 33, 8000, 45, "Flail,Sweet Kiss,Discharge,Super Fang"), C(25, 1, 30, 8000, 45, "Double Team,Slam,Thunderbolt,Feint")],
             [C(39, 1, 30, 4000, 55, "Rollout,DoubleSlap,Rest,Body Slam"), C(35, 1, 31, 4000, 55, "Wake-Up Slap,Cosmic Power,Lucky Chant,Metronome")],
             [C(183, 1, 25, 0, 100, "Water Gun,Rollout,BubbleBeam,Aqua Ring"), C(187, 1, 25, 0, 100, "Sleep Powder,Bullet Seed,Leech Seed,Mega Drain")]],
            [("Luxury Ball", 6000, 10), ("Poké Doll", 5000, 10), ("Fluffy Tail", 3000, 20), ("Moomoo Milk", 2500, 20), ("Honey", 2000, 5), ("Soda Pop", 1000, 20), ("Max Repel", 800, 5), ("Lemonade", 500, 5), ("Green Shard", 200, 20), ("Fresh Water", 0, 100)]),
        new("Grotte Calme", 100000, 6,
            [[C(442, 0, 31, 10000, 5, "Hypnosis,Dream Eater,Ominous Wind,Sucker Punch"), C(446, 0, 33, 10000, 15, "Screech,Stockpile,Swallow,Body Slam")],
             [C(433, 1, 26, 500, 45, "Astonish,Confusion,Uproar,Last Resort"), C(349, 0, 30, 500, 20, "Splash,Tackle,Flail")],
             [C(164, 1, 30, 0, 100, "Hypnosis,Reflect,Confusion,Take Down"), C(42, 0, 33, 0, 100, "Wing Attack,Confuse Ray,Air Cutter,Mean Look")]],
            [("TM15", 10000, 1), ("Nugget", 5500, 5), ("TM10", 5000, 20), ("Max Elixir", 4500, 5), ("Big Pearl", 3000, 10), ("Heart Scale", 2500, 30), ("Dusk Ball", 2000, 20), ("Stardust", 1000, 20), ("Pearl", 500, 20), ("Elixir", 0, 100)]),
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
