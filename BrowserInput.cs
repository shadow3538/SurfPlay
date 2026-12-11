using System.Net;
using System.Text.RegularExpressions;

namespace SurfPlay;

public static class UrlInput
{
    static readonly Regex Scheme = new(@"^[a-z][a-z0-9+.\-]*:", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string? Resolve(string? raw)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0) return null;
        return TryNormalizeSite(text, out var site) ? site : SearchUrl(text);
    }

    public static bool TryNormalizeSite(string? raw, out string url)
    {
        url = "";
        var text = (raw ?? "").Trim();
        if (text.Length == 0 || text.Any(char.IsWhiteSpace)) return false;

        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var full) || !LooksLikeHost(full.Host)) return false;
            url = full.ToString();
            return true;
        }

        if (Scheme.IsMatch(text) && !text.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase)) return false;
        if (!Uri.TryCreate("https://" + text, UriKind.Absolute, out var guess) || !LooksLikeHost(guess.Host)) return false;
        url = guess.ToString();
        return true;
    }

    static bool LooksLikeHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(host, out _)) return true;
        if (!host.Contains('.') || host.StartsWith('.') || host.EndsWith('.')) return false;
        if (Uri.CheckHostName(host) != UriHostNameType.Dns) return false;
        var tld = host[(host.LastIndexOf('.') + 1)..];
        return tld.StartsWith("xn--", StringComparison.OrdinalIgnoreCase) || (tld.Length >= 2 && tld.All(char.IsLetter));
    }

    public static string SearchUrl(string text)
    {
        var query = Uri.EscapeDataString(text);
        return Preferences.Get("browser_search_engine", "Google") switch
        {
            "Bing" => "https://www.bing.com/search?q=" + query,
            "DuckDuckGo" => "https://duckduckgo.com/?q=" + query,
            _ => "https://www.google.com/search?q=" + query
        };
    }
}

public static class TabLimit
{
    public const string Key = "browser_max_tabs";
    public static readonly int[] Options = { 4, 8, 12, 16, 20, 0 };

    public static int Value => Preferences.Get(Key, 4);

    public static int Current => Value <= 0 ? int.MaxValue : Value;
    public static string Label(int value) => value <= 0 ? "Unlimited" : value + " tabs";
    public static void Set(int value) => Preferences.Set(Key, value);
}

public static class QuickAccess
{
    const string Name = "quick";
    const string SeededKey = "quick_seeded_v1";
    const string MediaHubMigratedKey = "quick_media_hub_migrated_v1";
    public const int Max = 20;

    static readonly (string Title, string Url)[] Defaults =
    {
        ("YouTube", "https://m.youtube.com"),
        ("Facebook", "https://m.facebook.com"),
        ("Instagram", "https://www.instagram.com"),
        ("TikTok", "https://www.tiktok.com")
    };

    public static List<FeedItem> Load()
    {
        if (!Preferences.Get(SeededKey, false))
        {
            Store.Save(Name, Defaults.Select(d => new FeedItem(d.Url, d.Title, "", "", default)).ToList());
            Preferences.Set(SeededKey, true);
            // A fresh install gets exactly the four defaults.
            Preferences.Set(MediaHubMigratedKey, true);
        }

        var items = Store.Load(Name);
        if (!Preferences.Get(MediaHubMigratedKey, false))
        {
            var mediaShortcuts = new (string Title, string Url)[]
            {
                ("YouTube", "https://m.youtube.com"),
                ("Facebook", "https://m.facebook.com"),
                ("Instagram", "https://www.instagram.com"),
                ("TikTok", "https://www.tiktok.com"),
                ("X", "https://x.com"),
                ("Vimeo", "https://vimeo.com"),
                ("Dailymotion", "https://www.dailymotion.com"),
                ("Google", "https://www.google.com")
            };

            foreach (var shortcut in mediaShortcuts.Reverse())
            {
                if (items.Any(x => string.Equals(x.Id, shortcut.Url, StringComparison.OrdinalIgnoreCase)))
                    continue;
                items.Insert(0, new FeedItem(shortcut.Url, shortcut.Title, "", "", default));
            }

            if (items.Count > Max) items.RemoveRange(Max, items.Count - Max);
            Store.Save(Name, items);
            Preferences.Set(MediaHubMigratedKey, true);
        }
        return items;
    }

    public static void Save(List<FeedItem> items) => Store.Save(Name, items);

    public static void ResetToDefaults()
    {
        Store.Save(Name, Defaults.Select(d => new FeedItem(d.Url, d.Title, "", "", default)).ToList());
        Preferences.Set(MediaHubMigratedKey, true);
    }
}

public static class SearchHistory
{
    const string Name = "bsearch";
    public const int MaxItems = 30;

    public static List<FeedItem> Load() => Store.Load(Name);

    public static void Add(string? query)
    {
        var value = (query ?? string.Empty).Trim();
        if (value.Length < 2 || value.Length > 180) return;

        if (UrlInput.TryNormalizeSite(value, out _)) return;
        Store.Add(Name, new FeedItem(value, value, "Recent search", "", DateTime.UtcNow), MaxItems);
    }

    public static void Clear() => Store.Save(Name, new List<FeedItem>());
}
