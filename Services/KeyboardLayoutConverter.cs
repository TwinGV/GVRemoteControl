using System.Text;

namespace GVRemoteControl.Services;

/// <summary>
/// Converts queries typed in the wrong keyboard layout (EN ↔ RU) for instant search matching.
/// </summary>
public static class KeyboardLayoutConverter
{
    private static readonly Dictionary<char, char> EnToRuMap = new()
    {
        ['q'] = 'й', ['w'] = 'ц', ['e'] = 'у', ['r'] = 'к', ['t'] = 'е', ['y'] = 'н', ['u'] = 'г',
        ['i'] = 'ш', ['o'] = 'щ', ['p'] = 'з', ['['] = 'х', [']'] = 'ъ',
        ['a'] = 'ф', ['s'] = 'ы', ['d'] = 'в', ['f'] = 'а', ['g'] = 'п', ['h'] = 'р', ['j'] = 'о',
        ['k'] = 'л', ['l'] = 'д', [';'] = 'ж', ['\''] = 'э',
        ['z'] = 'я', ['x'] = 'ч', ['c'] = 'с', ['v'] = 'м', ['b'] = 'и', ['n'] = 'т', ['m'] = 'ь',
        [','] = 'б', ['.'] = 'ю', ['`'] = 'ё',
        ['Q'] = 'Й', ['W'] = 'Ц', ['E'] = 'У', ['R'] = 'К', ['T'] = 'Е', ['Y'] = 'Н', ['U'] = 'Г',
        ['I'] = 'Ш', ['O'] = 'Щ', ['P'] = 'З', ['{'] = 'Х', ['}'] = 'Ъ',
        ['A'] = 'Ф', ['S'] = 'Ы', ['D'] = 'В', ['F'] = 'А', ['G'] = 'П', ['H'] = 'Р', ['J'] = 'О',
        ['K'] = 'Л', ['L'] = 'Д', [':'] = 'Ж', ['"'] = 'Э',
        ['Z'] = 'Я', ['X'] = 'Ч', ['C'] = 'С', ['V'] = 'М', ['B'] = 'И', ['N'] = 'Т', ['M'] = 'Ь',
        ['<'] = 'Б', ['>'] = 'Ю', ['~'] = 'Ё'
    };

    private static readonly Dictionary<char, char> RuToEnMap = BuildReverseMap();

    private static Dictionary<char, char> BuildReverseMap()
    {
        var reverse = new Dictionary<char, char>(EnToRuMap.Count);
        foreach (var pair in EnToRuMap)
        {
            reverse[pair.Value] = pair.Key;
        }
        return reverse;
    }

    public static string ConvertEnToRu(string input) => ConvertWithMap(input, EnToRuMap);

    public static string ConvertRuToEn(string input) => ConvertWithMap(input, RuToEnMap);

    /// <summary>
    /// Builds normalized query variants (original, EN->RU, RU->EN) for search matching.
    /// </summary>
    public static (string Original, string EnToRu, string RuToEn) GetSearchVariants(string query)
    {
        string trimmed = query.Trim();
        return (trimmed, ConvertEnToRu(trimmed), ConvertRuToEn(trimmed));
    }

    public static bool ContainsAnyVariant(string? source, (string Original, string EnToRu, string RuToEn) variants)
    {
        if (string.IsNullOrEmpty(source))
        {
            return false;
        }

        return source.Contains(variants.Original, StringComparison.OrdinalIgnoreCase)
            || source.Contains(variants.EnToRu, StringComparison.OrdinalIgnoreCase)
            || source.Contains(variants.RuToEn, StringComparison.OrdinalIgnoreCase);
    }

    private static string ConvertWithMap(string input, IReadOnlyDictionary<char, char> map)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length);
        foreach (char ch in input)
        {
            sb.Append(map.TryGetValue(ch, out char mapped) ? mapped : ch);
        }
        return sb.ToString();
    }
}
