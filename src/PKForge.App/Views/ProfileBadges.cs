namespace PKForge.App.Views;

/// <summary>What the badge window shows for one badge: its name, who gives it, what it does, and the portrait file of the leader.</summary>
public sealed record BadgeInfo(string Name, string Leader, string Text, string Bonus, string? Portrait);

/// <summary>The names, leaders and effects of the badges, in the order of the profile pictures (gym order).</summary>
public static class ProfileBadges
{
    private static string P(string region, string type) => $"rotomphone/profile/profile_leader_{region}_{type}.png";

    private static readonly BadgeInfo[] Kanto =
    [
        new("Badge Roche", "Pierre · Argenta (Roche)", "Le premier badge de la Ligue de Kanto.", "Rouge/Bleu/Jaune : augmente l’Attaque. Permet d’utiliser Flash.", P("kanto", "rock")),
        new("Badge Cascade", "Ondine · Azuria (Eau)", "Le deuxième badge de la Ligue de Kanto.", "Permet d’utiliser Coupe. Les Pokémon jusqu’au niv. 30 vous obéissent (Rouge Feu/Vert Feuille).", P("kanto", "water")),
        new("Badge Foudre", "Major Bob · Carmin sur Mer (Électrik)", "Le troisième badge de la Ligue de Kanto.", "Rouge/Bleu/Jaune : augmente la Défense. Permet d’utiliser Vol.", P("kanto", "electric")),
        new("Badge Prisme", "Erika · Céladopole (Plante)", "Le quatrième badge de la Ligue de Kanto.", "Permet d’utiliser Force. Obéissance jusqu’au niv. 50.", P("kanto", "grass")),
        new("Badge Âme", "Koga · Parmanie (Poison)", "Le cinquième badge de la Ligue de Kanto.", "Rouge/Bleu/Jaune : augmente la Vitesse. Permet d’utiliser Surf.", P("kanto", "poison")),
        new("Badge Marais", "Morgane · Safrania (Psy)", "Le sixième badge de la Ligue de Kanto.", "Obéissance jusqu’au niv. 70. Permet Éclate-Roc (Rouge Feu/Vert Feuille).", P("kanto", "psy")),
        new("Badge Volcan", "Auguste · Cramois’Île (Feu)", "Le septième badge de la Ligue de Kanto.", "Rouge/Bleu/Jaune : augmente le Spécial. Permet Cascade (Rouge Feu/Vert Feuille).", P("kanto", "fire")),
        new("Badge Terre", "Giovanni · Jadielle (Sol)", "Le huitième badge de la Ligue de Kanto.", "Tous les Pokémon vous obéissent. Permet Escalade (HeartGold/SoulSilver).", P("kanto", "ground")),
    ];

    private static readonly BadgeInfo[] Johto =
    [
        new("Badge Zéphyr", "Albert · Mauville (Vol)", "Le premier badge de la Ligue de Johto.", "Or/Argent/Cristal : augmente l’Attaque. Permet Flash (Éclate-Roc dans HeartGold/SoulSilver).", P("johto", "flying")),
        new("Badge Essaim", "Hector · Écorcia (Insecte)", "Le deuxième badge de la Ligue de Johto.", "Permet d’utiliser Coupe. Obéissance jusqu’au niv. 30 (HeartGold/SoulSilver).", P("johto", "bug")),
        new("Badge Plaine", "Blanche · Doublonville (Normal)", "Le troisième badge de la Ligue de Johto.", "Or/Argent/Cristal : augmente la Vitesse. Permet d’utiliser Force.", P("johto", "normal")),
        new("Badge Brume", "Mortimer · Rosalia (Spectre)", "Le quatrième badge de la Ligue de Johto.", "Permet d’utiliser Surf. Obéissance jusqu’au niv. 50 (HeartGold/SoulSilver).", P("johto", "ghost")),
        new("Badge Choc", "Chuck · Irisia (Combat)", "Le cinquième badge de la Ligue de Johto.", "Permet d’utiliser Vol. Obéissance jusqu’au niv. 60 (HeartGold/SoulSilver).", P("johto", "fighting")),
        new("Badge Minéral", "Jasmine · Oliville (Acier)", "Le sixième badge de la Ligue de Johto.", "Or/Argent/Cristal : augmente la Défense. Obéissance jusqu’au niv. 70 (HeartGold/SoulSilver).", P("johto", "steel")),
        new("Badge Glacier", "Frédo · Acajou (Glace)", "Le septième badge de la Ligue de Johto.", "Or/Argent/Cristal : augmente le Spécial. Permet d’utiliser Remous.", P("johto", "ice")),
        new("Badge Lever", "Sandra · Ébènelle (Dragon)", "Le huitième badge de la Ligue de Johto.", "Tous les Pokémon vous obéissent. Permet d’utiliser Cascade.", P("johto", "dragon")),
    ];

