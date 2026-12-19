using System.Runtime.InteropServices;

namespace PKForge.App.Services;

/// <summary>The Pokéwalker firmware (native/pokewalker, built as libpokewalker.so) behind a small C# door.</summary>
internal static class PokewalkerCore
{
    public const int Width = 96, Height = 64;
    public const byte Center = 2, Left = 4, Right = 8;

    [DllImport("pokewalker")] private static extern int pwa_start(string folder);
    [DllImport("pokewalker")] private static extern ulong pwa_tick();
    [DllImport("pokewalker")] private static extern void pwa_credit_steps(uint steps);
    [DllImport("pokewalker")] private static extern void pwa_set_button(byte button, int down);
    [DllImport("pokewalker")] private static extern int pwa_frame([In, Out] byte[] output, out byte flags, out byte contrast);
    [DllImport("pokewalker")] private static extern int pwa_flush();
    [DllImport("pokewalker")] private static extern uint pwa_total_steps();
    [DllImport("pokewalker")] private static extern uint pwa_watts();

    [DllImport("pokewalker")] private static extern int pwa_virtual_send(uint trainerId, byte gameVersion, byte[]? ui, byte[]? course, byte[]? record);
    [DllImport("pokewalker")] private static extern int pwa_virtual_return(uint trainerId, byte gameVersion);
    [DllImport("pokewalker")] private static extern void pwa_virtual_cancel();
    [DllImport("pokewalker")] private static extern int pwa_virtual_result();
    [DllImport("pokewalker")] private static extern int pwa_found([In, Out] ushort[] pokemon, [In, Out] ushort[] items, [In, Out] byte[] levels);
    [DllImport("pokewalker")] private static extern int pwa_virtual_update(uint trainerId, byte version, byte[]? ui, byte[]? course, byte[]? record);
    [DllImport("pokewalker")] private static extern int pwa_registered();
    [DllImport("pokewalker")] private static extern int pwa_has_pokemon();

    private static bool _started;
    // The firmware is one single-threaded machine: the engine loop, the screen and the service all go through this lock.
    private static readonly object Gate = new();

    /// <summary>False when the library is not in this build (it is made by the build server with the Android NDK).</summary>
    public static bool Available { get; private set; } = true;

    public static bool Start()
    {
        lock (Gate) return StartLocked();
    }

    private static bool StartLocked()
    {
        if (_started) return true;
        try
        {
            var folder = Path.Combine(FileSystem.AppDataDirectory, "pokewalker");
            Directory.CreateDirectory(folder);
            _started = pwa_start(folder) == 1;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Available = false;
        }
        return _started;
    }

    /// <summary>Forgets everything the walker holds (pairing, Pokémon, steps) and starts it blank again.</summary>
    public static bool Reset()
    {
        lock (Gate) return ResetLocked();
    }

    private static bool ResetLocked()
    {
        if (!_started) return false;
        pwa_virtual_cancel();
        var folder = Path.Combine(FileSystem.AppDataDirectory, "pokewalker");
        foreach (var name in new[] { "eeprom.bin", "runtime.bin", "device.bin" })
        {
            try { File.Delete(Path.Combine(folder, name)); } catch (IOException) { }
        }
        _started = false;
        return StartLocked();
    }

    /// <summary>Runs what the walker owes by now; returns the microseconds until it wants to run again.</summary>
    public static ulong Tick()
    {
        lock (Gate) return _started ? pwa_tick() : 100_000;
    }

    public static void CreditSteps(uint steps)
    {
        if (steps == 0) return;
        lock (Gate)
        {
            if (_started) pwa_credit_steps(steps);
        }
    }

    public static void Button(byte button, bool down)
    {
        lock (Gate)
        {
            if (_started) pwa_set_button(button, down ? 1 : 0);
        }
    }

    /// <summary>The picture when it changed: 96 x 64 values from 0 (light) to 3 (dark).</summary>
    public static bool Frame(byte[] pixels, out bool asleep)
    {
        asleep = false;
        lock (Gate)
        {
            if (!_started || pwa_frame(pixels, out var flags, out _) == 0) return false;
            asleep = (flags & 1) != 0;
            return true;
        }
    }

    public static void Flush()
    {
        lock (Gate)
        {
            if (_started) pwa_flush();
        }
    }

    /// <summary>The virtual console sends a Pokémon on a walk (pairing the walker if it is not yet). Then press the centre button.</summary>
    public static bool ArmSend(byte[] ui, byte[] course)
    {
        lock (Gate)
        {
            if (!_started) return false;
            // A walker that is already paired takes its new Pokémon through an update, as the game does.
            return (pwa_registered() == 1 ? pwa_virtual_update(0x78563412, 8, ui, course, null) : pwa_virtual_send(0x78563412, 8, ui, course, null)) == 1;
        }
    }
    public static bool ArmReturn(uint trainerId)
    {
        lock (Gate) return _started && pwa_virtual_return(trainerId, 8) == 1;
    }
    public static void DisarmSend()
    {
        lock (Gate)
        {
            if (_started) pwa_virtual_cancel();
        }
    }
    /// <summary>15 = the walk started, 0 = nothing yet, 4 = the walker is already paired, other values are refusals.</summary>
    public static int SendResult
    {
        get
        {
            lock (Gate) return _started ? pwa_virtual_result() : 0;
        }
    }
    public static bool Paired
    {
        get
        {
            lock (Gate) return _started && pwa_registered() == 1;
        }
    }
    public static bool HasPokemon
    {
        get
        {
            lock (Gate) return _started && pwa_has_pokemon() == 1;
        }
    }

    public static uint TotalSteps
    {
        get
        {
            lock (Gate) return _started ? pwa_total_steps() : 0;
        }
    }
    public static uint Watts
    {
        get
        {
            lock (Gate) return _started ? pwa_watts() : 0;
        }
    }

    /// <summary>The Pokémon (species and level) and items (item ids) the walk brought home; empty slots are left out.</summary>
    public static (int[] Species, int[] Levels, int[] Items) Found()
    {
        var mons = new ushort[3];
        var items = new ushort[3];
        var levels = new byte[3];
        lock (Gate)
        {
            if (!_started) return ([], [], []);
            pwa_found(mons, items, levels);
        }
        var kept = Enumerable.Range(0, 3).Where(i => mons[i] > 0).ToArray();
        return (kept.Select(i => (int)mons[i]).ToArray(), kept.Select(i => (int)levels[i]).ToArray(), items.Where(i => i > 0).Select(i => (int)i).ToArray());
    }
}
