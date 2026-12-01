using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SurfPlay;

public sealed record Article(string Title, string Link, string Source, string Category, string? Image, DateTime? Published);
public sealed record NewsSource(string Name, string Url, string Category);

public static class ArticleFeed
{
    public const string EnabledKey = "browser_articles";
    const string SelectedKey = "browser_articles_selected";
    const string CustomKey = "browser_articles_custom";
    public const string MySources = "My sources";
    const int MaxActiveSources = 8;

    public static readonly NewsSource[] Catalog =
    {
        new("BBC News Bangla", "https://feeds.bbci.co.uk/bengali/rss.xml", "Bangla"),
        new("BBC News", "https://feeds.bbci.co.uk/news/rss.xml", "World"),
        new("The Guardian", "https://www.theguardian.com/world/rss", "World"),
        new("NPR News", "https://feeds.npr.org/1001/rss.xml", "World"),
        new("Al Jazeera", "https://www.aljazeera.com/xml/rss/all.xml", "World"),
        new("BBC Technology", "https://feeds.bbci.co.uk/news/technology/rss.xml", "Technology"),
        new("TechCrunch", "https://techcrunch.com/feed/", "Technology"),
        new("The Verge", "https://www.theverge.com/rss/index.xml", "Technology"),
        new("Ars Technica", "https://feeds.arstechnica.com/arstechnica/index", "Technology"),
        new("BBC Business", "https://feeds.bbci.co.uk/news/business/rss.xml", "Business"),
        new("The Guardian Business", "https://www.theguardian.com/uk/business/rss", "Business"),
        new("BBC Science", "https://feeds.bbci.co.uk/news/science_and_environment/rss.xml", "Science & Health"),
        new("BBC Health", "https://feeds.bbci.co.uk/news/health/rss.xml", "Science & Health"),
        new("BBC Sport", "https://feeds.bbci.co.uk/sport/rss.xml", "Sport"),
        new("The Guardian Sport", "https://www.theguardian.com/uk/sport/rss", "Sport"),
    };

    public static bool Enabled { get => Preferences.Get(EnabledKey, false); set => Preferences.Set(EnabledKey, value); }

    static readonly XNamespace Media = "http://search.yahoo.com/mrss/";
    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(20);
    static readonly HttpClient Http = CreateClient();
    static string CachePath => Path.Combine(FileSystem.CacheDirectory, "articles_v2.json");

