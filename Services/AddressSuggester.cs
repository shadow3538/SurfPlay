namespace SurfPlay;

public enum SuggestionKind { Search, Go, Bookmark, History, RecentSearch, Paste, CopyLink, ShareLink }

public sealed record AddressSuggestion(string Url, string Title, string Display, SuggestionKind Kind);

public static class AddressSuggester
{
    sealed class Entry
    {
        public string Url = "";
        public string Title = "";
        public string TitleLower = "";
        public string Bare = "";
        public string Host = "";
        public bool IsBookmark;
        public long Ticks;
    }

    static readonly object BuildGate = new();
    static Entry[] _index = Array.Empty<Entry>();
    static int _dirty = 1;

    static AddressSuggester() => Store.Changed += name =>
    {
        if (name is "bhist" or "bm" or "bsearch") Interlocked.Exchange(ref _dirty, 1);
    };

    public static string[] Tokens(string? text)
    {
        var q = (text ?? "").Trim().ToLowerInvariant();
        if (q.StartsWith("https://")) q = q[8..];
        else if (q.StartsWith("http://")) q = q[7..];
        if (q.StartsWith("www.")) q = q[4..];
        return q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    public static Task<List<AddressSuggestion>> QueryAsync(string? text, int max = 5)
    {
        var tokens = Tokens(text);
        if (tokens.Length == 0) return Task.FromResult(new List<AddressSuggestion>());
        return Task.Run(() => Search(tokens, max));
    }

    static List<AddressSuggestion> Search(string[] tokens, int max)
    {
        var index = GetIndex();
        var whole = string.Join(' ', tokens);
        var now = DateTime.UtcNow.Ticks;
        var scored = new List<(Entry E, int Score)>();

        foreach (var e in index)
        {
            var score = 0;
            var ok = true;
            foreach (var t in tokens)
            {
                int s;
                if (e.Host.StartsWith(t, StringComparison.Ordinal)) s = 100;
                else if (e.Bare.StartsWith(t, StringComparison.Ordinal)) s = 90;
                else if (WordStart(e.Host, t)) s = 70;
                else if (WordStart(e.TitleLower, t)) s = 60;
                else if (e.Bare.Contains(t, StringComparison.Ordinal)) s = 40;
                else if (e.TitleLower.Contains(t, StringComparison.Ordinal)) s = 30;
                else { ok = false; break; }
                score += s;
            }
            if (!ok) continue;
            if (e.Host == whole || e.Bare == whole) score += 40;
            if (e.IsBookmark) score += 25;
            if (e.Ticks > 0)
            {
                var days = (now - e.Ticks) / (double)TimeSpan.TicksPerDay;
                score += (int)Math.Max(0, 15 - days * 0.5);
            }
            scored.Add((e, score));
        }

        var result = new List<AddressSuggestion>(max);

        try
        {
            foreach (var item in Store.Load("bsearch")
                         .Where(x => !string.IsNullOrWhiteSpace(x.Id) && tokens.All(t => x.Id.Contains(t, StringComparison.OrdinalIgnoreCase)))
                         .OrderByDescending(x => x.Published))
            {
                result.Add(new AddressSuggestion(UrlInput.SearchUrl(item.Id), item.Id, "Recent search", SuggestionKind.RecentSearch));
                if (result.Count >= max) return result;
            }
        }
        catch { }

        var perHost = new Dictionary<string, int>();
        foreach (var (e, _) in scored.OrderByDescending(x => x.Score).ThenByDescending(x => x.E.Ticks))
        {
            perHost.TryGetValue(e.Host, out var n);
            if (n >= 2) continue;
            perHost[e.Host] = n + 1;
            result.Add(new AddressSuggestion(e.Url, e.Title.Length > 0 ? e.Title : e.Bare, e.Bare,
                e.IsBookmark ? SuggestionKind.Bookmark : SuggestionKind.History));
            if (result.Count >= max) break;
        }
        return result;
    }

    static bool WordStart(string text, string token)
    {
        var from = 0;
        while (from < text.Length)
        {
            var i = text.IndexOf(token, from, StringComparison.Ordinal);
            if (i < 0) return false;
            if (i == 0 || !char.IsLetterOrDigit(text[i - 1])) return true;
            from = i + 1;
        }
        return false;
    }

    static Entry[] GetIndex()
    {
        if (Interlocked.Exchange(ref _dirty, 0) == 0) return Volatile.Read(ref _index);
        lock (BuildGate)
        {
            try
            {
                var map = new Dictionary<string, Entry>(StringComparer.Ordinal);
                void Add(FeedItem f, bool bookmark)
                {
                    if (string.IsNullOrWhiteSpace(f.Id)) return;
                    var bare = Bare(f.Id);
                    if (bare.Length == 0) return;
                    var ticks = f.Published == default ? 0 : f.Published.ToUniversalTime().Ticks;
                    if (map.TryGetValue(bare, out var existing))
                    {
                        existing.IsBookmark |= bookmark;
                        if (ticks > existing.Ticks) existing.Ticks = ticks;
                        if (existing.Title.Length == 0 && !string.IsNullOrWhiteSpace(f.Title)) { existing.Title = f.Title.Trim(); existing.TitleLower = existing.Title.ToLowerInvariant(); }
                        return;
                    }
                    var title = (f.Title ?? "").Trim();
                    var slash = bare.IndexOfAny(new[] { '/', '?', '#' });
                    map[bare] = new Entry
                    {
                        Url = f.Id, Title = title, TitleLower = title.ToLowerInvariant(), Bare = bare,
                        Host = slash < 0 ? bare : bare[..slash], IsBookmark = bookmark, Ticks = ticks
                    };
                }
                foreach (var b in Store.Load("bm")) Add(b, true);
                foreach (var h in Store.Load("bhist")) Add(h, false);
                Volatile.Write(ref _index, map.Values.ToArray());
            }
            catch { Interlocked.Exchange(ref _dirty, 1); }
            return Volatile.Read(ref _index);
        }
    }

    static string Bare(string url)
    {
        var s = url.Trim().ToLowerInvariant();
        if (s.StartsWith("https://")) s = s[8..];
        else if (s.StartsWith("http://")) s = s[7..];
        if (s.StartsWith("www.")) s = s[4..];
        return s.TrimEnd('/');
    }

    public static List<(int Start, int Length)> MatchRanges(string text, string[] tokens)
    {
        var raw = new List<(int Start, int Length)>();
        foreach (var t in tokens)
        {
            if (t.Length == 0) continue;
            var pos = 0;
            while (pos < text.Length)
            {
                var i = text.IndexOf(t, pos, StringComparison.OrdinalIgnoreCase);
                if (i < 0) break;
                raw.Add((i, t.Length));
                pos = i + t.Length;
            }
        }
        raw.Sort();
        var merged = new List<(int Start, int Length)>();
        foreach (var r in raw)
        {
            if (merged.Count > 0)
            {
                var last = merged[^1];
                if (r.Start <= last.Start + last.Length)
                {
                    merged[^1] = (last.Start, Math.Max(last.Start + last.Length, r.Start + r.Length) - last.Start);
                    continue;
                }
            }
            merged.Add(r);
        }
        return merged;
    }
}
