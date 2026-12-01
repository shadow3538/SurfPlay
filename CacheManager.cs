namespace SurfPlay;

public static class CacheManager
{
    public static string StreamDir => Path.Combine(FileSystem.CacheDirectory, "yt-stream-cache");
    public static string IconDir => Path.Combine(FileSystem.CacheDirectory, "favicons");

    static readonly TimeSpan TempMaxAge = TimeSpan.FromDays(7);
    static readonly TimeSpan IconMaxAge = TimeSpan.FromDays(45);

    public static string SizeLabel { get; private set; } = "";

    public static string Format(long bytes) =>
        bytes < 1024 * 1024 ? (bytes / 1024) + " KB" : bytes < 1024L * 1024 * 1024 ? (bytes / (1024 * 1024)) + " MB" : (bytes / (1024.0 * 1024 * 1024)).ToString("0.0") + " GB";

    static long DirSize(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return 0;
            long n = 0;
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories)) n += f.Length;
            return n;
        }
        catch { return 0; }
    }

    static bool IsTempName(string name) =>
        name.StartsWith("download_", StringComparison.Ordinal) || name.StartsWith("hls_", StringComparison.Ordinal) ||
        name.StartsWith("segments_", StringComparison.Ordinal) || name.EndsWith(".part", StringComparison.Ordinal) ||
        name.EndsWith(".a.mp4", StringComparison.Ordinal) || name.EndsWith(".v.mp4", StringComparison.Ordinal) ||
        name.EndsWith(".m.mp4", StringComparison.Ordinal) || name.EndsWith(".out.mp4", StringComparison.Ordinal) ||
        name.EndsWith(".hls.ts", StringComparison.Ordinal);

    static IEnumerable<FileSystemInfo> TempEntries()
    {
        var root = new DirectoryInfo(FileSystem.CacheDirectory);
        if (!root.Exists) yield break;
        foreach (var e in root.EnumerateFileSystemInfos())
            if (IsTempName(e.Name)) yield return e;
    }

    static bool DownloadsBusy()
    {
        try { lock (DlJob.All) return DlJob.All.Any(j => j.IsActive || j.State == DlState.Paused); }
        catch { return false; }
    }

    public static async Task RefreshAsync()
    {
        var total = await Task.Run(() =>
        {
            long n = DirSize(StreamDir) + DirSize(IconDir);
            foreach (var e in TempEntries()) n += e is FileInfo f ? f.Length : DirSize(e.FullName);
            return n;
        }).ConfigureAwait(false);
        SizeLabel = Format(total);
    }

    public static async Task<(bool ok, string message)> ClearAsync()
    {
        if (PlaybackState.Current != PlayState.Stopped)
            return (false, "A video is loaded. Close the player first, then clear the cache.");
        var keptDownloads = DownloadsBusy();
        await Task.Run(() =>
        {
            VideoStreamCache.Clear();
            try { if (Directory.Exists(IconDir)) Directory.Delete(IconDir, true); } catch { }
            if (!keptDownloads)
                foreach (var e in TempEntries())
                    try { if (e is DirectoryInfo d) d.Delete(true); else e.Delete(); } catch { }
        }).ConfigureAwait(false);
        Yt.TrimManifests(0);
        await RefreshAsync().ConfigureAwait(false);
        return (true, keptDownloads ? "Cache cleared. Files of unfinished downloads were kept." : "Cache cleared.");
    }

    public static void StartupMaintenance()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                var now = DateTime.UtcNow;

                foreach (var e in TempEntries())
                    if (now - e.LastWriteTimeUtc > TempMaxAge)
                        try { if (e is DirectoryInfo d) d.Delete(true); else e.Delete(); } catch { }

                if (Directory.Exists(IconDir))
                    foreach (var f in new DirectoryInfo(IconDir).EnumerateFiles())
                        if (now - f.LastWriteTimeUtc > IconMaxAge) try { f.Delete(); } catch { }
                await RefreshAsync().ConfigureAwait(false);
            }
            catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Cache", ex.GetType().Name); }
        });
    }

    public static void OnTrimMemory(Android.Content.TrimMemory level)
    {
        try
        {
            var l = (int)level;

            Favicons.TrimMemory();
            var critical = l >= (int)Android.Content.TrimMemory.RunningCritical;
            Yt.TrimManifests(critical ? 2 : l >= (int)Android.Content.TrimMemory.RunningLow ? 8 : 24);
            if (critical)
                GC.Collect(2, GCCollectionMode.Optimized, false);
            else if (l >= (int)Android.Content.TrimMemory.RunningLow)
                GC.Collect(1, GCCollectionMode.Optimized, false);
        }
        catch { }
    }
}
