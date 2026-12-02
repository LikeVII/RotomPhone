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
        // Prefer Google's speech engine (it has the French voices); the phone's default one may be another with English only.
        try
        {
            Android.App.Application.Context.PackageManager?.GetPackageInfo("com.google.android.tts", 0);
            _engine = new TextToSpeech(Android.App.Application.Context, this, "com.google.android.tts");
        }
        catch (Exception)
        {
            _engine = new TextToSpeech(Android.App.Application.Context, this);
        }
    }

    public void OnInit(OperationResult status) => _ready.TrySetResult(status);

    private sealed class Listener : UtteranceProgressListener
    {
        public TaskCompletionSource<string?> Done { get; set; } = new();
        public override void OnStart(string? utteranceId) { }
        public override void OnDone(string? utteranceId) => Done.TrySetResult(null);
#pragma warning disable CS0672, CA1422
        public override void OnError(string? utteranceId) => Done.TrySetResult("le moteur vocal a refusé de lire");
#pragma warning restore CS0672, CA1422
        public override void OnError(string? utteranceId, TextToSpeechError errorCode) => Done.TrySetResult("erreur vocale " + errorCode);
    }

    /// <summary>Speaks the text and returns when it is finished or cancelled. Returns a message when the speech failed.</summary>
    public async Task<string?> SpeakAsync(string text, CancellationToken cancel, Action<string>? note = null)
    {
        var first = await Task.WhenAny(_ready.Task, Task.Delay(4000, cancel)).ConfigureAwait(false);
        if (first != _ready.Task) return "le moteur vocal ne répond pas";
        var status = _ready.Task.Result;
        if (status != OperationResult.Success || _engine is null) return "moteur vocal indisponible (" + status + ")";
        note?.Invoke("moteur " + _engine.DefaultEngine);
        var engine = _engine;
        var notes = new System.Text.StringBuilder();
        // Try the installed French voice first, then plain French, then give up with a message.
        var voice = SelectVoice(engine);
        var ready = false;
        if (voice is not null)
        {
            ready = engine.SetVoice(voice) == OperationResult.Success;
            notes.Append("voix ").Append(voice.Name);
        }
        if (!ready)
        {
            var result = engine.SetLanguage(Locale.ForLanguageTag("fr-FR")!);
            ready = result is not (LanguageAvailableResult.MissingData or LanguageAvailableResult.NotSupported);
            notes.Append(" langue ").Append(result);
        }
        note?.Invoke(notes.ToString());
        if (!ready) return "aucune voix française utilisable (" + notes + ")";
        engine.SetSpeechRate(1.0f);
        var listener = new Listener();
        engine.SetOnUtteranceProgressListener(listener);
        using var stop = cancel.Register(() => { engine.Stop(); listener.Done.TrySetResult(null); });
        var parts = Cut(text, 3000).ToList();
        for (var i = 0; i < parts.Count; i++)
        {
            listener.Done = new TaskCompletionSource<string?>();
            var started = engine.Speak(parts[i], QueueMode.Flush, null, "rotom" + i);
            note?.Invoke("lecture " + (i + 1) + "/" + parts.Count + " lancée");
            if (started != OperationResult.Success) return "lecture impossible (" + notes + ")";
            var finished = await Task.WhenAny(listener.Done.Task, Task.Delay(TimeSpan.FromSeconds(90), cancel)).ConfigureAwait(false);
            if (cancel.IsCancellationRequested) return null;
            if (finished == listener.Done.Task && listener.Done.Task.Result is { } failure) return failure + " (" + notes + ")";
        }
        return null;
    }

    public void Stop() => _engine?.Stop();

    private static Voice? SelectVoice(TextToSpeech engine)
    {
        try
        {
            var french = (engine.Voices ?? new HashSet<Voice>()).Where(v => v.Locale is not null && v.Locale.Language == "fr" && !v.IsNetworkConnectionRequired && v.Features?.Contains("notInstalled") != true).ToList();
            if (french.Count == 0) french = (engine.Voices ?? new HashSet<Voice>()).Where(v => v.Locale is not null && v.Locale.Language == "fr" && v.Features?.Contains("notInstalled") != true).ToList();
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