    private static readonly BadgeInfo[] Hoenn =
    [
        new("Badge Roche", "Roxanne · Mérouville (Roche)", "Le premier badge de la Ligue de Hoenn.", "Augmente l’Attaque. Permet d’utiliser Coupe.", P("hoenn", "rock")),
        new("Badge Poing", "Bastien · Myokara (Combat)", "Le deuxième badge de la Ligue de Hoenn.", "Permet d’utiliser Flash. Obéissance jusqu’au niv. 30.", P("hoenn", "fughting")),
        new("Badge Dynamo", "Voltère · Lavandia (Électrik)", "Le troisième badge de la Ligue de Hoenn.", "Augmente la Vitesse. Permet d’utiliser Éclate-Roc.", P("hoenn", "electric")),
        new("Badge Chaleur", "Adriane · Vermilava (Feu)", "Le quatrième badge de la Ligue de Hoenn.", "Permet d’utiliser Force. Obéissance jusqu’au niv. 50.", P("hoenn", "fire")),
        new("Badge Balancier", "Norman · Clémenti-Ville (Normal)", "Le cinquième badge de la Ligue de Hoenn.", "Augmente la Défense. Permet d’utiliser Surf.", P("hoenn", "normal")),
        new("Badge Plume", "Alizée · Cimetronelle (Vol)", "Le sixième badge de la Ligue de Hoenn.", "Permet d’utiliser Vol. Obéissance jusqu’au niv. 70.", P("hoenn", "flying")),
        new("Badge Esprit", "Lévy & Tatia · Algatia (Psy)", "Le septième badge de la Ligue de Hoenn.", "Augmente l’Attaque Spéciale et la Défense Spéciale. Permet d’utiliser Plongée.", P("hoenn", "psychic")),
        new("Badge Pluie", "Marc (Rubis/Saphir) ou Juan (Émeraude) · Atalanopolis (Eau)", "Le huitième badge de la Ligue de Hoenn.", "Tous les Pokémon vous obéissent. Permet d’utiliser Cascade.", P("hoenn", "water")),
    ];

    private static readonly BadgeInfo[] Sinnoh =
    [
        new("Badge Charbon", "Pierrick · Charbourg (Roche)", "Le premier badge de la Ligue de Sinnoh.", "Permet d’utiliser Éclate-Roc.", P("sinnoh", "rock")),
        new("Badge Forêt", "Flo · Vestigion (Plante)", "Le deuxième badge de la Ligue de Sinnoh.", "Permet d’utiliser Coupe. Obéissance jusqu’au niv. 30.", P("sinnoh", "grass")),
        new("Badge Pavé", "Mélina · Voilaroc (Combat)", "Le troisième badge de la Ligue de Sinnoh.", "Permet d’utiliser Vol.", P("sinnoh", "fighting")),
        new("Badge Palustre", "Lovis · Verchamps (Eau)", "Le quatrième badge de la Ligue de Sinnoh.", "Permet Anti-Brume (Surf dans Platine). Obéissance jusqu’au niv. 50.", P("sinnoh", "water")),
        new("Badge Fantôme", "Kiméra · Unionpolis (Spectre)", "Le cinquième badge de la Ligue de Sinnoh.", "Permet Surf (Anti-Brume dans Platine).", P("sinnoh", "ghost")),
        new("Badge Mine", "Charles · Joliberges (Acier)", "Le sixième badge de la Ligue de Sinnoh.", "Permet d’utiliser Force. Obéissance jusqu’au niv. 70.", P("sinnoh", "steel")),
        new("Badge Glaçon", "Gladys · Frimapic (Glace)", "Le septième badge de la Ligue de Sinnoh.", "Permet d’utiliser Escalade.", P("sinnoh", "ice")),
        new("Badge Phare", "Tanguy · Rivamar (Électrik)", "Le huitième badge de la Ligue de Sinnoh.", "Tous les Pokémon vous obéissent. Permet d’utiliser Cascade.", P("sinnoh", "electric")),
    ];

