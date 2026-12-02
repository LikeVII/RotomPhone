using PKHeX.Core;

namespace PKForge.App.Services;

/// <summary>One line of the national Pokédex: its number, names, types (PKHeX order 0-17), generation, base stats and abilities.</summary>
public sealed record DexLine(int Number, string NameFr, string NameEn, int Type1, int Type2, int Generation, int[] Stats, int[] Abilities, int Hidden)
{
    public int Total => Stats.Sum();
}

/// <summary>The national Pokédex, built once from PKHeX's own tables (offline): species 1 to 1025.</summary>
public static class DexCatalog
{
    public const int Last = 1025;

    private static readonly Lazy<IReadOnlyList<DexLine>> Lines = new(Build);

    public static IReadOnlyList<DexLine> All => Lines.Value;

    public static int GenerationOf(int species) => species switch
    {
        <= 151 => 1, <= 251 => 2, <= 386 => 3, <= 493 => 4, <= 649 => 5, <= 721 => 6, <= 809 => 7, <= 898 => 8, <= 905 => 10, _ => 9,
    };

    private static IReadOnlyList<DexLine> Build()
    {
        var fr = GameInfo.GetStrings("fr");
        var en = GameInfo.GetStrings("en");
        IPersonalTable[] tables = [PersonalTable.SV, PersonalTable.ZA, PersonalTable.SWSH, PersonalTable.LA, PersonalTable.USUM];
        var list = new List<DexLine>(Last);
        for (var species = 1; species <= Last; species++)
        {
            try
            {
                var info = tables.Select(t => t.IsPresentInGame((ushort)species, 0) ? t.GetFormEntry((ushort)species, 0) : null).FirstOrDefault(i => i is not null)
                    ?? PersonalTable.SV.GetFormEntry((ushort)species, 0);
                var abilities = new List<int>();
                var hidden = 0;
                if (info is IPersonalAbility pa)
                {
                    for (var i = 0; i < pa.AbilityCount; i++)
                    {
                        var ability = pa.GetAbilityAtIndex(i);
                        if (ability <= 0) continue;
                        if (i < 2 && !abilities.Contains(ability)) abilities.Add(ability);
                        else if (i == 2 && !abilities.Contains(ability)) hidden = ability;
                    }
                }
                if (hidden > 0) abilities.Add(hidden);
                list.Add(new DexLine(species, fr.specieslist[species], en.specieslist[species], info.Type1, info.Type2, GenerationOf(species),
                    [info.HP, info.ATK, info.DEF, info.SPA, info.SPD, info.SPE], [.. abilities], hidden));
            }
            catch (Exception error)
            {
                AppLog.Warn("dex", $"Species {species} could not be read: {error.Message}");
            }
        }
        return list;
    }
}
