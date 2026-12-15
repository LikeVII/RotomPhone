using PKHeX.Core;

namespace PKForge.App.Services;

/// <summary>One answer of a hunt setting, and how many extra shiny rolls it gives.</summary>
public sealed record HuntChoice(string Label, int Rolls);

/// <summary>A setting a method can have (Sparkling Power, outbreak progress, catch combo...).</summary>
/// <param name="AutoRolls">When set, the group is not asked: its rolls follow from the encounter count of the hunt (a chain, a catch combo, outbreak Pokémon beaten).</param>
public sealed record HuntOptionGroup(string Id, string Label, HuntChoice[] Choices, Func<int, int>? AutoRolls = null);

/// <summary>
/// A way of hunting in one game. Odds are counted in rolls: every roll is one more
/// chance in <see cref="HuntGame.Denominator"/>. A few methods have a fixed published rate instead.
/// </summary>
/// <param name="Rolls">Extra rolls the method itself gives.</param>
/// <param name="Multiplier">How many Pokémon roll at once (hordes).</param>
/// <param name="CharmApplies">False when the Shiny Charm changes nothing for this method.</param>
/// <param name="CharmRolls">Rolls the charm gives here, when different from the game's.</param>
/// <param name="FixedOdds">Published "1 in N" for methods that are not roll based.</param>
/// <param name="FixedOddsCharm">The same with the Shiny Charm, when it differs.</param>
/// <param name="Options">Ids of the <see cref="HuntOptionGroup"/>s this method has.</param>
public sealed record HuntMethod(string Id, string Name, string Abbr, int Rolls = 0, int Multiplier = 1,
    bool CharmApplies = true, int? CharmRolls = null, double? FixedOdds = null, double? FixedOddsCharm = null,
    string[]? Options = null);

/// <summary>A game a hunt can be done in.</summary>
/// <param name="CollectionOnly">A game that can only be added to the collection by hand (Pokémon GO), never counted.</param>
public sealed record HuntGame(string Id, string Name, GameVersion Icon, int Denominator, bool HasCharm, int CharmRolls, HuntMethod[] Methods, bool CollectionOnly = false);

/// <summary>The breakdown shown by the odds panel.</summary>
public sealed record OddsResult(string Base, int CharmRolls, int MethodRolls, string Current, bool Fixed, double Probability);

/// <summary>
/// Shiny odds of every game and method. The rolls come from the published shiny rates (Bulbapedia,
/// PokeTools, RotomLabs). To fix a rate, change the one line of the game or method concerned.
/// </summary>
public static class ShinyOdds
{
    private static HuntOptionGroup Group(string id, string label, params (string Label, int Rolls)[] choices) =>
        new(id, label, [.. choices.Select(c => new HuntChoice(c.Label, c.Rolls))]);

    /// <summary>A group whose rolls come from the number of encounters counted so far.</summary>
    private static HuntOptionGroup Auto(string id, string label, Func<int, int> rolls) => new(id, label, [], rolls);

