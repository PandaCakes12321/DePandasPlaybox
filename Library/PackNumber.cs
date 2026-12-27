using System.Text.RegularExpressions;

namespace Plappy4ALL.Library;

internal static partial class PackNumber
{
    [GeneratedRegex(@"^\s*(\d{1,3})(?:\.\s*|\b\s*)")]
    private static partial Regex OptionNumber();

    [GeneratedRegex(@"\b(NL|Go)\s*(\d{1,3})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SearchNumber();

    public static string Title(string mod, string option, string title)
    {
        var number = OptionNumber().Match(option);
        var prefix = mod.Contains("nightlife", StringComparison.OrdinalIgnoreCase) ? "NL" :
            mod.Contains("gooners", StringComparison.OrdinalIgnoreCase) ? "Go" : null;
        if (prefix == null || !number.Success)
            return $"{mod}: {title}";
        var rest = title.StartsWith(number.Value, StringComparison.Ordinal) ? title[number.Length..].TrimStart() : title;
        return prefix == "NL" ? $"NL{int.Parse(number.Groups[1].Value):000} {rest}" : $"Go {int.Parse(number.Groups[1].Value)} {rest}";
    }

    public static string NormalizeSearch(string search) => SearchNumber().Replace(search, match =>
        $"{(match.Groups[1].Value.Equals("NL", StringComparison.OrdinalIgnoreCase) ? "NL" : "Go")}{int.Parse(match.Groups[2].Value):000}");

    public static bool HasNumber(string search) => SearchNumber().IsMatch(search);

    public static string NormalizeQuery(string search) => SearchNumber().Replace(search, match =>
        $"{(match.Groups[1].Value.Equals("NL", StringComparison.OrdinalIgnoreCase) ? "NL" : "Go")}{match.Groups[2].Value}");

    public static bool MatchesNumber(string title, string token, bool exact = false)
    {
        var query = SearchNumber().Match(token);
        var number = SearchNumber().Match(title);
        if (!query.Success || query.Length != token.Length || !number.Success || number.Index != 0 ||
            !query.Groups[1].Value.Equals(number.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
            return false;
        var wanted = query.Groups[2].Value;
        var actual = int.Parse(number.Groups[2].Value);
        return actual == int.Parse(wanted) || !exact && actual.ToString("000").StartsWith(wanted, StringComparison.Ordinal);
    }
}
