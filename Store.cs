using System.Text.Json;

namespace SurfPlay;

public record FeedItem(string Id, string Title, string Channel, string Thumb, DateTime Published)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public DateTime PublishedLocal => Published == default ? default : (Published.Kind == DateTimeKind.Local ? Published : DateTime.SpecifyKind(Published, DateTimeKind.Utc).ToLocalTime());

    public string Sub => Published == default ? Channel : $"{Channel} • {Published.ToLocalTime():dd MMM}";
}

public static class Store
{
    static readonly object Gate = new();

    public static event Action<string>? Changed;

    static string P(string n) => Path.Combine(FileSystem.AppDataDirectory, n + ".json");

    public static List<FeedItem> Load(string n)
    {
        lock (Gate)
        {
            try
            {
                var raw = File.Exists(P(n)) ? File.ReadAllText(P(n)) : "";
                var list = raw.Length > 0 ? JsonSerializer.Deserialize<List<FeedItem>>(SecureData.Unprotect(raw)) ?? new() : new();
                var needsSave = raw.Length > 0 && !SecureData.IsProtected(raw);
                if (n is "hist" or "bhist")
                {
                    var cutoff = DateTime.UtcNow - TimeSpan.FromDays(60);
                    var before = list.Count;
                    list.RemoveAll(x => x.Published == default || x.Published.ToUniversalTime() < cutoff);
                    needsSave |= list.Count != before;
                }
                if (needsSave) Save(n, list);
                return list;
            }
            catch { return new(); }
        }
    }

    public static void Save(string n, List<FeedItem> l)
    {
        lock (Gate)
        {
            var saved = false;
            try
            {
                var path = P(n);
                var temp = path + ".tmp";
                File.WriteAllText(temp, SecureData.Protect(JsonSerializer.Serialize(l)));
                if (File.Exists(path)) File.Move(temp, path, true); else File.Move(temp, path);
                saved = true;
            }
            catch { try { if (File.Exists(P(n) + ".tmp")) File.Delete(P(n) + ".tmp"); } catch { } }
            if (saved) { try { Changed?.Invoke(n); } catch { } }
        }
    }

    public static void PruneExpiredHistory()
    {
        foreach (var name in new[] { "hist", "bhist" })
        {
            var list = Load(name);
            var cutoff = DateTime.UtcNow - TimeSpan.FromDays(60);
            var before = list.Count;
            list.RemoveAll(x => x.Published == default || x.Published.ToUniversalTime() < cutoff);
            if (before != list.Count) Save(name, list);
        }
    }

    public static void Add(string n, FeedItem f, int max = 200)
    {
        lock (Gate)
        {
            var l = Load(n);
            if (n is "hist" or "bhist") l.RemoveAll(x => x.Published == default || DateTime.UtcNow - x.Published.ToUniversalTime() > TimeSpan.FromDays(60));
            l.RemoveAll(x => string.Equals(x.Id, f.Id, StringComparison.OrdinalIgnoreCase));
            l.Insert(0, f);
            if (l.Count > max) l.RemoveRange(max, l.Count - max);
            Save(n, l);
        }
    }

    public static void AddMany(string n, IEnumerable<FeedItem> items, int max = 200)
    {
        lock (Gate)
        {
            var l = Load(n);
            if (n is "hist" or "bhist") l.RemoveAll(x => x.Published == default || DateTime.UtcNow - x.Published.ToUniversalTime() > TimeSpan.FromDays(60));
            foreach (var f in items)
            {
                l.RemoveAll(x => string.Equals(x.Id, f.Id, StringComparison.OrdinalIgnoreCase));
                l.Insert(0, f);
            }
            if (l.Count > max) l.RemoveRange(max, l.Count - max);
            Save(n, l);
        }
    }

    public static void Remove(string n, string id)
    {
        lock (Gate) { var l = Load(n); l.RemoveAll(x => x.Id == id); Save(n, l); }
    }
}