    public static readonly IReadOnlyList<HuntOptionGroup> Groups =
    [
        Group("sparkling", "Puissance Scintillante", ("Désactivée", 0), ("Niv. 1", 1), ("Niv. 2", 2), ("Niv. 3", 3)),
        // Scarlet / Violet outbreaks: 30 cleared gives one more roll, 60 two more (the counter counts the Pokémon beaten).
        Auto("outbreak", "Apparition massive", n => n >= 60 ? 2 : n >= 30 ? 1 : 0),
        // Let's Go: the chained species spawns with more rolls as the catch combo grows (3 at 10, 7 at 20, 11 at 30).
        Auto("combo", "Combo de captures", n => n >= 30 ? 11 : n >= 20 ? 7 : n >= 10 ? 3 : 0),
        Group("lure", "Leurre", ("Sans", 0), ("Avec", 1)),
        // Legends Arceus: Dex research level 10 gives +1 roll, perfect research +2 more.
        // Legends Z-A (Mega Dimension): the donut's Sparkling Power only helps Pokémon of the donut's type.
        Group("sparklingza", "Puissance Scintillante du donut (même type)", ("Désactivée", 0), ("Niv. 1", 1), ("Niv. 2", 2), ("Niv. 3", 3)),
        // Sword / Shield, Pokémon Combattus: every species has its own count of Pokémon beaten or caught; roaming Pokémon only.
        Group("battled", "Pokémon Combattus (cette espèce)", ("Moins de 1", 0), ("1 à 49", 1), ("50 à 99", 2), ("100 à 199", 3), ("200 à 299", 4), ("300 à 499", 5), ("500 et plus", 6)),
        // Sun / Moon: the chained species gets +4 rolls once the chain passes 10, +8 past 20, +12 past 30.
        Auto("soschain", "Chaîne d'appels à l'aide", n => n >= 30 ? 12 : n >= 20 ? 8 : n >= 10 ? 4 : 0),
        // X/Y, ORAS: each fish caught in a row adds 2 rolls, up to a streak of 20.
        Auto("fishchain", "Chaîne de pêche", n => 2 * Math.Min(n, 20)),
        Group("research", "Recherches du Pokédex", ("Aucune", 0), ("Niveau 10", 1), ("Niveau 10 et parfait", 3)),
    ];

    private static readonly Dictionary<string, HuntOptionGroup> ById = Groups.ToDictionary(g => g.Id, StringComparer.Ordinal);

    public static HuntOptionGroup GroupFor(string id) => ById[id];

    // ── Methods ──────────────────────────────────────────────────────────────

    private static readonly HuntMethod Wild = new("random", "Rencontre aléatoire", "RE");
    private static readonly HuntMethod Soft = new("soft", "Soft reset", "SR");
    private static readonly HuntMethod Gift = new("gift", "Cadeau", "Ca", CharmApplies: false);
    private static readonly HuntMethod Masuda4 = new("masuda", "Méthode Masuda", "MM", Rolls: 4);
    private static readonly HuntMethod Masuda5 = new("masuda", "Méthode Masuda", "MM", Rolls: 5);
    // Eggs without the Masuda method: the charm adds a single roll in the games that have it.
    private static readonly HuntMethod Breeding = new("breeding", "Élevage", "Br", CharmRolls: 1);
    private static readonly HuntMethod BreedingShinyParent = new("breedshiny", "Élevage (parent chromatique)", "Br", FixedOdds: 64);
    private static readonly HuntMethod RadarGen4 = new("radar", "Poké Radar (chaîne de 40)", "PR", FixedOdds: 200);
    private static readonly HuntMethod RadarBdsp = new("radar", "Poké Radar (chaîne de 40)", "PR", FixedOdds: 99.9, CharmApplies: false);
    private static readonly HuntMethod Horde = new("horde", "Horde", "Ho", Multiplier: 5);
    private static readonly HuntMethod FriendSafari = new("safari", "Safari des Amis", "SA", Rolls: 4);
    private static readonly HuntMethod Sos = new("sos", "Appel à l'aide (chaîne)", "SO", Options: ["soschain"]);
    private static readonly HuntMethod Combo = new("combo", "Combo de captures", "CC", Options: ["combo", "lure"]);
    private static readonly HuntMethod DynamaxAdventure = new("dynadv", "Aventure Dynamax", "AD", FixedOdds: 300, FixedOddsCharm: 100);
    private static readonly HuntMethod PlaRandom = new("random", "Rencontre aléatoire", "RE", Options: ["research"]);
    private static readonly HuntMethod PlaOutbreak = new("outbreak", "Apparition massive", "AM", Rolls: 25, Options: ["research"]);
    private static readonly HuntMethod PlaMassive = new("massive", "Apparition massive spatio-temporelle", "AS", Rolls: 12, Options: ["research"]);
    private static readonly HuntMethod SvRandom = new("random", "Rencontre aléatoire", "RE", Options: ["sparkling"]);
    private static readonly HuntMethod SvOutbreak = new("outbreak", "Apparition massive", "AM", Options: ["outbreak", "sparkling"]);
    private static readonly HuntMethod ZaRandom = new("random", "Rencontre aléatoire", "RE", Options: ["sparklingza"]);
    private static readonly HuntMethod BattleDex = new("battledex", "Pokémon Combattus (errants)", "PC", Options: ["battled"]);
    private static readonly HuntMethod Underground = new("underground", "Grand Souterrain (40 Taupiqueur)", "GS", FixedOdds: 2048, CharmApplies: false);
    // Chain fishing: 2 extra rolls per fish in a row, up to 40 (about 1 in 100).
    private static readonly HuntMethod ChainFishing = new("chainfish", "Pêche à la chaîne", "PC", Options: ["fishchain"]);
    // First generation: the wild grass cannot give the shiny DVs; fishing, gifts and stationary Pokémon can.
    private static readonly HuntMethod Fishing = new("random", "Pêche", "Pê");
    private static readonly HuntMethod GoCatch = new("random", "Capture dans Pokémon GO", "GO");
    private static readonly HuntMethod TeraRaid = new("tera", "Téra-Raid", "Tr", FixedOdds: 4103.05, CharmApplies: false);

