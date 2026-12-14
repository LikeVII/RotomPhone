namespace PKForge.App.Services;

/// <summary>A two-finger pinch anywhere on the screen, reported by the Android activity when the fingers lift (total scale: under 1 pinch in, over 1 spread).</summary>
public static class PinchBus
{
    public static event Action<float>? Ended;

    public static void Raise(float total) => Ended?.Invoke(total);
}
