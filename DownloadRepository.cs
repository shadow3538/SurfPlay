using System.Text.Json;

namespace SurfPlay;

public static class DownloadRepository
{
    static readonly object IoLock = new();
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    static bool _loaded;
    public static event Action? Changed;
    static string FilePath => Path.Combine(FileSystem.AppDataDirectory, "download-jobs-v1.json");
    static string BackupPath => FilePath + ".bak";

    public static void LoadOnce()
    {
        lock (IoLock)
        {
            if (_loaded) return;
            _loaded = true;

            List<DlJob>? jobs = null;
            try { jobs = ReadJobs(FilePath); }
            catch { jobs = null; }
            if (jobs == null && File.Exists(BackupPath))
            {
                try
                {
                    jobs = ReadJobs(BackupPath);
                    if (jobs != null && File.Exists(FilePath))
                    {
                        var corrupt = FilePath + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
                        try { File.Move(FilePath, corrupt, true); } catch { }
                    }
                }
                catch { jobs = null; }
            }

            if (jobs != null)
            {
                // Query the media library once for the entire recovery pass instead of
                // rescanning MediaStore separately for every interrupted history item.
                List<FileItem> librarySnapshot;
                try
                {
                    bool needsRecovery = jobs.Any(j =>
                    {
                        var state = string.IsNullOrEmpty(j.State) ? DlState.Infer(j.Status) : j.State;
                        return DlState.IsActive(state) || state == DlState.Failed;
                    });
                    librarySnapshot = needsRecovery ? LibraryFiles.List() : new List<FileItem>();
                }
                catch { librarySnapshot = new List<FileItem>(); }
                lock (DlJob.All)
                {
                    DlJob.All.Clear();
                    foreach (var job in jobs.OrderByDescending(x => x.CreatedAt))
                    {
                        if (string.IsNullOrEmpty(job.State)) job.State = DlState.Infer(job.Status);
                        job.Status ??= job.State;
                        job.Headers ??= "{}";

                        // A file may have been fully saved just before the app stopped.
                        // Reconcile its durable output before marking an interrupted job failed.
                        if (DlState.IsActive(job.State) || job.State == DlState.Failed)
                        {
                            if (DownloadService.HasVerifiedOutput(job, librarySnapshot))
                            {
                                job.State = DlState.Completed;
                                job.Status = "Completed · recovered from saved file";
                                job.Pct = 100;
                                if (job.BytesTotal > 0) job.BytesDone = job.BytesTotal;
                                job.UpdatedAt = DateTimeOffset.UtcNow;
                            }
                            else if (DlState.IsActive(job.State))
                            {
                                job.State = DlState.Failed;
                                job.Status = "Interrupted — retry available";
                                job.UpdatedAt = DateTimeOffset.UtcNow;
                            }
                        }
                        job.SpeedBps = 0;
                        job.EtaSeconds = -1;
                        DlJob.All.Add(job);
                    }
                }
                SaveLockedSnapshot();
            }
        }
    }

    static List<DlJob>? ReadJobs(string path)
    {
        if (!File.Exists(path)) return null;
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<List<DlJob>>(json, JsonOptions)
            ?? throw new InvalidDataException("Download history is empty or invalid.");
    }

    public static int ClearFinished()
    {
        LoadOnce();
        List<DlJob> removed;
        lock (DlJob.All)
        {
            removed = DlJob.All.Where(j => DlState.IsFinished(j.State)).ToList();
            foreach (var job in removed) DlJob.All.Remove(job);
        }
        foreach (var job in removed) DownloadService.DiscardPartialData(job);
        Save();
        return removed.Count;
    }

    public static void Save()
    {
        LoadOnce();
        lock (IoLock) SaveLockedSnapshot();
        NotifyChanged();
    }

    public static void ClearPrivateJobs(string privateSessionId)
    {
        if (string.IsNullOrWhiteSpace(privateSessionId)) return;
        LoadOnce();
        List<DlJob> discard;
        lock (DlJob.All)
        {
            discard = DlJob.All.Where(job => job.IsPrivate && job.PrivateSessionId == privateSessionId &&
                (DlState.IsFinished(job.State) || job.State == DlState.Paused)).ToList();
            foreach (var job in discard) DlJob.All.Remove(job);
        }
        foreach (var job in discard) DownloadService.DiscardPartialData(job);
        Save();
    }

    public static void NotifyChanged()
    {
        try { Changed?.Invoke(); } catch { }
    }

    static void SaveLockedSnapshot()
    {
        try
        {
            List<DlJob> snapshot;
            lock (DlJob.All) snapshot = DlJob.All.Where(job => !job.IsPrivate).ToList();
            var directory = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(directory);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(snapshot, JsonOptions));

            if (File.Exists(FilePath)) File.Copy(FilePath, BackupPath, true);
            File.Move(temp, FilePath, true);
        }
        catch
        {
        }
    }
}
