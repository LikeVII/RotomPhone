using PKForge.Domain;
using Xunit;

namespace PKForge.Domain.Tests;

public sealed class AutoCounterTests
{
    [Theory]
    [InlineData("Un Pokémon sauvage apparaît !", "pokemon sauvage apparait", true)]
    [InlineData("UN POKEMON SAUVAGE\nAPPARAIT", "Un Pokémon sauvage apparaît", true)]
    [InlineData("Un Pokemon sauvaqe apparait", "Un Pokémon sauvage apparaît", true)]
    [InlineData("Un Pokemon sauvaqe apparait", "Un Pokémon sauvage", true)]
    [InlineData("Attaque Charge", "Un Pokémon sauvage apparaît", false)]
    [InlineData("", "Un Pokémon sauvage", false)]
    [InlineData("Un Pokémon sauvage", "", false)]
    [InlineData("A wild Rattata appeared", "Rattata", true)]
    [InlineData("A wild Raticate appeared", "Rattata", false)]
    public void FindsKeywordsDespiteMisreadLetters(string text, string keyword, bool expected) =>
        Assert.Equal(expected, KeywordMatcher.Contains(text, keyword));

    [Fact]
    public void CountsOnceWhileTheMessageStaysThenAgainAfterItLeaves()
    {
        var gate = new EncounterGate(TimeSpan.FromSeconds(3));
        var t = new DateTime(2026, 1, 1);
        Assert.True(gate.Observe(true, t));
        Assert.False(gate.Observe(true, t.AddSeconds(1)));
        Assert.False(gate.Observe(true, t.AddSeconds(2)));
        Assert.False(gate.Observe(false, t.AddSeconds(3)));
        Assert.False(gate.Observe(true, t.AddSeconds(4)));   // flickers back: still the same encounter
        Assert.False(gate.Observe(false, t.AddSeconds(5)));
        Assert.False(gate.Observe(false, t.AddSeconds(8)));
        Assert.True(gate.Observe(true, t.AddSeconds(9)));
    }
}
