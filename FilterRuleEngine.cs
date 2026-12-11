using System.Text;
using System.Text.RegularExpressions;

namespace SurfPlay;

internal static class FilterRuleEngine
{
    const int MaxRules = 150000;
    const int MaxCosmeticRules = 40000;
    const int MaxGenericNetworkRules = 900;
    static readonly char[] AnchorDelimiters = { '/', '^', '*', '|', '?' };
    static volatile RuleSet _rules = RuleSet.Empty;

    internal static int NetworkRuleCount => _rules.BlockCount + _rules.ExceptionCount;
    internal static int CosmeticRuleCount => _rules.CosmeticCount;
    internal static int UnsupportedRuleCount => _rules.Unsupported;
    internal static string CosmeticJsFor(string pageHost) => _rules.CosmeticJsFor(pageHost);

    internal enum ResourceKind { Script, Image, Stylesheet, Object, XmlHttpRequest, Subdocument, Font, Media, WebSocket, Other }
    internal readonly record struct FilterMatch(bool Blocked, bool Tracker);

    internal static FilterMatch? Evaluate(string pageUrl, string requestUrl, ResourceKind kind)
    {
        var snapshot = _rules;
        if (snapshot.BlockCount == 0 && snapshot.ExceptionCount == 0) return null;
        if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var page) || !Uri.TryCreate(requestUrl, UriKind.Absolute, out var request)) return null;
        var thirdParty = AdBlock.IsThirdParty(page.Host, request.Host);

        foreach (var rule in snapshot.GetCandidates(request.Host, false))
            if (rule.Important && rule.Matches(requestUrl, page.Host, thirdParty, kind, false)) return new FilterMatch(true, rule.Tracker);
        foreach (var rule in snapshot.GetCandidates(request.Host, true))
            if (rule.Matches(requestUrl, page.Host, thirdParty, kind, false)) return new FilterMatch(false, false);
        foreach (var rule in snapshot.GetCandidates(request.Host, false))
            if (!rule.Important && rule.Matches(requestUrl, page.Host, thirdParty, kind, false)) return new FilterMatch(true, rule.Tracker);
        return null;
    }

    internal static bool? EvaluatePopup(string pageUrl, string targetUrl)
    {
        var snapshot = _rules;
        if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var page) || !Uri.TryCreate(targetUrl, UriKind.Absolute, out var target)) return null;
        var thirdParty = AdBlock.IsThirdParty(page.Host, target.Host);
        foreach (var rule in snapshot.GetCandidates(target.Host, false))
            if (rule.Important && rule.Matches(targetUrl, page.Host, thirdParty, ResourceKind.Subdocument, true)) return true;
        foreach (var rule in snapshot.GetCandidates(target.Host, true))
            if (rule.Matches(targetUrl, page.Host, thirdParty, ResourceKind.Subdocument, true)) return false;
        foreach (var rule in snapshot.GetCandidates(target.Host, false))
            if (!rule.Important && rule.Matches(targetUrl, page.Host, thirdParty, ResourceKind.Subdocument, true)) return true;
        return null;
    }

    internal static void Load(string easyList, string easyPrivacy)
    {
        var blocks = new List<NetworkRule>();
        var exceptions = new List<NetworkRule>();
        var cosmetics = new List<CosmeticRule>();
        var unsupported = 0;
        Parse(easyList, false, blocks, exceptions, cosmetics, ref unsupported);
        Parse(easyPrivacy, true, blocks, exceptions, cosmetics, ref unsupported);
        TrimGenericRules(blocks, exceptions, ref unsupported);
        _rules = new RuleSet(blocks.ToArray(), exceptions.ToArray(), cosmetics.ToArray(), unsupported);
    }

    static void TrimGenericRules(List<NetworkRule> blocks, List<NetworkRule> exceptions, ref int unsupported)
    {
        var generic = blocks.Count(x => x.HostAnchor == null) + exceptions.Count(x => x.HostAnchor == null);
        for (int i = blocks.Count - 1; i >= 0 && generic > MaxGenericNetworkRules; i--)
            if (blocks[i].HostAnchor == null) { blocks.RemoveAt(i); generic--; unsupported++; }
        for (int i = exceptions.Count - 1; i >= 0 && generic > MaxGenericNetworkRules; i--)
            if (exceptions[i].HostAnchor == null) { exceptions.RemoveAt(i); generic--; unsupported++; }
    }

    static void Parse(string text, bool trackerSource, List<NetworkRule> blocks, List<NetworkRule> exceptions, List<CosmeticRule> cosmetics, ref int unsupported)
    {
        if (string.IsNullOrEmpty(text)) return;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length < 4 || line[0] == '!' || line[0] == '[') continue;
            if (line.Contains("#?#", StringComparison.Ordinal) || line.Contains("#$#", StringComparison.Ordinal) ||
                line.Contains("#%#", StringComparison.Ordinal))
            { unsupported++; continue; }

            var cosmeticExceptionAt = line.IndexOf("#@#", StringComparison.Ordinal);
            var cosmeticAt = line.IndexOf("##", StringComparison.Ordinal);
            var isCosmeticException = cosmeticExceptionAt >= 0;
            var cosmeticIndex = isCosmeticException ? cosmeticExceptionAt : cosmeticAt;
            if (cosmeticIndex >= 0 && !line.StartsWith("@@", StringComparison.Ordinal))
            {
                if (cosmetics.Count >= MaxCosmeticRules) { unsupported++; continue; }
                var domains = line[..cosmeticIndex];
                var markerLength = isCosmeticException ? 3 : 2;
                var selector = line[(cosmeticIndex + markerLength)..].Trim();
                if (selector is "html" or "body" or "*" or ":root" or "head" or "main" or "#app" or "#root") { unsupported++; continue; }
                if (ValidSelector(selector))
                {
                    var hosts = ParseDomainList(domains, ',');
                    if (domains.Length == 0 || hosts != null) cosmetics.Add(new CosmeticRule(hosts, selector, isCosmeticException));
                    else unsupported++;
                }
                else unsupported++;
                continue;
            }

            if (blocks.Count + exceptions.Count >= MaxRules) { unsupported++; continue; }
            var isException = line.StartsWith("@@", StringComparison.Ordinal);
            var body = isException ? line[2..] : line;
            var optionAt = body.LastIndexOf('$');
            var pattern = optionAt >= 0 ? body[..optionAt] : body;
            var optionText = optionAt >= 0 ? body[(optionAt + 1)..] : "";
            if (pattern.Length == 0 || pattern.Length > 512) { unsupported++; continue; }
            if (pattern.Length < 4 && !pattern.StartsWith("||", StringComparison.Ordinal)) { unsupported++; continue; }
            if (!TryOptions(optionText, out var options)) { unsupported++; continue; }
            if (!TryBuildRegex(pattern, options.MatchCase, out var regex, out var hostAnchor)) { unsupported++; continue; }
            var rule = new NetworkRule(regex!, options.MatchCase, LongestLiteral(pattern), hostAnchor, options.Types, options.NegativeTypes, options.ThirdParty, options.Domains, options.Popup, options.Important, trackerSource);
            (isException ? exceptions : blocks).Add(rule);
        }
    }

    static bool ValidSelector(string selector)
    {
        if (selector.Length == 0 || selector.Length > 180) return false;
        if (selector.Contains('{') || selector.Contains('}') || selector.Contains(';') || selector.Contains('\\') ||
            selector.Contains("</", StringComparison.OrdinalIgnoreCase) || selector.Contains(":has", StringComparison.OrdinalIgnoreCase) ||
            selector.Contains(":xpath", StringComparison.OrdinalIgnoreCase) || selector.Contains(":-abp", StringComparison.OrdinalIgnoreCase) ||
            selector.Contains(":remove", StringComparison.OrdinalIgnoreCase) || selector.Contains(":style", StringComparison.OrdinalIgnoreCase) ||
            selector.Contains(":contains", StringComparison.OrdinalIgnoreCase) ||
            selector.Contains("url(", StringComparison.OrdinalIgnoreCase) ||
            selector.Contains("@import", StringComparison.OrdinalIgnoreCase)) return false;
        var downloadWords = new[] { "download", "dlbtn", "getfile", "get-file", "direct-link", "mirror" };
        return !downloadWords.Any(x => selector.Contains(x, StringComparison.OrdinalIgnoreCase));
    }

    static string[]? ParseDomainList(string text, char separator = '|')
    {
        if (text.Length == 0) return Array.Empty<string>();
        var result = new List<string>();
        foreach (var part in text.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var host = part.TrimStart('~').Trim().TrimEnd('.').ToLowerInvariant();
            if (host.Length == 0 || Uri.CheckHostName(host) != UriHostNameType.Dns) return null;
            result.Add((part.StartsWith('~') ? "~" : "") + host);
        }
        return result.ToArray();
    }

    sealed class ParsedOptions
    {
        internal HashSet<ResourceKind>? Types;
        internal HashSet<ResourceKind>? NegativeTypes;
        internal int ThirdParty;
        internal bool MatchCase;
        internal string[]? Domains;
        internal bool Popup;
        internal bool Important;
    }

    static bool TryOptions(string text, out ParsedOptions options)
    {
        options = new ParsedOptions();
        if (text.Length == 0) return true;
        foreach (var raw in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var opt = raw.ToLowerInvariant();
            if (opt is "third-party" or "3p") { options.ThirdParty = 1; continue; }
            if (opt is "~third-party" or "~3p" or "1p") { options.ThirdParty = -1; continue; }
            if (opt == "~1p") { options.ThirdParty = 1; continue; }
            if (opt == "match-case") { options.MatchCase = true; continue; }
            if (opt == "popup") { options.Popup = true; continue; }
            if (opt == "important") { options.Important = true; continue; }
            if (opt.StartsWith("domain="))
            {
                if (options.Domains != null) return false;
                options.Domains = ParseDomainList(raw[7..]);
                if (options.Domains == null || options.Domains.Length == 0) return false;
                continue;
            }
            var negative = opt.StartsWith('~');
            var name = negative ? opt[1..] : opt;
            if (!TryResource(name, out var kind)) return false;
            var target = negative ? (options.NegativeTypes ??= new()) : (options.Types ??= new());
            target.Add(kind);
        }
        return true;
    }

    static bool TryResource(string name, out ResourceKind kind)
    {
        kind = name switch
        {
            "script" => ResourceKind.Script, "image" => ResourceKind.Image, "stylesheet" => ResourceKind.Stylesheet,
            "object" => ResourceKind.Object, "xmlhttprequest" or "xhr" => ResourceKind.XmlHttpRequest, "subdocument" or "frame" => ResourceKind.Subdocument,
            "font" => ResourceKind.Font, "media" => ResourceKind.Media, "websocket" => ResourceKind.WebSocket, "other" => ResourceKind.Other,
            _ => (ResourceKind)(-1)
        };
        return (int)kind >= 0;
    }

    static string? LongestLiteral(string pattern)
    {
        var best = "";
        foreach (var seg in pattern.Split('*', '^', '|'))
            if (seg.Length > best.Length) best = seg;
        return best.Length >= 3 ? best.ToLowerInvariant() : null;
    }

    static bool TryBuildRegex(string pattern, bool matchCase, out string? regex, out string? hostAnchor)
    {
        regex = null;
        hostAnchor = null;
        try
        {
            var b = new StringBuilder();
            if (pattern.StartsWith("||", StringComparison.Ordinal))
            {
                var anchorEnd = pattern.IndexOfAny(AnchorDelimiters, 2);
                var candidate = (anchorEnd < 0 ? pattern[2..] : pattern[2..anchorEnd]).TrimEnd('.').ToLowerInvariant();
                if (candidate.Length > 0 && Uri.CheckHostName(candidate) == UriHostNameType.Dns) hostAnchor = candidate;
                b.Append("^[a-z][a-z0-9+.-]*://([^/?#]*\\.)?");
                pattern = pattern[2..];
            }
            else if (pattern.StartsWith('|')) { b.Append('^'); pattern = pattern[1..]; }
            for (int i = 0; i < pattern.Length; i++)
            {
                var c = pattern[i];
                if (c == '*') b.Append(".*");
                else if (c == '^') b.Append("(?:[^a-zA-Z0-9_.%-]|$)");
                else if (c == '|')
                {
                    if (i == pattern.Length - 1) b.Append('$');
                    else return false;
                }
                else if (c == '\\')
                {
                    if (i + 1 >= pattern.Length) return false;
                    b.Append(Regex.Escape(pattern[++i].ToString()));
                }
                else b.Append(Regex.Escape(c.ToString()));
            }

            regex = b.ToString();
            return true;
        }
        catch { return false; }
    }

    sealed class NetworkRule
    {
        readonly string _pattern;
        readonly bool _matchCase;
        readonly string? _needle;
        Regex? _regex;
        bool _broken;
        Regex? Url
        {
            get
            {
                if (_regex != null || _broken) return _regex;
                try
                {
                    var o = RegexOptions.CultureInvariant;
                    if (!_matchCase) o |= RegexOptions.IgnoreCase;
                    _regex = new Regex(_pattern, o, TimeSpan.FromMilliseconds(25));
                }
                catch { _broken = true; }
                return _regex;
            }
        }
        internal string? HostAnchor { get; }
        readonly HashSet<ResourceKind>? _types, _negativeTypes;
        readonly int _thirdParty;
        readonly string[]? _domains;
        readonly bool _popupOnly;
        internal bool Important { get; }
        internal bool Tracker { get; }
        internal NetworkRule(string pattern, bool matchCase, string? needle, string? hostAnchor, HashSet<ResourceKind>? types, HashSet<ResourceKind>? negativeTypes, int thirdParty, string[]? domains, bool popupOnly, bool important, bool tracker)
        { _pattern = pattern; _matchCase = matchCase; _needle = needle; HostAnchor = hostAnchor; _types = types; _negativeTypes = negativeTypes; _thirdParty = thirdParty; _domains = domains; _popupOnly = popupOnly; Important = important; Tracker = tracker; }
        internal bool Matches(string url, string pageHost, bool thirdParty, ResourceKind kind, bool popup)
        {
            try
            {
                if (_popupOnly && !popup) return false;
                if (_needle != null && url.IndexOf(_needle, StringComparison.OrdinalIgnoreCase) < 0) return false;
                var rx = Url; if (rx == null || !rx.IsMatch(url)) return false;
                if (_thirdParty == 1 && !thirdParty || _thirdParty == -1 && thirdParty) return false;
                if (_types != null && !_types.Contains(kind) || _negativeTypes != null && _negativeTypes.Contains(kind)) return false;
                if (_domains != null)
                {
                    var included = false; var hasInclude = false;
                    foreach (var entry in _domains)
                    {
                        var exclude = entry.StartsWith('~'); var host = exclude ? entry[1..] : entry;
                        var matches = pageHost.Equals(host, StringComparison.OrdinalIgnoreCase) || pageHost.EndsWith("." + host, StringComparison.OrdinalIgnoreCase);
                        if (exclude && matches) return false;
                        if (!exclude) { hasInclude = true; if (matches) included = true; }
                    }
                    if (hasInclude && !included) return false;
                }
                return true;
            }
            catch (RegexMatchTimeoutException) { return false; }
        }
    }

    sealed record CosmeticRule(string[]? Domains, string Selector, bool Exception)
    {
        internal bool Applies(string host)
        {
            if (Domains == null || Domains.Length == 0) return true;
            var hasInclude = false; var included = false;
            foreach (var item in Domains)
            {
                var exclude = item.StartsWith('~'); var domain = exclude ? item[1..] : item;
                var match = host.Equals(domain, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
                if (exclude && match) return false;
                if (!exclude) { hasInclude = true; if (match) included = true; }
            }
            return !hasInclude || included;
        }
    }

    sealed class RuleSet
    {
        internal static readonly RuleSet Empty = new(Array.Empty<NetworkRule>(), Array.Empty<NetworkRule>(), Array.Empty<CosmeticRule>(), 0);
        readonly Dictionary<string, NetworkRule[]> _blockByHost, _exceptionByHost;
        readonly NetworkRule[] _genericBlocks, _genericExceptions;
        readonly CosmeticRule[] _cosmetics;
        internal readonly int _blockCount, _exceptionCount;
        internal int BlockCount => _blockCount;
        internal int ExceptionCount => _exceptionCount;
        internal readonly int Unsupported;
        internal int CosmeticCount => _cosmetics.Length;
        internal RuleSet(NetworkRule[] blocks, NetworkRule[] exceptions, CosmeticRule[] cosmetics, int unsupported)
        {
            var blockIndex = Index(blocks);
            _blockByHost = blockIndex.map;
            _genericBlocks = blockIndex.generic;
            var exceptionIndex = Index(exceptions);
            _exceptionByHost = exceptionIndex.map;
            _genericExceptions = exceptionIndex.generic;
            _cosmetics = cosmetics;
            _blockCount = blocks.Length;
            _exceptionCount = exceptions.Length;
            Unsupported = unsupported;
        }
        static (Dictionary<string, NetworkRule[]> map, NetworkRule[] generic) Index(NetworkRule[] rules)
        {
            var buckets = new Dictionary<string, List<NetworkRule>>(StringComparer.OrdinalIgnoreCase);
            var loose = new List<NetworkRule>();
            foreach (var rule in rules)
            {
                if (string.IsNullOrEmpty(rule.HostAnchor)) { loose.Add(rule); continue; }
                if (!buckets.TryGetValue(rule.HostAnchor, out var list)) buckets[rule.HostAnchor] = list = new List<NetworkRule>();
                list.Add(rule);
            }
            var map = buckets.ToDictionary(x => x.Key, x => x.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
            return (map, loose.ToArray());
        }
        internal IEnumerable<NetworkRule> GetCandidates(string host, bool exceptions)
        {
            var map = exceptions ? _exceptionByHost : _blockByHost;
            var loose = exceptions ? _genericExceptions : _genericBlocks;
            foreach (var rule in loose) yield return rule;
            host = (host ?? "").TrimEnd('.');
            while (host.Length > 0)
            {
                if (map.TryGetValue(host, out var rules)) foreach (var rule in rules) yield return rule;
                var dot = host.IndexOf('.');
                if (dot < 0) break;
                host = host[(dot + 1)..];
            }
        }
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _cosmeticCache = new(StringComparer.OrdinalIgnoreCase);
        internal string CosmeticJsFor(string pageHost)
        {
            pageHost = (pageHost ?? "").ToLowerInvariant();
            if (_cosmeticCache.TryGetValue(pageHost, out var cached)) return cached;

            var exceptions = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in _cosmetics)
                if (rule.Exception && rule.Applies(pageHost)) exceptions.Add(rule.Selector);

            var specific = new List<string>();
            var generic = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in _cosmetics)
            {
                if (rule.Exception || exceptions.Contains(rule.Selector) || !rule.Applies(pageHost)) continue;
                var isSpecific = rule.Domains is { Length: > 0 };
                if (!isSpecific && generic.Count >= 900) continue;
                if (isSpecific && specific.Count >= 900) continue;
                if (!seen.Add(rule.Selector)) continue;
                (isSpecific ? specific : generic).Add(rule.Selector);
            }
            var selectors = specific.Concat(generic).ToArray();
            var js = "";
            if (selectors.Length > 0)
            {
                var json = System.Text.Json.JsonSerializer.Serialize(selectors);

                js = "(function(){try{var css=" + json + ".join(',')+'{display:none!important}';var t=0;var add=function(){t=0;try{var e=document.getElementById('__mt_filter_css');if(!e){e=document.createElement('style');e.id='__mt_filter_css';(document.head||document.documentElement).appendChild(e);}if(e.textContent!==css)e.textContent=css;}catch(x){}};add();if(!window.__mtFilterObserver){window.__mtFilterObserver=new MutationObserver(function(){if(!t)t=setTimeout(add,400);});window.__mtFilterObserver.observe(document.documentElement,{childList:true,subtree:true});}}catch(e){}})();";
            }
            if (_cosmeticCache.Count > 80) _cosmeticCache.Clear();
            _cosmeticCache[pageHost] = js;
            return js;
        }
    }
}
