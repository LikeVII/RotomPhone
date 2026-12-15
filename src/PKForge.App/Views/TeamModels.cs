using System.Text;
using System.Text.Json;
using PKHeX.Core;
using PKForge.App.Services;
using PKForge.Domain;

namespace PKForge.App.Views;

/// <summary>One move of a team Pokémon: its id and type (-1 when the type is not known).</summary>
public static class TeamModelsHelp
{
    private static IPersonalInfo? Info(int species)
    {
        if (species < 1) return null;
        IPersonalTable[] tables = [PersonalTable.SV, PersonalTable.ZA, PersonalTable.SWSH, PersonalTable.LA, PersonalTable.USUM];
        foreach (var table in tables)
            if (table.IsPresentInGame((ushort)species, 0)) return table.GetFormEntry((ushort)species, 0);
        return null;
    }

    /// <summary>True when the species comes in both genders (so the gender icon can be flipped).</summary>
    public static bool IsDualGender(int species) => Info(species) is { Genderless: false, OnlyMale: false, OnlyFemale: false };

    /// <summary>A gender for a new team Pokémon: the only one it has, or drawn at random by the species' own ratio (0 male, 1 female, 2 none).</summary>
    public static int RandomGender(int species)
    {
        var info = Info(species);
        if (info is null || info.Genderless) return 2;
        if (info.OnlyMale) return 0;
        if (info.OnlyFemale) return 1;
        return Random.Shared.Next(256) < info.Gender ? 1 : 0;
    }

    /// <summary>The type (0-17) of a move in the current games, or -1.</summary>
    public static int MoveType(int id) => id > 0 && id <= ushort.MaxValue ? PKHeX.Core.MoveInfo.GetType((ushort)id, EntityContext.Gen9) : -1;
}

/// <summary>Where a picture sits in the team frame: X and Y (0-1, the bottom centre of the picture; X below 0 = not moved yet), size factor and drawing order.</summary>
public sealed class Placement
{
    public float X { get; set; } = -1f;
    public float Y { get; set; } = -1f;
    public float S { get; set; } = 1f;
    public int Z { get; set; }
    /// <summary>Turn in degrees, clockwise.</summary>
    public float R { get; set; }
    public bool Flip { get; set; }
}

public sealed class TeamMove
{
    public int Id { get; set; }
    public int Type { get; set; } = -1;
}

/// <summary>A Pokémon of a team, copied (not linked) from a box Pokémon: the team keeps what it was when it was added.</summary>
public sealed class TeamMember
{
    public int Species { get; set; }
    public int Form { get; set; }
    public bool Shiny { get; set; }
    /// <summary>The Pokédex picture id of the form (0 = the species itself).</summary>
    public int ArtId { get; set; }
    public int Gender { get; set; } = 2;
    public string Nickname { get; set; } = "";
    public int Nature { get; set; } = -1;
    public int Ability { get; set; }
    public int Item { get; set; }
    public List<int> Types { get; set; } = [];
    public List<TeamMove> Moves { get; set; } = [];
    public int[] Evs { get; set; } = new int[6];
    public int[] Ivs { get; set; } = [31, 31, 31, 31, 31, 31];

    public Placement Place { get; set; } = new();

    public SpriteLook Look => new(Species, Form, Shiny, default);

    public static TeamMember From(MonSummary s) => new()
    {
        Species = s.Species,
        Form = s.Form,
        Shiny = s.IsShiny,
        Gender = s.Gender,
        Nickname = s.Nickname ?? "",
        Nature = s.Nature ?? -1,
        Ability = s.Ability ?? 0,
        Item = s.HeldItem,
        Types = s.Types.ToList(),
        Moves = s.Moves.Where(m => m.Id > 0).Take(4).Select(m => new TeamMove { Id = m.Id, Type = m.Type }).ToList(),
        Evs = s.EVs.Take(6).Concat(new int[6]).Take(6).ToArray(),
        Ivs = s.IVs.Take(6).Concat(new[] { 31, 31, 31, 31, 31, 31 }).Take(6).ToArray(),
    };
}

