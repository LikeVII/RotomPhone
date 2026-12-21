using PKForge.Domain;

namespace PKForge.App.Services;

/// <summary>
/// The automatic counter: reads the camera, looks for the keywords and adds an encounter to the hunt.
/// The camera and the floating window live in <see cref="AutoCounterService"/>; this part is the same on any platform.
/// </summary>
public static class AutoCounter
{
    private static readonly EncounterGate Gate = new();

    /// <summary>The last text the camera read, for the screen and the floating window.</summary>
    public static string LastText { get; private set; } = "";

    /// <summary>Raised on the main thread when the hunt's count changed.</summary>
    public static event Action? Counted;

    /// <summary>Feeds one reading of the screen. Returns true when it was a new encounter.</summary>
    public static bool Read(string text)
    {
        LastText = text;
        if (HuntId is not { } id) return false;
        var seen = KeywordMatcher.ContainsAny(text, AutoCounterSettings.KeywordsOf(id));
        if (!Gate.Observe(seen, DateTime.UtcNow)) return false;
        Add(1);
        return true;
    }

    public static Guid? HuntId => AutoCounterSettings.HuntId;

    private static ShinyStore? Store => IPlatformApplication.Current?.Services.GetService<ShinyStore>();

    public static Hunt? Hunt => Store?.Hunts.FirstOrDefault(h => h.Id == HuntId);

    /// <summary>Adds (or, with a negative number, removes) encounters, as a tap on the counter would.</summary>
    public static void Add(int times)
    {
        if (Hunt is not { } hunt || Store is not { } store) return;
        hunt.Settle();
        hunt.SessionMs = 0;
        hunt.Encounters = Math.Max(0, hunt.Encounters + times * Math.Max(1, hunt.Increment));
        store.Save();
        MainThread.BeginInvokeOnMainThread(() => Counted?.Invoke());
    }
}
