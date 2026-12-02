using Android.Speech.Tts;
using TextToSpeech = Android.Speech.Tts.TextToSpeech;
using Locale = Java.Util.Locale;

namespace PKForge.App.Services;

/// <summary>
/// Reads a text aloud with a French voice, using Android's speech engine directly (the cross-platform helper
/// could not select the French voice and fell back to the default one).
/// </summary>
public sealed class FrenchSpeech : Java.Lang.Object, TextToSpeech.IOnInitListener
{
    private static FrenchSpeech? _shared;
    private readonly TaskCompletionSource<OperationResult> _ready = new();
    private TextToSpeech? _engine;

    public static FrenchSpeech Shared => _shared ??= new FrenchSpeech();

    private FrenchSpeech()
    {
        _engine = new TextToSpeech(Android.App.Application.Context, this);
    }

    public void OnInit(OperationResult status) => _ready.TrySetResult(status);

    /// <summary>Speaks the text and returns when it is finished or cancelled. Returns a message when no French voice could be used.</summary>
    public async Task<string?> SpeakAsync(string text, CancellationToken cancel)
    {
        var status = await _ready.Task.ConfigureAwait(false);
        if (status != OperationResult.Success || _engine is null) return "moteur vocal indisponible";
        var engine = _engine;
        var chosen = SelectVoice(engine);
        if (chosen is not null) engine.SetVoice(chosen);
        else
        {
            var result = engine.SetLanguage(Locale.ForLanguageTag("fr-FR")!);
            if (result is LanguageAvailableResult.MissingData or LanguageAvailableResult.NotSupported)
                return "aucune voix française installée";
        }
        engine.SetSpeechRate(1.0f);
        using var stop = cancel.Register(() => engine.Stop());
        var id = Guid.NewGuid().ToString();
        // Android refuses very long texts in one go: cut at sentence ends.
        var first = true;
        foreach (var part in Cut(text, 3500))
        {
            engine.Speak(part, first ? QueueMode.Flush : QueueMode.Add, null, id);
            first = false;
        }
        await Task.Delay(500, cancel).ConfigureAwait(false);
        while (engine.IsSpeaking && !cancel.IsCancellationRequested)
            await Task.Delay(200, cancel).ConfigureAwait(false);
        return null;
    }

    public void Stop() => _engine?.Stop();

    private static Voice? SelectVoice(TextToSpeech engine)
    {
        try
        {
            var french = (engine.Voices ?? new HashSet<Voice>()).Where(v => v.Locale is not null && v.Locale.Language == "fr" && !v.IsNetworkConnectionRequired).ToList();
            if (french.Count == 0) french = (engine.Voices ?? new HashSet<Voice>()).Where(v => v.Locale is not null && v.Locale.Language == "fr").ToList();
            return french.FirstOrDefault(v => v.Locale!.Country == "FR") ?? french.FirstOrDefault();
        }
        catch (Exception error)
        {
            AppLog.Warn("camera", $"Voice list failed: {error.Message}");
            return null;
        }
    }

    private static IEnumerable<string> Cut(string text, int size)
    {
        while (text.Length > size)
        {
            var at = text.LastIndexOf(". ", size, StringComparison.Ordinal);
            if (at < 0) at = size; else at += 1;
            yield return text[..at];
            text = text[at..].TrimStart();
        }
        yield return text;
    }
}