    // ── Games, newest first ──────────────────────────────────────────────────

    private static HuntGame G(string id, string name, GameVersion icon, int denominator, int charmRolls, params HuntMethod[] methods) =>
        new(id, name, icon, denominator, charmRolls > 0, charmRolls, methods);

    public static readonly IReadOnlyList<HuntGame> Games =
    [
        G("za", "Légendes Pokémon : Z-A", GameVersion.ZA, 4096, 3, ZaRandom, Soft),
        G("scarlet", "Pokémon Écarlate", GameVersion.SL, 4096, 2, SvRandom, SvOutbreak, Masuda5, Breeding, TeraRaid),
        G("violet", "Pokémon Violet", GameVersion.VL, 4096, 2, SvRandom, SvOutbreak, Masuda5, Breeding, TeraRaid),
        G("pla", "Légendes Pokémon : Arceus", GameVersion.PLA, 4096, 3, PlaRandom, PlaOutbreak, PlaMassive),
        G("bd", "Pokémon Diamant Étincelant", GameVersion.BD, 4096, 2, Wild, Soft, Masuda5, Breeding, RadarBdsp, Underground),
        G("sp", "Pokémon Perle Scintillante", GameVersion.SP, 4096, 2, Wild, Soft, Masuda5, Breeding, RadarBdsp, Underground),
        G("sword", "Pokémon Épée", GameVersion.SW, 4096, 2, Wild, Soft, Masuda5, Breeding, DynamaxAdventure, BattleDex),
        G("shield", "Pokémon Bouclier", GameVersion.SH, 4096, 2, Wild, Soft, Masuda5, Breeding, DynamaxAdventure, BattleDex),
        G("lgp", "Pokémon Let's Go, Pikachu !", GameVersion.GP, 4096, 2, Wild, Combo, Soft),
        G("lge", "Pokémon Let's Go, Évoli !", GameVersion.GE, 4096, 2, Wild, Combo, Soft),
        G("ultrasun", "Pokémon Ultra-Soleil", GameVersion.US, 4096, 2, Wild, Soft, Gift, Masuda5, Sos),
        G("ultramoon", "Pokémon Ultra-Lune", GameVersion.UM, 4096, 2, Wild, Soft, Gift, Masuda5, Sos),
        G("sun", "Pokémon Soleil", GameVersion.SN, 4096, 2, Wild, Soft, Gift, Masuda5, Sos),
        G("moon", "Pokémon Lune", GameVersion.MN, 4096, 2, Wild, Soft, Gift, Masuda5, Sos),
        G("oras-r", "Pokémon Rubis Oméga", GameVersion.OR, 4096, 2, Wild, Soft, Gift, Masuda5, Horde, ChainFishing),
        G("oras-s", "Pokémon Saphir Alpha", GameVersion.AS, 4096, 2, Wild, Soft, Gift, Masuda5, Horde, ChainFishing),
        G("x", "Pokémon X", GameVersion.X, 4096, 2, Wild, Soft, Gift, Masuda5, Horde, FriendSafari, ChainFishing),
        G("y", "Pokémon Y", GameVersion.Y, 4096, 2, Wild, Soft, Gift, Masuda5, Horde, FriendSafari, ChainFishing),
        G("black2", "Pokémon Noire 2", GameVersion.B2, 8192, 2, Wild, Soft, Masuda5),
        G("white2", "Pokémon Blanche 2", GameVersion.W2, 8192, 2, Wild, Soft, Masuda5),
        G("black", "Pokémon Noire", GameVersion.B, 8192, 0, Wild, Soft, Masuda5),
        G("white", "Pokémon Blanche", GameVersion.W, 8192, 0, Wild, Soft, Masuda5),
        G("heartgold", "Pokémon HeartGold", GameVersion.HG, 8192, 0, Wild, Soft, Masuda4),
        G("soulsilver", "Pokémon SoulSilver", GameVersion.SS, 8192, 0, Wild, Soft, Masuda4),
        G("platinum", "Pokémon Platine", GameVersion.Pt, 8192, 0, Wild, Soft, Masuda4, RadarGen4),
        G("diamond", "Pokémon Diamant", GameVersion.D, 8192, 0, Wild, Soft, Masuda4, RadarGen4),
        G("pearl", "Pokémon Perle", GameVersion.P, 8192, 0, Wild, Soft, Masuda4, RadarGen4),
        G("firered", "Pokémon Rouge Feu", GameVersion.FR, 8192, 0, Wild, Soft),
        G("leafgreen", "Pokémon Vert Feuille", GameVersion.LG, 8192, 0, Wild, Soft),
        G("emerald", "Pokémon Émeraude", GameVersion.E, 8192, 0, Wild, Soft),
        G("ruby", "Pokémon Rubis", GameVersion.R, 8192, 0, Wild, Soft),
        G("sapphire", "Pokémon Saphir", GameVersion.S, 8192, 0, Wild, Soft),
        // First generation: no shiny exists in the games themselves, it is the DVs that would make one in generation 2 (see the DV calculator).
        G("red", "Pokémon Rouge", GameVersion.RD, 8192, 0, Soft, Gift, Fishing),
        G("green", "Pokémon Vert", GameVersion.GN, 8192, 0, Soft, Gift, Fishing),
        G("blue", "Pokémon Bleu", GameVersion.BU, 8192, 0, Soft, Gift, Fishing),
        G("yellow", "Pokémon Jaune", GameVersion.YW, 8192, 0, Soft, Gift, Fishing),
        new HuntGame("go", "Pokémon GO", GameVersion.GO, 4096, false, 0, [GoCatch], true),
        G("crystal", "Pokémon Cristal", GameVersion.C, 8192, 0, Wild, Soft, BreedingShinyParent),
        G("gold", "Pokémon Or", GameVersion.GD, 8192, 0, Wild, Soft, BreedingShinyParent),
        G("silver", "Pokémon Argent", GameVersion.SI, 8192, 0, Wild, Soft, BreedingShinyParent),
    ];

