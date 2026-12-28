using System;
using System.Linq;

namespace VTubeDeck;

static class CardSearch
{
    internal static string Normalize(string value) => value.ToUpperInvariant().Replace('Ё', 'Е');

    internal static string[] Terms(string text) =>
        Normalize(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    internal static bool Matches(string name, string[] terms) =>
        terms.All(term => Hit(name, term) || CrossScript(name, term));

    static bool Hit(string name, string term) => name.Contains(term, StringComparison.Ordinal) || NearSubstring(name, term);

    const string Russian = "АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ";
    static readonly string[] Latin = "A B V G D E ZH Z I Y K L M N O P R S T U F H TS CH SH SHCH - Y - E YU YA".Split();

    static string Roman(string text)
    {
        var result = new System.Text.StringBuilder();
        foreach (var ch in text)
        {
            var i = Russian.IndexOf(ch);
            if (i < 0) result.Append(ch);
            else if (Latin[i] != "-") result.Append(Latin[i]);
        }
        return result.ToString().Replace("KH", "H").Replace('W', 'V');
    }

    static bool CrossScript(string name, string term)
    {
        if (!(term.Any(Russian.Contains) && name.Any(char.IsAsciiLetter) ||
              name.Any(Russian.Contains) && term.Any(char.IsAsciiLetter))) return false;
        var query = Roman(term);
        return query.Length > 0 && Hit(Roman(name), query);
    }

    // Optimal string alignment distance. A free prefix and suffix allow partial names.
    static bool NearSubstring(string name, string term)
    {
        int limit = term.Length >= 9 ? 2 : 1;
        if (term.Length < 4 || term.Length > name.Length + limit || term.Length > 96) return false;

        var older = new int[name.Length + 1];
        var previous = new int[name.Length + 1];
        var row = new int[name.Length + 1];
        for (int i = 1; i <= term.Length; i++)
        {
            row[0] = i;
            for (int j = 1; j <= name.Length; j++)
            {
                int cost = term[i - 1] == name[j - 1] ? 0 : 1;
                row[j] = Math.Min(previous[j - 1] + cost, 1 + Math.Min(previous[j], row[j - 1]));
                if (i > 1 && j > 1 && term[i - 1] == name[j - 2] && term[i - 2] == name[j - 1])
                    row[j] = Math.Min(row[j], older[j - 2] + 1);
                if (i == term.Length && row[j] <= limit) return true;
            }
            (older, previous, row) = (previous, row, older);
        }
        return false;
    }
}
