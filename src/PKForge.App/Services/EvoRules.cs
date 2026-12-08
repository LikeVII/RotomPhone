namespace PKForge.App.Services;

/// <summary>
/// Evolution methods that are not the same in every game. The list from PokeAPI has no game in it, so the known changes are kept here
/// (Moss Rock became the Leaf Stone in Sword and Shield, and so on).
/// </summary>
public static class EvoRules
{
    private static readonly Dictionary<string, int> Generation = new()
    {
        ["red"] = 1, ["blue"] = 1, ["yellow"] = 1, ["gold"] = 2, ["silver"] = 2, ["crystal"] = 2,
        ["ruby"] = 3, ["sapphire"] = 3, ["emerald"] = 3, ["firered"] = 3, ["leafgreen"] = 3,
        ["diamond"] = 4, ["pearl"] = 4, ["platinum"] = 4, ["heartgold"] = 4, ["soulsilver"] = 4,
        ["brilliant-diamond"] = 4, ["shining-pearl"] = 4,
        ["black"] = 5, ["white"] = 5, ["black-2"] = 5, ["white-2"] = 5,
        ["x"] = 6, ["y"] = 6, ["omega-ruby"] = 6, ["alpha-sapphire"] = 6,
        ["sun"] = 7, ["moon"] = 7, ["ultra-sun"] = 7, ["ultra-moon"] = 7, ["lets-go-pikachu"] = 7, ["lets-go-eevee"] = 7,
        ["sword"] = 8, ["shield"] = 8, ["legends-arceus"] = 8, ["scarlet"] = 9, ["violet"] = 9, ["legends-za"] = 9,
    };

    /// <summary>The evolution condition to show for a species in the chosen game; the usual one when nothing is different.</summary>
    public static string For(int species, string? version, string usual)
    {
        if (version is null || !Generation.TryGetValue(version, out var gen)) return usual;
        switch (species)
        {
            case 470: return gen >= 8 ? "Pierre Plante" : "Niveau près d'un Rocher Mousse";
            case 471: return gen >= 8 ? "Pierre Glace" : "Niveau près d'un Rocher Glace";
            case 462 or 476 or 738: return gen >= 8 ? "Pierre Foudre" : "Niveau dans un champ magnétique";
            case 740:
                if (gen >= 9) return "Pierre Glace";
                return gen == 7 ? "Niveau au Mont Lanakila" : usual;
            case 700: return gen >= 8 ? "Bonheur + capacité Fée" : gen >= 6 ? "Affection + capacité Fée" : usual;
            case 350: return gen <= 4 ? "Beauté élevée" : "Échange avec Bel'Écaille";
            case 706: return gen >= 8 ? "N. 50 sous la pluie" : "N. 50 sous la pluie ou le brouillard";
            case 904: return version == "legends-arceus" ? "Utiliser Barrage Barbelé 20 fois (style fort)" : "Niveau en connaissant Barrage Barbelé";
            case 979: return gen >= 9 ? "Utiliser Rage Poing 20 fois" : usual;
            case 899: return version == "legends-arceus" ? "Utiliser Bélier Psy 20 fois (style noble)" : usual;
            default: return usual;
        }
    }
}