public sealed class TeamData
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Nouvelle équipe";
    /// <summary>The picture behind the team (kanto, johto_og...), empty until one is chosen.</summary>
    public string Frame { get; set; } = "";
    /// <summary>The trainer standing in the frame (empty = none).</summary>
    public string Trainer { get; set; } = "";
    public Placement TrainerPlace { get; set; } = new();
    /// <summary>The game logo in the frame (empty = none) and where it sits.</summary>
    public string Logo { get; set; } = "";
    public Placement LogoPlace { get; set; } = new();
    public List<TeamMember?> Members { get; set; } = [null, null, null, null, null, null];

    public TeamData Clone() => JsonSerializer.Deserialize<TeamData>(JsonSerializer.Serialize(this))!;
    public string Snapshot() => JsonSerializer.Serialize(this);
}

/// <summary>The saved teams, kept as text in the app preferences.</summary>
public static class TeamStore
{
    private const string Key = "rotom_teams_v2";

    public static List<TeamData> Load()
    {
        try
        {
            var text = Preferences.Default.Get(Key, "");
            if (string.IsNullOrWhiteSpace(text)) return [];
            var list = JsonSerializer.Deserialize<List<TeamData>>(text) ?? [];
            foreach (var team in list)
            {
                while (team.Members.Count < 6) team.Members.Add(null);
                if (team.Members.Count > 6) team.Members.RemoveRange(6, team.Members.Count - 6);
            }
            return list;
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static void Save(IReadOnlyList<TeamData> teams)
    {
        try { Preferences.Default.Set(Key, JsonSerializer.Serialize(teams)); }
        catch (Exception) { /* the teams are just not remembered */ }
    }

    public static readonly (string Id, string Label)[] Trainers =
    [
        ("letsgo_boy", "Let's Go – garçon"),
        ("letsgo_girl_1", "Let's Go – fille 1"),
        ("alola_girl", "Alola – fille"),
        ("kalos_girl", "Kalos – fille"),
        ("unys2_girl", "Unys 2 – fille"),
        ("unys_girl", "Unys – fille"),
        ("sinnoh_girl_1", "Sinnoh – fille 1"),
        ("sinnoh_girl_2", "Sinnoh – fille 2"),
        ("jumping_boy", "Garçon sauteur"),
        ("alola_boy", "Alola – garçon"),
        ("kalos_boy", "Kalos – garçon"),
        ("unys2_boy", "Unys 2 – garçon"),
        ("unys_boy", "Unys – garçon"),
        ("sinnoh_boy_1", "Sinnoh – garçon 1"),
        ("sinnoh_boy_2", "Sinnoh – garçon 2"),
        ("hoenn_girl_1", "Hoenn – fille 1"),
        ("hoenn_girl_2", "Hoenn – fille 2"),
        ("hoenn_girl_3", "Hoenn – fille 3"),
        ("1", "Kanto – Red (Jaune)"),
        ("johto_girl_hgss", "Johto – fille (HGSS)"),
        ("kanto_red", "Kanto – Red (RFVF)"),
        ("johto_crystal", "Johto – Cristal"),
        ("kanto_girl", "Kanto – fille (RFVF)"),
        ("hoenn_boy_1", "Hoenn – garçon 1"),
        ("hoenn_boy_2", "Hoenn – garçon 2"),
        ("hoenn_boy_3", "Hoenn – garçon 3"),
        ("johto_boy_hgss", "Johto – garçon (HGSS)"),
        ("johto_boy_1", "Johto – garçon 1"),
        ("johto_boy_2", "Johto – garçon 2"),
        ("paldea_girl_1", "Paldea – fille 1"),
        ("girl_green", "Fille (veste verte)"),
        ("paldea_girl_2", "Paldea – fille 2"),
        ("hisui_girl", "Hisui – fille"),
        ("galar_girl", "Galar – fille"),
        ("letsgo_girl_2", "Let's Go – fille 2 (Évoli)"),
        ("galar_boy", "Galar – garçon"),
        ("boy_green", "Garçon (veste verte)"),
        ("paldea_boy", "Paldea – garçon"),
        ("hisui_boy", "Hisui – garçon"),
        ("boy_red", "Dresseur (pull rouge)"),
    ];

    /// <summary>The frames that exist as pictures, in the order the choice list shows them.</summary>
    public static readonly (string Id, string Label)[] Logos =
    [
        ("pokemon_rubis_omega", "Rubis Oméga"), ("pokemon_saphir_alpha", "Saphir Alpha"), ("pokemon_x", "X"), ("pokemon_y", "Y"),
        ("pokemon_soleil", "Soleil"), ("pokemon_lune", "Lune"), ("pokemon_ultra_soleil", "Ultra-Soleil"), ("pokemon_ultra_lune", "Ultra-Lune"),
        ("pokemon_let_s_go_pikachu", "Let's Go Pikachu"), ("pokemon_let_s_go_evoli", "Let's Go Évoli"),
        ("pokemon_epee", "Épée"), ("pokemon_bouclier", "Bouclier"), ("les_terres_enneigees_de_la_couronne", "Terres enneigées de la Couronne"),
        ("pokemon_diamant_etincelant", "Diamant Étincelant"), ("pokemon_perle_scintillante", "Perle Scintillante"), ("legendes_pokemon_arceus", "Légendes Arceus"),
        ("pokemon_ecarlate", "Écarlate"), ("pokemon_violet", "Violet"), ("le_disque_indigo", "Le Disque Indigo"), ("le_masque_turquoise", "Le Masque Turquoise"),
        ("legendes_pokemon_z_a", "Légendes Z-A"), ("mega_dimension", "Méga-Dimension"),
        ("pokemon_noir", "Noir"), ("pokemon_blanc", "Blanc"), ("pokemon_noir_2", "Noir 2"), ("pokemon_blanc_2", "Blanc 2"),
        ("pokemon_version_or_heartgold", "Or HeartGold"), ("pokemon_version_argent_soulsilver", "Argent SoulSilver"),
        ("pokemon_platine_logo", "Platine"), ("pokemon_vagues", "Vagues"), ("pokemon_vents", "Vents"),
    ];

    public static readonly (string Id, string Label)[] Frames =
    [
        ("kanto", "Kanto (Let's Go)"), ("kanto_og", "Kanto (Rouge/Bleu)"), ("kanto_remake", "Kanto (Rouge Feu/Vert Feuille)"),
        ("johto", "Johto"), ("johto_og", "Johto (Or/Argent)"), ("johto_remake", "Johto (HGSS)"),
        ("hoenn", "Hoenn"), ("hoenn_og", "Hoenn (Rubis/Saphir)"), ("sinnoh", "Sinnoh"), ("sinnoh_og", "Sinnoh (Diamant/Perle)"),
        ("unys", "Unys"), ("kalos", "Kalos"), ("illumis", "Illumis"), ("alola", "Alola"), ("alola_og", "Alola (Soleil/Lune)"),
        ("galar", "Galar"), ("paldea", "Paldea"),
    ];
}

/// <summary>Pokémon Showdown text: export a team, read one back.</summary>
public static class TeamShowdown
{
    private static readonly string[] StatNames = ["HP", "Atk", "Def", "SpA", "SpD", "Spe"];
    private static GameStrings En => GameInfo.GetStrings("en");

    public static string Export(TeamData team)
    {
        var en = En;
        var text = new StringBuilder();
        foreach (var m in team.Members.Where(x => x is not null).Cast<TeamMember>())
        {
            var species = Name(en.specieslist, m.Species);
            text.Append(m.Nickname.Length > 0 && m.Nickname != species ? $"{m.Nickname} ({species})" : species);
            if (m.Gender == 0) text.Append(" (M)");
            else if (m.Gender == 1) text.Append(" (F)");
            if (m.Item > 0) text.Append(" @ ").Append(Name(en.itemlist, m.Item));
            text.AppendLine();
            if (m.Ability > 0) text.AppendLine($"Ability: {Name(en.abilitylist, m.Ability)}");
            if (m.Shiny) text.AppendLine("Shiny: Yes");
            var evs = Parts(m.Evs, 0);
            if (evs.Length > 0) text.AppendLine($"EVs: {evs}");
            if (m.Nature >= 0) text.AppendLine($"{Name(en.natures, m.Nature)} Nature");
            var ivs = Parts(m.Ivs, 31);
            if (ivs.Length > 0) text.AppendLine($"IVs: {ivs}");
            foreach (var move in m.Moves) text.AppendLine($"- {Name(en.movelist, move.Id)}");
            text.AppendLine();
        }
        return text.ToString().TrimEnd();
    }

    private static string Name(string[] list, int index) => index >= 0 && index < list.Length ? list[index] : "";

    private static string Parts(int[] values, int skip) =>
        string.Join(" / ", values.Select((v, i) => (v, i)).Where(x => x.v != skip).Select(x => $"{x.v} {StatNames[x.i]}"));

    /// <summary>Reads up to six Pokémon from Showdown text. Returns how many were read.</summary>
    public static int Import(string text, TeamData team)
    {
        var en = En;
        var blocks = text.Replace("\r", "").Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var read = 0;
        foreach (var block in blocks)
        {
            if (read >= 6) break;
            var member = ParseBlock(block, en);
            if (member is null) continue;
            team.Members[read++] = member;
        }
        return read;
    }

    private static TeamMember? ParseBlock(string block, GameStrings en)
    {
        var lines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0) return null;
        var first = lines[0];
        string? item = null;
        var at = first.IndexOf(" @ ", StringComparison.Ordinal);
        if (at >= 0) { item = first[(at + 3)..].Trim(); first = first[..at]; }
        var member = new TeamMember();
        if (first.EndsWith(" (M)", StringComparison.Ordinal)) { member.Gender = 0; first = first[..^4]; }
        else if (first.EndsWith(" (F)", StringComparison.Ordinal)) { member.Gender = 1; first = first[..^4]; }
        string speciesText = first.Trim();
        var open = first.LastIndexOf('(');
        if (open > 0 && first.EndsWith(')'))
        {
            var inside = first[(open + 1)..^1];
            if (Find(en.specieslist, inside) > 0) { member.Nickname = first[..open].Trim(); speciesText = inside; }
        }
        member.Species = Find(en.specieslist, speciesText);
        if (member.Species <= 0) return null;
        if (member.Gender == 2) member.Gender = TeamModelsHelp.RandomGender(member.Species);
        if (member.Species <= DexCatalog.All.Count)
        {
            var line = DexCatalog.All[member.Species - 1];
            member.Types = line.Type1 == line.Type2 ? [line.Type1] : [line.Type1, line.Type2];
        }
        if (item is not null) member.Item = Math.Max(0, Find(en.itemlist, item));
        foreach (var line in lines.Skip(1))
        {
            if (line.StartsWith("Ability:", StringComparison.OrdinalIgnoreCase)) member.Ability = Math.Max(0, Find(en.abilitylist, line[8..].Trim()));
            else if (line.StartsWith("Shiny:", StringComparison.OrdinalIgnoreCase)) member.Shiny = line.Contains("Yes", StringComparison.OrdinalIgnoreCase);
            else if (line.StartsWith("EVs:", StringComparison.OrdinalIgnoreCase)) ReadStats(line[4..], member.Evs);
            else if (line.StartsWith("IVs:", StringComparison.OrdinalIgnoreCase)) ReadStats(line[4..], member.Ivs);
            else if (line.EndsWith(" Nature", StringComparison.OrdinalIgnoreCase)) member.Nature = Find(en.natures, line[..^7].Trim());
            else if (line.StartsWith('-') && member.Moves.Count < 4)
            {
                var move = Find(en.movelist, line[1..].Trim());
                if (move > 0) member.Moves.Add(new TeamMove { Id = move, Type = TeamModelsHelp.MoveType(move) });
            }
        }
        return member;
    }

    private static void ReadStats(string text, int[] target)
    {
        foreach (var part in text.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pieces = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (pieces.Length != 2 || !int.TryParse(pieces[0], out var value)) continue;
            var index = Array.FindIndex(StatNames, s => s.Equals(pieces[1], StringComparison.OrdinalIgnoreCase));
            if (index >= 0) target[index] = value;
        }
    }

    /// <summary>The index of a name in a list (ignoring case), or -1.</summary>
    public static int Find(string[] list, string name)
    {
        for (var i = 0; i < list.Length; i++)
            if (list[i].Length > 0 && list[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}
