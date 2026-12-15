using System.Globalization;
using System.Text;

namespace PKForge.App.Services;

/// <summary>Search without accents or capitals: "chetiflor" finds "Chétiflor".</summary>
public static class TextFold
{
    public static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(char.ToLowerInvariant(c));
        return builder.ToString();
    }

    public static bool Has(string text, string query) => Fold(text).Contains(Fold(query), StringComparison.Ordinal);
}
