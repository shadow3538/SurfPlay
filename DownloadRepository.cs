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
                lock (DlJob.All)
                {
                    DlJob.All.Clear();
                    foreach (var job in jobs.OrderByDescending(x => x.CreatedAt))
                    {
                        if (string.IsNullOrEmpty(job.State)) job.State = DlState.Infer(job.Status);
                        job.Status ??= job.State;
                        job.Headers ??= "{}";

                        if (DlState.IsActive(job.State))
                        {
                            job.State = DlState.Failed;
                            job.Status = "Interrupted — retry available";
                            job.UpdatedAt = DateTimeOffset.UtcNow;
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

    public static void NotifyChanged()
    {
        try { Changed?.Invoke(); } catch { }
    }

    static void SaveLockedSnapshot()
    {
        try
        {
            List<DlJob> snapshot;
            lock (DlJob.All) snapshot = DlJob.All.ToList();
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
