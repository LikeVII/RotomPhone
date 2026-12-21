using System.Globalization;
using System.Text;

namespace PKForge.Domain;

/// <summary>Finds the user's keywords in text read from a screen by character recognition, which often gets a letter wrong.</summary>
public static class KeywordMatcher
{
    /// <summary>Lower case, no accents, letters and digits only, one space between words.</summary>
    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        var space = true;
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
                space = false;
            }
            else if (!space)
            {
                builder.Append(' ');
                space = true;
            }
        }
        return builder.ToString().Trim();
    }

    /// <summary>How many wrong letters a keyword of this length may have and still count.</summary>
    public static int Tolerance(int length) => Math.Min(3, length / 7);

    /// <summary>True when the keyword appears in the text, allowing a few misread letters.</summary>
    public static bool Contains(string text, string keyword)
    {
        var haystack = Normalize(text);
        var needle = Normalize(keyword);
        if (needle.Length == 0 || haystack.Length == 0) return false;
        if (haystack.Contains(needle, StringComparison.Ordinal)) return true;
        var allowed = Tolerance(needle.Length);
        if (allowed == 0) return false;
        // Best edit distance of the keyword to any part of the text (approximate substring search).
        var previous = new int[needle.Length + 1];
        var current = new int[needle.Length + 1];
        for (var i = 0; i <= needle.Length; i++) previous[i] = i;
        foreach (var letter in haystack)
        {
            current[0] = 0;
            for (var i = 1; i <= needle.Length; i++)
            {
                var cost = needle[i - 1] == letter ? 0 : 1;
                current[i] = Math.Min(Math.Min(previous[i] + 1, current[i - 1] + 1), previous[i - 1] + cost);
            }
            if (current[needle.Length] <= allowed) return true;
            (previous, current) = (current, previous);
        }
        return false;
    }

    public static bool ContainsAny(string text, IEnumerable<string> keywords) => keywords.Any(k => Contains(text, k));
}

/// <summary>
/// Turns "the keyword is on screen" readings into encounters: one count when it shows up, then nothing until it has
/// been gone for a while (the message stays on screen for several readings).
/// </summary>
public sealed class EncounterGate(TimeSpan clearAfter)
{
    private bool _armed = true;
    private DateTime _lastSeen = DateTime.MinValue;

    public EncounterGate() : this(TimeSpan.FromSeconds(3)) { }

    /// <summary>Feed every reading; true when it is a new encounter.</summary>
    public bool Observe(bool seen, DateTime now)
    {
        if (seen)
        {
            _lastSeen = now;
            if (!_armed) return false;
            _armed = false;
            return true;
        }
        if (!_armed && now - _lastSeen >= clearAfter) _armed = true;
        return false;
    }
}
