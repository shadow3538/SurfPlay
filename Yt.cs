using YoutubeExplode;
using YoutubeExplode.Videos.Streams;

namespace SurfPlay;

public static class Yt
{
    public static readonly YoutubeClient C = new();
    static readonly Dictionary<string, (DateTime t, Task<StreamManifest> m)> Cache = new();
    static readonly TimeSpan Ttl = TimeSpan.FromHours(5);
    static readonly HashSet<string> Pending = new();
    static readonly SemaphoreSlim Gate = new(2, 2);

    static void TrimManifestsLocked(int keep)
    {
        foreach (var k in Cache.Where(x => DateTime.UtcNow - x.Value.t > Ttl).Select(x => x.Key).ToList()) Cache.Remove(k);
        if (Cache.Count > keep)
            foreach (var k in Cache.OrderBy(x => x.Value.t).Take(Cache.Count - keep).Select(x => x.Key).ToList()) Cache.Remove(k);
    }

    public static void TrimManifests(int keep) { lock (Cache) TrimManifestsLocked(keep); }

    public static Task<StreamManifest> Man(string id)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(id, out var c) && DateTime.UtcNow - c.t < Ttl && !c.m.IsFaulted) return c.m;
            if (Cache.Count > 60) TrimManifestsLocked(40);
            var t = Task.Run(async () => await C.Videos.Streams.GetManifestAsync(id));
            Cache[id] = (DateTime.UtcNow, t);
            _ = t.ContinueWith(done =>
            {
                if (done.IsFaulted || done.IsCanceled)
                {
                    lock (Cache)
                        if (Cache.TryGetValue(id, out var current) && ReferenceEquals(current.m, t))
                            Cache.Remove(id);
                }
            }, TaskScheduler.Default);
            return t;
        }
    }

    public static async Task<StreamManifest> RefreshMan(string id)
    {
        var task = C.Videos.Streams.GetManifestAsync(id).AsTask();
        lock (Cache) Cache[id] = (DateTime.UtcNow, task);
        try { return await task; }
        catch
        {
            lock (Cache)
                if (Cache.TryGetValue(id, out var current) && ReferenceEquals(current.m, task))
                    Cache.Remove(id);
            throw;
        }
    }

    public static void Prefetch(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        lock (Cache)
        {
            if (Cache.TryGetValue(id, out var c) &&
                DateTime.UtcNow - c.t < Ttl && !c.m.IsFaulted && !c.m.IsCanceled) return;
            if (!Pending.Add(id)) return;
            if (Pending.Count > 12)
            {
                Pending.Remove(id);
                return;
            }
        }

        _ = Task.Run(async () =>
        {
            var entered = false;
            try
            {
                await WaitBackground();
                await Gate.WaitAsync();
                entered = true;
                await Man(id);
            }
            catch { }
            finally
            {
                if (entered) Gate.Release();
                lock (Cache) Pending.Remove(id);
            }
        });
    }

    static volatile bool _need;

    public static bool PlaybackNeeds { get => _need; set => _need = value; }

    public static async Task WaitBackground()
    {
        for (int i = 0; i < 200 && _need; i++) await Task.Delay(300);
    }

    static readonly HttpClient WarmHttp = new();

    public static async Task Warm()
    {
        try { using var r = await WarmHttp.GetAsync("https://www.youtube.com/generate_204"); } catch { }
    }
}
