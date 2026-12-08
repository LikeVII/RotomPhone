using PKHeX.Core;

namespace PKForge.App.Views;

/// <summary>Lets a page opened above the main screen ask it to show Pokémon of the collection (set by the main screen).</summary>
public static class BoxFinder
{
    /// <summary>Shows, in the boxes, the Pokémon that pass the test; the label names what is searched.</summary>
    public static Action<Func<PKM, bool>, string>? InBoxes { get; set; }

    /// <summary>Shows, in the Pokédex, the Pokémon that can have this ability (ability number).</summary>
    public static Action<int>? AbilityInDex { get; set; }
}
