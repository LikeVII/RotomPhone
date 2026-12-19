using System.Runtime.InteropServices;
using Android.Media;
using PKForge.App.Services;

namespace PKForge.App;

/// <summary>The Pokéwalker's buzzer: reads the note the firmware is playing and makes the square wave. Only sounds while the screen is open.</summary>
internal static class WalkerAudio
{
    private const int Rate = 22050, Chunk = 441; // 20 ms
    [DllImport("pokewalker")] private static extern uint pwa_tone(out byte volume);

    private static Thread? _thread;

    public static void Ensure()
    {
        if (_thread is { IsAlive: true }) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "pokewalker-audio" };
        _thread.Start();
    }

    private static void Run()
    {
        AudioTrack? track = null;
        try
        {
            var attributes = new AudioAttributes.Builder();
            attributes.SetUsage(AudioUsageKind.Game);
            attributes.SetContentType(AudioContentType.Sonification);
            var format = new AudioFormat.Builder();
            format.SetEncoding(Encoding.Pcm16bit);
            format.SetSampleRate(Rate);
            format.SetChannelMask(ChannelOut.Mono);
            var builder = new AudioTrack.Builder();
            builder.SetAudioAttributes(attributes.Build()!);
            builder.SetAudioFormat(format.Build()!);
            builder.SetBufferSizeInBytes(Math.Max(AudioTrack.GetMinBufferSize(Rate, ChannelOut.Mono, Encoding.Pcm16bit), Chunk * 4));
            builder.SetTransferMode(AudioTrackMode.Stream);
            track = builder.Build();
            var samples = new short[Chunk];
            var phase = 0.0;
            var playing = false;
            while (true)
            {
                uint millihz = 0;
                byte volume = 0;
                if (PokewalkerRunner.Interactive && PokewalkerCore.Available)
                {
                    try { millihz = pwa_tone(out volume); }
                    catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return; }
                }
                if (millihz == 0 || volume == 0)
                {
                    if (playing)
                    {
                        track.Pause();
                        track.Flush();
                        playing = false;
                    }
                    Thread.Sleep(8);
                    continue;
                }
                if (!playing)
                {
                    track.Play();
                    playing = true;
                }
                var step = millihz / 1000.0 / Rate;
                var amplitude = volume >= 2 ? 9000 : 3500;
                for (var i = 0; i < samples.Length; i++)
                {
                    samples[i] = (short)(phase < 0.5 ? amplitude : -amplitude);
                    phase += step;
                    if (phase >= 1) phase -= 1;
                }
                track.Write(samples, 0, samples.Length);
            }
        }
        catch (Exception e)
        {
            AppLog.Warn("pokewalker", $"Audio: {e.Message}");
        }
        finally
        {
            track?.Release();
        }
    }
}
