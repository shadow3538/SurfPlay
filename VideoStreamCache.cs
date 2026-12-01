using AndroidX.Media3.DataSource;
using AndroidX.Media3.DataSource.Cache;
using AndroidX.Media3.Database;

namespace SurfPlay;

public static class VideoStreamCache
{
    static readonly object Gate = new();
    static SimpleCache? _cache;
    static readonly HashSet<string> Keys = new();
    const long MaxBytes = 256L * 1024 * 1024;

    public static SimpleCache Get()
    {
        lock (Gate)
        {
            if (_cache != null) return _cache;
            var dir = new Java.IO.File(CacheManager.StreamDir);

            try { if (dir.Exists()) Directory.Delete(CacheManager.StreamDir, true); } catch { }
            dir.Mkdirs();
            _cache = new SimpleCache(dir, new LeastRecentlyUsedCacheEvictor(MaxBytes), new StandaloneDatabaseProvider(Platform.AppContext));
            return _cache;
        }
    }

    public static CacheDataSource.Factory Factory(string userAgent) =>
        new CacheDataSource.Factory()
            .SetCache(Get())!
            .SetUpstreamDataSourceFactory(new DefaultHttpDataSource.Factory().SetUserAgent(userAgent)!)!
            .SetFlags(2)!;

    public static string Key(string mediaId, string stream)
    {
        var key = mediaId + "|" + stream;
        lock (Gate) Keys.Add(key);
        return key;
    }

    static string GroupOf(string key)
    {
        var colon = key.IndexOf(':');
        var start = colon < 0 ? 0 : colon + 1;
        var bar = key.IndexOf('|', start);
        return bar < 0 ? key[start..] : key[start..bar];
    }

    public static void KeepOnly(string? mediaId)
    {
        if (string.IsNullOrEmpty(mediaId)) return;
        var keep = GroupOf(mediaId);
        _ = Task.Run(() =>
        {
            try
            {
                string[] old;
                lock (Gate) old = Keys.Where(k => GroupOf(k) != keep).ToArray();
                if (old.Length == 0 || _cache == null) return;
                foreach (var k in old)
                {
                    try { _cache.RemoveResource(k); } catch { }
                    lock (Gate) Keys.Remove(k);
                }
            }
            catch { }
        });
    }

    public static void Clear()
    {
        lock (Gate)
        {
            try { _cache?.Release(); } catch { }
            _cache = null;
            Keys.Clear();
            try { var dir = CacheManager.StreamDir; if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }
}
