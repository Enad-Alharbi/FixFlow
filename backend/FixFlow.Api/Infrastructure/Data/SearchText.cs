using System.Text;

namespace FixFlow.Api.Infrastructure.Data;

/// <summary>
/// Arabic-friendly search normalization (ADR 0003): no collation does this, so the app stores a normalized copy of
/// searchable text and normalizes the search term the same way.
/// </summary>
public static class SearchText
{
    public static string Normalize(string value)
    {
        var result = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            // Tashkeel (fathatan … sukun and the extended marks), superscript alef, and tatweel are dropped.
            if (ch is >= 'ً' and <= 'ٟ' or 'ٰ' or 'ـ') continue;
            result.Append(ch switch
            {
                'أ' or 'إ' or 'آ' => 'ا',
                'ة' => 'ه',
                'ى' => 'ي',
                _ => char.ToLowerInvariant(ch),
            });
        }
        return result.ToString();
    }
}