    private static readonly BadgeInfo[] Unys =
    [
        new("Badge Triple", "Noa, Rachid & Armando · Ogoesse (Eau/Plante/Feu)", "Le premier badge d’Unys (Noir/Blanc).", "Permet d’utiliser Coupe. Obéissance jusqu’au niv. 20.", P("unys", "grass_water_fire")),
        new("Badge Basique", "Aloé (N/B) ou Tcheren (N2/B2) · Normal", "Le deuxième badge d’Unys.", "Obéissance jusqu’au niv. 30 (Noir/Blanc) ou 20 (Noir 2/Blanc 2).", P("unys", "normal")),
        new("Badge Élytre", "Artie · Volucité (Insecte)", "Le troisième badge d’Unys.", "Obéissance jusqu’au niv. 40.", P("unys", "bug")),
        new("Badge Volt", "Inezia · Méanville (Électrik)", "Le quatrième badge d’Unys.", "Permet d’utiliser Force. Obéissance jusqu’au niv. 50.", P("unys", "electric")),
        new("Badge Sismique", "Bardane · Port Yoneuve (Sol)", "Le cinquième badge d’Unys.", "Permet d’utiliser Vol. Obéissance jusqu’au niv. 60.", P("unys", "ground")),
        new("Badge Jet", "Carolina · Parsemille (Vol)", "Le sixième badge d’Unys.", "Permet d’utiliser Surf. Obéissance jusqu’au niv. 70.", P("unys", "flying")),
        new("Badge Stalactite", "Zhu · Flocombe (Glace)", "Le septième badge d’Unys (Noir/Blanc).", "Permet d’utiliser Cascade. Obéissance jusqu’au niv. 80.", P("unys", "ice")),
        new("Badge Mythe", "Iris ou Watson · Janusia (Dragon)", "Le dernier badge d’Unys.", "Permet d’utiliser Plongée. Tous les Pokémon vous obéissent.", P("unys", "dragon")),
        new("Badge Toxique", "Strykna · Ondes-sur-Mer (Poison)", "Badge de Noir 2/Blanc 2.", "Obéissance jusqu’au niv. 30.", P("unys", "poison")),
        new("Badge Vague", "Amana · Papeloa (Eau)", "Badge de Noir 2/Blanc 2.", "Tous les Pokémon vous obéissent.", P("unys", "water")),
    ];

    private static readonly BadgeInfo[] Kalos =
    [
        new("Badge Coléoptère", "Violette · Neuvartault (Insecte)", "Le premier badge de la Ligue de Kalos.", "Permet d’utiliser Coupe. Obéissance jusqu’au niv. 30.", P("kalos", "bug")),
        new("Badge Mur", "Lino · Relifac-le-Haut (Roche)", "Le deuxième badge de la Ligue de Kalos.", "Permet d’utiliser Force. Obéissance jusqu’au niv. 40.", P("kalos", "rock")),
        new("Badge Lutte", "Cornélia · Yantreizh (Combat)", "Le troisième badge de la Ligue de Kalos.", "Permet d’utiliser Surf. Obéissance jusqu’au niv. 50.", P("kalos", "fighting")),
        new("Badge Végétal", "Amaro · Port Tempères (Plante)", "Le quatrième badge de la Ligue de Kalos.", "Permet d’utiliser Vol. Obéissance jusqu’au niv. 60.", P("kalos", "grass")),
        new("Badge Tension", "Lem · Illumis (Électrik)", "Le cinquième badge de la Ligue de Kalos.", "Obéissance jusqu’au niv. 70.", P("kalos", "electric")),
        new("Badge Nymphe", "Valériane · Romant-sous-Bois (Fée)", "Le sixième badge de la Ligue de Kalos.", "Obéissance jusqu’au niv. 80.", P("kalos", "fairy")),
        new("Badge Psychisme", "Astera · Flusselles (Psy)", "Le septième badge de la Ligue de Kalos.", "Obéissance jusqu’au niv. 90.", P("kalos", "psychic")),
        new("Badge Iceberg", "Urup · Auffrac-les-Congères (Glace)", "Le huitième badge de la Ligue de Kalos.", "Permet d’utiliser Cascade. Tous les Pokémon vous obéissent.", P("kalos", "ice")),
    ];

    // Galar: the fourth and sixth gyms depend on the game (Sword / Shield).
    private static readonly (string Name, string Leader, string Type, string Obey)[] GalarShared =
    [
        ("Badge Plante", "Percy · Greenbury (Plante)", "grass", "25"),
        ("Badge Eau", "Donna · Skifford (Eau)", "water", "30"),
        ("Badge Feu", "Kabu · Motorby (Feu)", "fire", "35"),
        ("", "", "", "40"),
        ("Badge Fée", "Sally, puis Travis · Corrifey (Fée)", "fairy", "45"),
        ("", "", "", "50"),
        ("Badge Ténèbres", "Peterson, puis Rosemary · Smashings (Ténèbres)", "dark", "55"),
        ("Badge Dragon", "Roy · Kickenham (Dragon)", "dragon", "—"),
    ];