    public static HuntGame? Game(string id) => Games.FirstOrDefault(g => g.Id == id);

    public static HuntMethod? Method(HuntGame game, string id) => game.Methods.FirstOrDefault(m => m.Id == id);

    /// <summary>The settings that matter for a method in a game: the charm and its option groups.</summary>
    public static IReadOnlyList<HuntOptionGroup> OptionsOf(HuntMethod method) =>
        [.. (method.Options ?? []).Select(GroupFor).Where(g => g.AutoRolls is null)];

    /// <summary>True when the odds of the method grow with the encounter count (a chain, a combo, an outbreak).</summary>
    public static bool Grows(HuntMethod method) => (method.Options ?? []).Any(id => GroupFor(id).AutoRolls is not null);

    // ── Odds ─────────────────────────────────────────────────────────────────

    public static OddsResult Compute(HuntGame game, HuntMethod method, bool charm, IReadOnlyDictionary<string, int> choices, int encounters = 0)
    {
        var withCharm = charm && game.HasCharm && method.CharmApplies;
        if (method.FixedOdds is { } published)
        {
            var odds = withCharm && method.FixedOddsCharm is { } better ? better : published;
            var text = $"1/{Math.Round(odds)}";
            return new OddsResult(text, 0, 0, text, true, 1 / odds);
        }

        var charmRolls = withCharm ? method.CharmRolls ?? game.CharmRolls : 0;
        var methodRolls = method.Rolls;
        foreach (var id in method.Options ?? [])
        {
            var group = GroupFor(id);
            if (group.AutoRolls is { } auto) { methodRolls += auto(Math.Max(0, encounters)); continue; }
            var index = Math.Clamp(choices.GetValueOrDefault(id), 0, group.Choices.Length - 1);
            methodRolls += group.Choices[index].Rolls;
        }

        var rolls = (1 + charmRolls + methodRolls) * method.Multiplier;
        // Every roll is its own 1-in-N chance: the chance that at least one succeeds (PokeTools does the same).
        var probability = 1.0 - Math.Pow(1.0 - 1.0 / game.Denominator, rolls);
        // With a multiplier (hordes) the extra rolls are shown as the method's own.
        var shownMethodRolls = rolls - 1 - charmRolls;
        return new OddsResult($"1/{game.Denominator}", charmRolls, shownMethodRolls, $"1/{Math.Round(1 / probability)}", false, probability);
    }

