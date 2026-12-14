namespace PKForge.App.Services;

/// <summary>A two-finger pinch anywhere on the screen, reported by the Android activity (total scale: under 1 pinch in, over 1 spread).</summary>
public static class PinchBus
{
    /// <summary>While the fingers move.</summary>
    public static event Action<float>? Changed;

    /// <summary>When the fingers lift.</summary>
    public static event Action<float>? Ended;

    public static void RaiseChanged(float total) => Changed?.Invoke(total);

    public static void Raise(float total) => Ended?.Invoke(total);
}
