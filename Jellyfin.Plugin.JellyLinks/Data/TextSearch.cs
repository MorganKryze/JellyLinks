using System.Globalization;
using System.Text;

namespace Jellyfin.Plugin.JellyLinks.Data;

/// <summary>Search that ignores accents and case: "amelie" finds "Amélie", "É" finds "é". Same rule in SQL (jl_fold) and in C#.</summary>
public static class TextSearch
{
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(ch);
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    public static bool Matches(string? haystack, string? text) =>
        string.IsNullOrWhiteSpace(text) || Fold(haystack).Contains(Fold(text.Trim()), StringComparison.Ordinal);
}