    /// <summary>Chance of having found the shiny after this many encounters, in percent.</summary>
    public static double ChanceAfter(double probability, int encounters) =>
        encounters <= 0 ? 0 : (1 - Math.Pow(1 - probability, encounters)) * 100;

    /// <summary>Chance (in percent) of having found the shiny after this many encounters, with the odds growing as the chain, combo or outbreak count grows.</summary>
    public static double ChanceAfter(HuntGame game, HuntMethod method, bool charm, IReadOnlyDictionary<string, int> choices, int encounters)
    {
        if (!Grows(method)) return ChanceAfter(Compute(game, method, charm, choices).Probability, encounters);
        var miss = 1.0;
        for (var i = 0; i < encounters; i++) miss *= 1 - Compute(game, method, charm, choices, i).Probability;
        return (1 - miss) * 100;
    }

    /// <summary>Encounters needed to reach a chance (percent), following the growing odds of a chain.</summary>
    public static int EncountersFor(HuntGame game, HuntMethod method, bool charm, IReadOnlyDictionary<string, int> choices, double percent)
    {
        if (!Grows(method)) return EncountersFor(Compute(game, method, charm, choices).Probability, percent);
        var miss = 1.0;
        for (var i = 0; i < 2_000_000; i++)
        {
            miss *= 1 - Compute(game, method, charm, choices, i).Probability;
            if ((1 - miss) * 100 >= percent) return i + 1;
        }
        return 2_000_000;
    }

    /// <summary>Encounters needed to reach a given chance (in percent) of having found the shiny.</summary>
    public static int EncountersFor(double probability, double percent)
    {
        if (probability <= 0 || probability >= 1) return 1;
        return (int)Math.Ceiling(Math.Log(1 - percent / 100.0) / Math.Log(1 - probability));
    }
}
