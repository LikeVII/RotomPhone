using PKHeX.Core;

namespace PKForge.Engine;

/// <summary>What a Pokéwalker walk does to the Pokémon that took it (Bulbapedia): experience equal to the steps, at most one level, and +1 friendship after 5000 steps.</summary>
public static class WalkerGrowth
{
    public sealed record Outcome(byte[] Data, int ExpGained, int NewLevel, bool LeveledUp, bool FriendshipRaised);

    /// <summary>Returns the Pokémon's bytes with the walk applied, or null when the bytes cannot be read.</summary>
    public static Outcome? Apply(byte[] data, string? format, long steps)
    {
        var pk = EntityBytes.Parse(data, format);
        if (pk is null || pk.Species == 0 || pk.IsEgg || steps <= 0) return null;
        var level = pk.CurrentLevel;
        var gained = 0;
        var leveled = false;
        if (level < 100)
        {
            var growth = pk.PersonalInfo.EXPGrowth;
            var next = Experience.GetEXP((byte)(level + 1), growth);
            // The excess beyond one level is thrown away, as in the game.
            var target = (uint)Math.Min((long)pk.EXP + steps, next);
            gained = (int)(target - pk.EXP);
            if (gained > 0)
            {
                pk.EXP = target;
                leveled = pk.CurrentLevel > level;
                pk.Stat_Level = pk.CurrentLevel;
                if (pk.PartyStatsPresent) pk.ResetPartyStats();
            }
        }
        var friendship = false;
        if (steps >= 5000 && pk.CurrentFriendship < 255)
        {
            pk.CurrentFriendship += 1;
            friendship = true;
        }
        var result = new byte[pk.SIZE_PARTY];
        pk.WriteDecryptedDataParty(result);
        return new Outcome(result, gained, pk.CurrentLevel, leveled, friendship);
    }
}
