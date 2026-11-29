using System.Globalization;
using System.Text;

namespace GrimPlanner.Core.Text;

/// <summary>Splits names like "Arm_nohand2A_L" or "RG Power Sabres" into lower-case, accent-free tokens.</summary>
public static class TextTokens
{
    public static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Tokens split on non-letters/digits and on lower-to-upper case changes, then folded.</summary>
    public static List<string> Split(string text)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        char previous = '\0';
        foreach (var c in text)
        {
            if (!char.IsLetterOrDigit(c))
            {
                Flush();
            }
            else
            {
                var caseBreak = char.IsUpper(c) && char.IsLower(previous);
                var digitBreak = char.IsDigit(c) != char.IsDigit(previous) && current.Length > 0;
                if (caseBreak || digitBreak)
                {
                    Flush();
                }
                current.Append(c);
            }
            previous = c;
        }
        Flush();
        return tokens;

        void Flush()
        {
            if (current.Length > 0)
            {
                tokens.Add(Fold(current.ToString()));
                current.Clear();
            }
        }
    }
}
