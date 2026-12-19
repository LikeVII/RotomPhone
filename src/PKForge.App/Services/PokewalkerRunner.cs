namespace PKForge.App.Services;

/// <summary>
/// The one loop that makes the Pokéwalker live. It runs on its own thread, so the walker keeps walking when the screen is
/// closed (the foreground service only keeps the app process alive).
/// </summary>
internal static class PokewalkerRunner
{
    private static readonly object Gate = new();
    private static Thread? _thread;
    private static long _lastFlush;

    /// <summary>True while the Pokéwalker screen is open: the loop then runs fast so the picture and the buttons feel alive.</summary>
    public static volatile bool Interactive;

    public static bool Ensure()
    {
        if (!PokewalkerCore.Start()) return false;
#if ANDROID
        WalkerAudio.Ensure();
#endif
        lock (Gate)
        {
            if (_thread is { IsAlive: true }) return true;
            _thread = new Thread(Run) { IsBackground = true, Name = "pokewalker" };
            _thread.Start();
        }
        return true;
    }

    private static void Run()
    {
        _lastFlush = Environment.TickCount64;
        while (true)
        {
            ulong wait;
            try
            {
                wait = PokewalkerCore.Tick();
                if (Environment.TickCount64 - _lastFlush > 60_000)
                {
                    PokewalkerCore.Flush();
                    _lastFlush = Environment.TickCount64;
                }
            }
            catch (Exception e)
            {
                AppLog.Warn("pokewalker", $"Engine loop: {e.Message}");
                wait = 500_000;
            }
            var cap = Interactive ? 25 : 500;
            Thread.Sleep((int)Math.Clamp((long)(wait / 1000), 5, cap));
        }
    }
}
