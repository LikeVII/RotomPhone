namespace PKForge.App.Services;

/// <summary>The stamp (pokedex/stamp_*.png) of each game, by PokeAPI version name.</summary>
public static class DexGames
{
    public static readonly IReadOnlyDictionary<string, string> Stamps = new Dictionary<string, string>
    {
        ["red"] = "rouge", ["blue"] = "bleu", ["yellow"] = "jaune", ["gold"] = "or", ["silver"] = "argent", ["crystal"] = "cristal",
        ["ruby"] = "rubis", ["sapphire"] = "saphir", ["emerald"] = "emeraude", ["firered"] = "rouge_feu", ["leafgreen"] = "vert_feuille",
        ["diamond"] = "diamant", ["pearl"] = "perle", ["platinum"] = "platine", ["heartgold"] = "heart_gold", ["soulsilver"] = "soul_silver",
        ["black"] = "noir", ["white"] = "blanc", ["black-2"] = "noir2", ["white-2"] = "blanc2", ["x"] = "x", ["y"] = "y",
        ["omega-ruby"] = "rubis_omega", ["alpha-sapphire"] = "saphir_alpha", ["sun"] = "soleil", ["moon"] = "lune",
        ["ultra-sun"] = "ultra_soleil", ["ultra-moon"] = "ultra_lune", ["lets-go-pikachu"] = "letsgo_pikachu", ["lets-go-eevee"] = "letsgo_evolie",
        ["sword"] = "epee", ["shield"] = "bouclier", ["brilliant-diamond"] = "diamant_etincelant", ["shining-pearl"] = "perle_scintillante",
        ["legends-arceus"] = "legends_arceus", ["scarlet"] = "ecarlate", ["violet"] = "violet", ["legends-za"] = "legends_za",
    };
}
