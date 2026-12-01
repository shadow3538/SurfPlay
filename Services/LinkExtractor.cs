using System.Text.RegularExpressions;

namespace SurfPlay;

public static class LinkExtractor
{
    static readonly Regex Http = new(@"https?://[^\s<>""'`]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    static readonly Regex Www = new(@"(?<![\w/@.])www\.[^\s<>""'`]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<string> ExtractFromText(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;

        foreach (Match m in Http.Matches(text)) Add(result, m.Value);
        if (result.Count == 0)
            foreach (Match m in Www.Matches(text)) Add(result, "https://" + m.Value);
        return result;
    }

    public static string? Normalize(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return null;
        var c = Clean(candidate.Trim());
        if (!Uri.TryCreate(c, UriKind.Absolute, out var u)) return null;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return null;
        var host = u.Host;
        if (string.IsNullOrEmpty(host)) return null;
        if (!host.Contains('.') && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase) && !host.Contains(':')) return null;
        return c;
    }

    static void Add(List<string> list, string raw)
    {
        var n = Normalize(raw);
        if (n != null && !list.Contains(n)) list.Add(n);
    }

    static string Clean(string s)
    {
        while (s.Length > 0)
        {
            var last = s[^1];
            if (".,;:!?'\"".IndexOf(last) >= 0) { s = s[..^1]; continue; }
            if (last == ')' && s.Count(ch => ch == ')') > s.Count(ch => ch == '(')) { s = s[..^1]; continue; }
            if (last == ']' && s.Count(ch => ch == ']') > s.Count(ch => ch == '[')) { s = s[..^1]; continue; }
            if (last == '}' && s.Count(ch => ch == '}') > s.Count(ch => ch == '{')) { s = s[..^1]; continue; }
            break;
        }
        return s;
    }
}