    internal sealed record CacheFile(string Signature, DateTime Fetched, List<Article> Items);

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Linux; Android 13) SurfPlay/3");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/rss+xml, application/atom+xml, application/xml, text/xml, text/html;q=0.8, */*;q=0.5");
        return c;
    }

    public static List<NewsSource> Custom
    {
        get { try { return JsonSerializer.Deserialize<List<NewsSource>>(Preferences.Get(CustomKey, "[]")) ?? new(); } catch { return new(); } }
        private set => Preferences.Set(CustomKey, JsonSerializer.Serialize(value));
    }

    public static List<NewsSource> AllSources() => Catalog.Concat(Custom).ToList();
    public static List<string> Categories() => AllSources().Select(s => s.Category).Distinct().ToList();

    static List<string> SelectedUrls()
    {
        var raw = Preferences.Get(SelectedKey, "");
        if (raw.Length == 0) return new() { Catalog[0].Url, Catalog[1].Url };
        try { return JsonSerializer.Deserialize<List<string>>(raw) ?? new(); } catch { return new(); }
    }

    public static bool IsSelected(string url) => SelectedUrls().Contains(url);
    public static int SelectedCount => Selected().Count;

    public static void SetSelected(string url, bool on)
    {
        var list = SelectedUrls();
        list.RemoveAll(u => u == url);
        if (on) list.Add(url);
        Preferences.Set(SelectedKey, JsonSerializer.Serialize(list));
    }

    public static List<NewsSource> Selected()
    {
        var urls = SelectedUrls();
        return AllSources().Where(s => urls.Contains(s.Url)).Take(MaxActiveSources).ToList();
    }

    public static void RemoveCustom(string url)
    {
        Custom = Custom.Where(s => s.Url != url).ToList();
        SetSelected(url, false);
    }

    static string Signature() => string.Join("|", Selected().Select(s => s.Url));

    public static List<Article> Cached(out bool fresh)
    {
        fresh = false;
        try
        {
            if (!File.Exists(CachePath)) return new();
            var c = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(CachePath));
            if (c == null || c.Items == null || c.Signature != Signature()) return new();
            fresh = DateTime.UtcNow - c.Fetched < Fresh;
            return c.Items;
        }
        catch { return new(); }
    }

    public static async Task<List<Article>> LoadAsync(bool force = false)
    {
        var cached = Cached(out var fresh);
        if (!force && fresh && cached.Count > 0) return cached;
        var sources = Selected();
        if (sources.Count == 0) return new();
        try
        {
            var perSource = await Task.WhenAll(sources.Select(async s =>
            {
                try { return Parse(await Http.GetStringAsync(s.Url).ConfigureAwait(false), s.Name, s.Category); }
                catch { return new List<Article>(); }
            }));

            var queues = perSource.Where(l => l.Count > 0).Select(l => new Queue<Article>(l.OrderByDescending(a => a.Published ?? DateTime.MinValue).Take(5))).ToList();
            var mixed = new List<Article>();
            while (mixed.Count < 14 && queues.Any(q => q.Count > 0))
                foreach (var q in queues)
                    if (q.Count > 0 && mixed.Count < 14) mixed.Add(q.Dequeue());
            if (mixed.Count > 0)
            {
                try { File.WriteAllText(CachePath, JsonSerializer.Serialize(new CacheFile(Signature(), DateTime.UtcNow, mixed))); } catch { }
                return mixed;
            }
        }
        catch { }
        return cached;
    }

    public static async Task<(NewsSource? Source, string Error)> AddCustomAsync(string input)
    {
        input = (input ?? "").Trim();
        if (input.Length == 0) return (null, "Enter a website or feed address.");
        if (!input.Contains("://")) input = "https://" + input;
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https") || !uri.Host.Contains('.'))
            return (null, "That does not look like a web address.");
        if (uri.Scheme == "http") uri = new UriBuilder(uri) { Scheme = "https", Port = -1 }.Uri;

        var candidates = new List<string> { uri.AbsoluteUri };
        try
        {
            var html = await Http.GetStringAsync(uri).ConfigureAwait(false);
            if (!html.TrimStart().StartsWith("<?xml") && !Regex.IsMatch(html.Substring(0, Math.Min(400, html.Length)), "<(rss|feed)\\b", RegexOptions.IgnoreCase))
                foreach (Match m in Regex.Matches(html, "<link[^>]+>", RegexOptions.IgnoreCase))
                {
                    var tag = m.Value;
                    if (!Regex.IsMatch(tag, "type=[\"']application/(rss|atom)\\+xml", RegexOptions.IgnoreCase)) continue;
                    var href = Regex.Match(tag, "href=[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase);
                    if (href.Success && Uri.TryCreate(uri, WebUtility.HtmlDecode(href.Groups[1].Value), out var abs) && abs.Scheme == "https")
                        candidates.Add(abs.AbsoluteUri);
                }
        }
        catch { }
        var origin = uri.GetLeftPart(UriPartial.Authority);
        foreach (var path in new[] { "/feed", "/feed/", "/rss", "/rss.xml", "/feed.xml", "/atom.xml", "/index.xml" }) candidates.Add(origin + path);

        foreach (var url in candidates.Distinct())
        {
            try
            {
                var xml = await Http.GetStringAsync(url).ConfigureAwait(false);
                var items = Parse(xml, "", MySources);
                if (items.Count == 0) continue;
                var title = FeedTitle(xml);
                var name = string.IsNullOrWhiteSpace(title) ? uri.Host.Replace("www.", "") : title;
                var all = AllSources();
                if (all.Any(s => s.Url == url)) return (all.First(s => s.Url == url), "");
                var src = new NewsSource(name.Length > 40 ? name[..40] : name, url, MySources);
                var list = Custom; list.Add(src); Custom = list;
                SetSelected(src.Url, true);
                return (src, "");
            }
            catch { }
        }
        return (null, "No news feed was found on that website. Try the feed address (RSS) directly.");
    }

    static string FeedTitle(string xml)
    {
        try
        {
            var doc = XDocument.Parse(xml);
            var root = doc.Root;
            var channel = root?.Elements().FirstOrDefault(e => e.Name.LocalName == "channel") ?? root;
            return Clean(channel?.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value);
        }
        catch { return ""; }
    }

    static XElement? Child(XElement e, string local) => e.Elements().FirstOrDefault(x => x.Name.LocalName == local);

    static List<Article> Parse(string xml, string source, string category)
    {
        var list = new List<Article>();
        try
        {
            var doc = XDocument.Parse(xml);
            foreach (var item in doc.Descendants().Where(x => x.Name.LocalName is "item" or "entry"))
            {
                var title = Clean(Child(item, "title")?.Value);
                var link = item.Elements().Where(x => x.Name.LocalName == "link")
                    .Select(x => ((string?)x.Attribute("href") ?? x.Value).Trim()).FirstOrDefault(IsHttp);
                if (title.Length == 0 || link == null) continue;

                string? image = null;
                var thumbs = item.Descendants(Media + "thumbnail")
                    .Select(e => (Url: (string?)e.Attribute("url"), Width: int.TryParse((string?)e.Attribute("width"), out var w) ? w : 0))
                    .Where(x => !string.IsNullOrEmpty(x.Url)).OrderBy(x => x.Width).ToList();
                if (thumbs.Count > 0) image = thumbs.FirstOrDefault(x => x.Width >= 240).Url ?? thumbs[^1].Url;
                image ??= (string?)item.Descendants(Media + "content").FirstOrDefault(e => (string?)e.Attribute("medium") == "image" || ((string?)e.Attribute("type") ?? "").StartsWith("image"))?.Attribute("url");
                image ??= (string?)item.Elements().FirstOrDefault(e => e.Name.LocalName is "enclosure" or "link" && ((string?)e.Attribute("type") ?? "").StartsWith("image"))?.Attribute("url")
                          ?? (string?)item.Elements().FirstOrDefault(e => e.Name.LocalName == "link" && ((string?)e.Attribute("type") ?? "").StartsWith("image"))?.Attribute("href");
                if (image == null)
                {
                    var body = Child(item, "encoded")?.Value ?? Child(item, "description")?.Value ?? Child(item, "content")?.Value ?? Child(item, "summary")?.Value ?? "";
                    var m = Regex.Match(body, "<img[^>]+src=[\"']([^\"']+)[\"']", RegexOptions.IgnoreCase);
                    if (m.Success) image = WebUtility.HtmlDecode(m.Groups[1].Value);
                }
                if (image != null && image.StartsWith("http://")) image = "https://" + image[7..];
                if (!IsHttp(image)) image = null;

                var dateText = Child(item, "pubDate")?.Value ?? Child(item, "published")?.Value ?? Child(item, "updated")?.Value ?? Child(item, "date")?.Value;
                DateTime? when = DateTime.TryParse(dateText, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : null;
                list.Add(new Article(title, link, source, category, image, when));
                if (list.Count >= 15) break;
            }
        }
        catch { }
        return list;
    }

    static string Clean(string? s) => WebUtility.HtmlDecode(Regex.Replace(s ?? "", "<[^>]+>", "")).Trim();
    static bool IsHttp(string? s) => Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    public static string Ago(DateTime? when)
    {
        if (when == null) return "";
        var span = DateTime.UtcNow - when.Value;
        if (span.TotalMinutes < 1) return "now";
        if (span.TotalMinutes < 60) return (int)span.TotalMinutes + "m ago";
        if (span.TotalHours < 24) return (int)span.TotalHours + "h ago";
        return (int)span.TotalDays + "d ago";
    }
}