    private static BadgeInfo Galar(int index, bool shield)
    {
        var i = Math.Clamp(index, 0, 7);
        var (name, leader, type, obey) = GalarShared[i];
        if (i == 3) (name, leader, type) = shield ? ("Badge Spectre", "Alistair · Old Chister (Spectre)", "ghost") : ("Badge Combat", "Faïza · Old Chister (Combat)", "fighting");
        if (i == 5) (name, leader, type) = shield ? ("Badge Glace", "Lona · Ludester (Glace)", "ice") : ("Badge Roche", "Chaz · Ludester (Roche)", "rock");
        var game = shield ? "Bouclier" : "Épée";
        var bonus = obey == "—" ? "Tous les Pokémon vous obéissent." : $"Obéissance jusqu’au niv. {obey}.";
        return new(name, leader, $"Le badge n° {i + 1} de la Ligue de Galar ({game}).", bonus, P("galar", type));
    }

    // Alola has no badges: the eighteen Z-Crystals, in the order of the pictures.
    private static readonly (string Fr, string Portrait, string Giver)[] Crystals =
    [
        ("Normal", "normal", "Althéo · Capitaine d’épreuve"), ("Combat", "fighting", "Hala · Kahuna de Mele-Mele"), ("Vol", "flying", "Cristal Z d’Alola"),
        ("Poison", "poison", "Plumeria · Team Skull"), ("Sol", "ground", "Hapu · Kahuna de Poni"), ("Roche", "rock", "Olivia · Kahuna d’Akala"),
        ("Insecte", "bug", "Guzma · Team Skull"), ("Spectre", "ghost", "Margie · Capitaine d’épreuve"), ("Acier", "steel", "Cristal Z d’Alola"),
        ("Feu", "fire", "Kiawe · Capitaine d’épreuve"), ("Eau", "water", "Néphie · Capitaine d’épreuve"), ("Plante", "grass", "Barbara · Capitaine d’épreuve"),
        ("Électrik", "electric", "Chrys · Capitaine d’épreuve"), ("Psy", "", "Cristal Z d’Alola"), ("Glace", "", "Cristal Z d’Alola"),
        ("Dragon", "", "Cristal Z d’Alola"), ("Ténèbres", "dark", "Nanu · Kahuna d’Ula-Ula"), ("Fée", "fairy", "Oléa · Capitaine d’épreuve"),
    ];

    private static readonly string[] Paldea =
    [
        "Insecte|Éra · Sevaro (Insecte)|bug", "Plante|Colza · Cuencia (Plante)|grass", "Électrik|Mashynn · Levalendura (Électrik)|electric",
        "Eau|Kombu · Jarramanca (Eau)|water", "Normal|Okuba · Mezclamora (Normal)|normal", "Spectre|Laïm · Frigao (Spectre)|ghost",
        "Psy|Tully · Alforneira (Psy)|psychic", "Glace|Grusha · Mont Nappé (Glace)|ice",
    ];

    private static readonly string[] StarTypes = ["Ténèbres|dark", "Feu|fire", "Poison|poison", "Fée|fairy", "Combat|fighting"];

    /// <summary>The window's content for a badge. <paramref name="index"/> counts from 0; Galar's Shield circle is passed as shield.</summary>
    public static BadgeInfo? For(string region, int index, bool shield = false)
    {
        switch (region)
        {
            case "kanto": return At(Kanto, index);
            case "johto": return At(Johto, index);
            case "hoenn": return At(Hoenn, index);
            case "sinnoh": return At(Sinnoh, index);
            case "unys": return At(Unys, index);
            case "kalos": return At(Kalos, index);
            case "galar": return Galar(index, shield);
            case "alola":
                if (index < 0 || index >= Crystals.Length) return null;
                var (fr, portrait, giver) = Crystals[index];
                return new($"Cristal Z {fr}", giver, $"Permet de lancer une capacité Z de type {fr} à Alola.", "Remplace les badges : se gagne en relevant les épreuves de l’archipel.", portrait.Length == 0 ? null : P("alola", portrait));
            case "paldea":
                if (index < 8)
                {
                    var parts = Paldea[index].Split('|');
                    return new($"Badge {parts[0]}", parts[1], $"Le badge n° {index + 1} de la Ligue de Paldea.", "Défiez les arènes dans l’ordre de votre choix.", P("paldea", parts[2]));
                }
                if (index < 13) return new($"Badge Titan n° {index - 7}", "Titan de la Voie des Légendes", "Remporté en battant un Pokémon Titan.", "Un des cinq Titans de la Voie des Légendes.", null);
                if (index < 18)
                {
                    var parts = StarTypes[index - 13].Split('|');
                    return new($"Badge Team Star {parts[0]}", $"Boss de la Team Star ({parts[0]})", "Remporté en battant le chef d’un camp de la Team Star.", "Une des cinq bases de la Team Star.", P("paldea", parts[1]));
                }
                return null;
        }
        return null;
    }

    private static BadgeInfo? At(BadgeInfo[] list, int index) => index >= 0 && index < list.Length ? list[index] : null;
}
