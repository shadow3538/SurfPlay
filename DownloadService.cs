using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media;
using Android.OS;
using Android.Provider;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using Java.Nio;
using YoutubeExplode;
using YoutubeExplode.Videos.Streams;

namespace SurfPlay;

[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeDataSync)]
public class DownloadService : Service
{
    sealed class DuplicateDownloadDeclinedException : Exception { }

    public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> ReplaceNames = new();

    static void DeleteExistingLibraryFile(string name)
    {
        try
        {
            foreach (var f in LibraryFiles.List().Where(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    if (!string.IsNullOrEmpty(f.Path)) { if (File.Exists(f.Path)) File.Delete(f.Path); }
                    else Platform.AppContext.ContentResolver?.Delete(Android.Net.Uri.Parse(f.Uri)!, null, null);
                }
                catch {   }
            }
        }
        catch { }
    }
    public const string ActionCancel = "surfplay.download.cancel";
    public const string ActionPause = "surfplay.download.pause";

    const string Ch = "dl";
    const int MaxParallelDownloads = 2;
    const int HlsSegmentAttempts = 3;
    const int BufferSize = 81920;
    static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(45);
    static readonly SemaphoreSlim Gate = new(MaxParallelDownloads, MaxParallelDownloads);
    static readonly ConcurrentDictionary<string, JobCtl> ActiveJobs = new();
    static bool _swept;
    static readonly object MediaStoreNameGate = new();

    int _active;
    long _lastNotify;
    string _doneText = "Download finished";

    sealed class JobCtl
    {
        public readonly CancellationTokenSource Cts = new();
        public volatile bool Pause;
    }

    public static void RequestCancel(string workId) => SendControl(ActionCancel, workId);
    public static void RequestPause(string workId) => SendControl(ActionPause, workId);

    static void SendControl(string action, string workId)
    {
        var ctx = Platform.AppContext;
        var intent = new Intent(ctx, typeof(DownloadService));
        intent.SetAction(action);
        intent.PutExtra("work_id", workId);
        ctx.StartService(intent);
    }

    public static async Task<bool> LaunchAsync(Intent intent, string? startedLabel = null)
    {
        if (!await SurfPlayStorage.EnsureAccessAsync()) return false;
        Platform.AppContext.StartForegroundService(intent);
        if (startedLabel != null) _ = App.DownloadStarted(startedLabel);
        return true;
    }

    public static void Restart(DlJob j)
    {
        var ctx = Platform.AppContext;
        var it = new Intent(ctx, typeof(DownloadService));
        if (j.Url != null) { if (j.AudioUrl != null) it.PutExtra("audio_url", j.AudioUrl); if (j.ExtractAudio) it.PutExtra("extract_audio", true); it.PutExtra("url", j.Url); it.PutExtra("ref", j.Ref ?? ""); it.PutExtra("headers", j.Headers ?? "{}"); if (j.FileName != null) it.PutExtra("fn", j.FileName); }
        else if (j.LocalPath != null)
        {
            if (!File.Exists(j.LocalPath)) { Toast("This browser-made file is no longer available. Download it again from the website."); return; }
            it.PutExtra("local", j.LocalPath); it.PutExtra("fn", j.FileName ?? j.Title); it.PutExtra("mime", j.LocalMime ?? "application/octet-stream");
        }
        else { it.PutExtra("id", j.Id); it.PutExtra("h", j.H); it.PutExtra("ab", j.Ab); }
        it.PutExtra("t", j.Title);
        it.PutExtra("wifi", j.Wifi);
        it.PutExtra("work_id", j.WorkId);
        _ = LaunchAsync(it);
    }

    public override IBinder? OnBind(Intent? intent) => null;

    PendingIntent OpenList()
    {
        var open = new Intent(this, typeof(MainActivity));
        open.AddFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        open.PutExtra("open_downloads", true);
        return PendingIntent.GetActivity(this, 11, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;
    }

    Notification BuildNotification(string text, int pct, bool ongoing = true) =>
        new Notification.Builder(this, Ch).SetContentTitle("SurfPlay Downloads").SetContentText(text).SetContentIntent(OpenList())
            .SetSmallIcon(ongoing ? Android.Resource.Drawable.StatSysDownload : Android.Resource.Drawable.StatSysDownloadDone).SetOngoing(ongoing)
            .SetProgress(ongoing ? 100 : 0, ongoing ? pct : 0, false).Build()!;

    NotificationManager? Notifications => GetSystemService(NotificationService) as NotificationManager;

    void Notify(bool force)
    {
        var now = System.Environment.TickCount64;
        if (!force && now - Interlocked.Read(ref _lastNotify) < 1000) return;
        Interlocked.Exchange(ref _lastNotify, now);

        List<DlJob> running;
        lock (DlJob.All) running = DlJob.All.Where(x => x.IsActive).ToList();
        if (running.Count == 0) return;

        string text; int pct;
        if (running.Count == 1)
        {
            var j = running[0];
            var parts = new List<string> { j.Title };
            if (j.State == DlState.Downloading && j.Pct > 0) parts.Add(j.Pct + "%");
            var speed = DlState.Speed(j.SpeedBps);
            if (speed.Length > 0) parts.Add(speed);
            text = string.Join(" · ", parts);
            pct = j.Pct;
        }
        else
        {
            var speed = DlState.Speed(running.Sum(x => x.SpeedBps));
            text = running.Count + " downloads" + (speed.Length > 0 ? " · " + speed : "");
            pct = (int)running.Average(x => x.Pct);
        }
        Notifications?.Notify(1, BuildNotification(text, pct));
    }

    void SetState(DlJob job, string state, string status, bool save = true)
    {
        job.State = state;
        job.Status = status;
        job.UpdatedAt = DateTimeOffset.UtcNow;
        if (!DlState.IsActive(state)) { job.SpeedBps = 0; job.EtaSeconds = -1; }
        if (save) DownloadRepository.Save();
        Notify(true);
    }

    static void Toast(string message, ToastKind kind = ToastKind.Error) => AppToast.Show(message, kind);

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (intent == null) { StopSelf(); return StartCommandResult.NotSticky; }

        if (intent.Action == ActionCancel || intent.Action == ActionPause)
        {
            HandleControl(intent.GetStringExtra("work_id") ?? "", intent.Action == ActionPause);
            if (Volatile.Read(ref _active) == 0) StopSelf();
            return StartCommandResult.NotSticky;
        }

        Notifications?.CreateNotificationChannel(new NotificationChannel(Ch, "Downloads", NotificationImportance.Low));
        try { StartForeground(1, BuildNotification("Starting…", 0), ForegroundService.TypeDataSync); }
        catch (Exception ex)
        {
            Toast("Could not start the download service: " + ex.Message);
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        var url = intent.GetStringExtra("url");
        var id = intent.GetStringExtra("id");
        var local = intent.GetStringExtra("local");

        if (local != null && !IsOwnCacheFile(local)) local = null;
        if (url == null && id == null && local == null) { FinishIfIdle(); return StartCommandResult.NotSticky; }

        DownloadRepository.LoadOnce();
        if (!_swept) { _swept = true; _ = Task.Run(SweepStaleCache); }

        var title = intent.GetStringExtra("t") ?? id ?? "Download";
        var requestedWorkId = intent.GetStringExtra("work_id");
        var job = new DlJob
        {
            Title = title, Id = id, Url = url,
            H = intent.GetIntExtra("h", 0), Ab = intent.GetLongExtra("ab", 0),
            Wifi = intent.GetBooleanExtra("wifi", false),
            AllowDuplicate = intent.GetBooleanExtra("allow_duplicate", false),
            Ref = intent.GetStringExtra("ref") ?? "",
            AudioUrl = intent.GetStringExtra("audio_url"),
            ExtractAudio = intent.GetBooleanExtra("extract_audio", false),
            Headers = intent.GetStringExtra("headers") ?? "{}",
            FileName = intent.GetStringExtra("fn"),
            LocalPath = local, LocalMime = intent.GetStringExtra("mime"),
            State = DlState.Queued, Status = "Waiting in queue"
        };

        var duplicate = false;
        lock (DlJob.All)
        {
            DlJob? previous = null;
            if (!string.IsNullOrWhiteSpace(requestedWorkId))
            {
                previous = DlJob.All.FirstOrDefault(x => x.WorkId == requestedWorkId);
                if (ActiveJobs.ContainsKey(requestedWorkId)) duplicate = true;
            }
            if (!duplicate)
                duplicate = DlJob.All.Any(x => x.WorkId != requestedWorkId && (x.IsActive || x.State == DlState.Paused) && SameTarget(x, job));
            if (!duplicate)
            {
                if (previous != null)
                {
                    job.WorkId = previous.WorkId;
                    job.CreatedAt = previous.CreatedAt;
                    job.ETag = previous.ETag;
                    job.LastModified = previous.LastModified;
                    DlJob.All.Remove(previous);
                }
                DlJob.All.Insert(0, job);
            }
        }

        if (duplicate)
        {
            Toast("This download is already in the list.", ToastKind.Info);
            FinishIfIdle();
            return StartCommandResult.NotSticky;
        }

        DownloadRepository.Save();
        var ctl = new JobCtl();
        ActiveJobs[job.WorkId] = ctl;
        Interlocked.Increment(ref _active);
        Notify(true);
        _ = Task.Run(() => RunJobAsync(job, ctl));
        return StartCommandResult.NotSticky;
    }

    static bool SameTarget(DlJob a, DlJob b) =>
        a.LocalPath != null || b.LocalPath != null
            ? string.Equals(a.LocalPath, b.LocalPath, StringComparison.Ordinal)
            : a.Url != null || b.Url != null
            ? string.Equals(a.Url, b.Url, StringComparison.Ordinal)
            : a.Id == b.Id && a.H == b.H && a.Ab == b.Ab;

    void FinishIfIdle()
    {
        if (Volatile.Read(ref _active) != 0) return;
        StopForeground(StopForegroundFlags.Remove);
        StopSelf();
    }

    void HandleControl(string workId, bool pause)
    {
        if (ActiveJobs.TryGetValue(workId, out var ctl))
        {
            ctl.Pause = pause;
            try { ctl.Cts.Cancel(); } catch (ObjectDisposedException) { }
            return;
        }
        if (pause) return;
        DlJob? target;
        lock (DlJob.All) target = DlJob.All.FirstOrDefault(x => x.WorkId == workId);
        if (target != null && (target.State == DlState.Paused || target.State == DlState.Queued))
        {
            DiscardPartialData(target);
            SetState(target, DlState.Cancelled, "Cancelled");
        }
    }

    async Task RunJobAsync(DlJob job, JobCtl ctl)
    {
        var token = ctl.Cts.Token;
        var gateHeld = false;
        try
        {
            await Gate.WaitAsync(token);
            gateHeld = true;
            token.ThrowIfCancellationRequested();
            SetState(job, DlState.Running, "Starting");
            if (job.Wifi && !NetworkManager.IsWifi) throw new IOException("Wi-Fi is not connected");
            if (!SurfPlayStorage.HasAccess) throw new IOException("Storage access is not allowed. Turn on All files access for SurfPlay, then retry.");
            if (job.LocalPath != null) await RunLocal(job, token);
            else if (job.Url != null) await RunUrl(job, token);
            else await RunYoutube(job, token);

            job.Pct = 100;
            _doneText = "Download finished";
            SetState(job, DlState.Completed, "Completed");
            AppToast.Banner("Download complete", string.IsNullOrWhiteSpace(job.Title) ? "File saved" : job.Title, ToastKind.Success, () => _ = NavigationService.OpenDownloads());
        }
        catch (DuplicateDownloadDeclinedException)
        {
            DiscardPartialData(job);
            SetState(job, DlState.Cancelled, "Cancelled · duplicate not saved");
            _doneText = "Duplicate download skipped";
        }
        catch (System.OperationCanceledException) when (ctl.Cts.IsCancellationRequested)
        {
            if (ctl.Pause && job.CanPause)
            {
                SetState(job, DlState.Paused, "Paused");
            }
            else
            {
                DiscardPartialData(job);
                SetState(job, DlState.Cancelled, "Cancelled");
            }
        }
        catch (Exception e)
        {
            var message = FriendlyError(e);
            SetState(job, DlState.Failed, "Failed: " + message);
            AppToast.Banner("Download failed", message, ToastKind.Error, () => _ = NavigationService.OpenDownloads());
        }
        finally
        {
            ActiveJobs.TryRemove(job.WorkId, out _);
            ctl.Cts.Dispose();
            DownloadRepository.Save();
            if (gateHeld) Gate.Release();
            if (Interlocked.Decrement(ref _active) == 0)
            {
                StopForeground(StopForegroundFlags.Remove);
                Notifications?.Notify(2, BuildNotification(_doneText, 0, false));
                StopSelf();
            }
        }
    }

    static string FriendlyError(Exception e) => e switch
    {
        HttpRequestException { StatusCode: { } code } => $"The server returned {(int)code}. Try again later.",
        HttpRequestException => "Network connection lost. Retry to continue.",
        System.Net.Sockets.SocketException => "Network connection lost. Retry to continue.",
        System.OperationCanceledException => "The connection stalled. Retry to continue.",
        IOException { InnerException: System.Net.Sockets.SocketException } => "Network connection lost. Retry to continue.",
        _ => e.Message
    };

    static string CacheRoot => Platform.AppContext.CacheDir?.AbsolutePath ?? Path.GetTempPath();

    static string PartPath(string url)
    {
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url)))[..20];
        return Path.Combine(CacheRoot, "download_" + key + ".part");
    }

    static string HlsRoot(string workId) => Path.Combine(CacheRoot, "hls_" + workId);
    static string SegmentsRoot(string workId) => Path.Combine(CacheRoot, "segments_" + workId);

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    public static void DiscardPartialData(DlJob job)
    {
        try
        {
            if (job.Url != null) TryDelete(PartPath(job.Url));
            if (job.LocalPath != null && IsOwnCacheFile(job.LocalPath) && job.State != DlState.Completed) TryDelete(job.LocalPath);
            var hls = HlsRoot(job.WorkId);
            if (Directory.Exists(hls)) Directory.Delete(hls, true);
            var segments = SegmentsRoot(job.WorkId);
            if (Directory.Exists(segments)) Directory.Delete(segments, true);
            foreach (var suffix in new[] { ".a.mp4", ".v.mp4", ".m.mp4", ".out.mp4", ".hls.ts" })
                TryDelete(Path.Combine(CacheRoot, job.WorkId + suffix));
        }
        catch { }
    }

    static void SweepStaleCache()
    {
        try
        {
            var keep = new HashSet<string>(StringComparer.Ordinal);
            var keepLocal = new HashSet<string>(StringComparer.Ordinal);
            lock (DlJob.All)
            {
                foreach (var j in DlJob.All)
                {
                    if (j.State == DlState.Completed || j.State == DlState.Cancelled) continue;
                    keep.Add("hls_" + j.WorkId);
                    if (j.LocalPath != null) keepLocal.Add(j.LocalPath);
                    if (j.Url != null) keep.Add(Path.GetFileName(PartPath(j.Url)));
                }
            }
            var root = new DirectoryInfo(CacheRoot);
            var partialCutoff = DateTime.UtcNow.AddDays(-7);
            foreach (var d in root.GetDirectories("hls_*"))
                if (!keep.Contains(d.Name) && d.LastWriteTimeUtc < partialCutoff) d.Delete(true);
            foreach (var d in root.GetDirectories("segments_*"))
                if (d.LastWriteTimeUtc < partialCutoff) { try { d.Delete(true); } catch { } }
            foreach (var f in root.GetFiles("download_*.part"))
                if (!keep.Contains(f.Name) && f.LastWriteTimeUtc < partialCutoff) f.Delete();
            var tempCutoff = DateTime.UtcNow.AddDays(-1);
            try
            {
                var blobDir = Path.Combine(CacheRoot, "blob_downloads");
                if (Directory.Exists(blobDir))
                    foreach (var f in new DirectoryInfo(blobDir).GetFiles())
                        if (f.LastWriteTimeUtc < tempCutoff && !keepLocal.Contains(f.FullName)) f.Delete();
            }
            catch { }
            foreach (var pattern in new[] { "*.a.mp4", "*.v.mp4", "*.m.mp4", "*.out.mp4", "*.hls.ts" })
                foreach (var f in root.GetFiles(pattern))
                    if (f.LastWriteTimeUtc < tempCutoff) f.Delete();
        }
        catch {   }
    }

    static void EnsureSpace(long needed)
    {
        if (needed <= 0) return;
        long available;
        try { using var fs = new StatFs(CacheRoot); available = fs.AvailableBytes; }
        catch { return; }
        if (available < needed)
            throw new IOException($"Not enough free storage. About {DlState.Bytes(needed)} is needed.");
    }

    static string SafeName(string title)
    {
        var s = CleanName(title ?? "");
        if (s.Length > 120) s = s[..120].TrimEnd();
        return s.Length == 0 ? "download" : s;
    }

    static async Task<string> SaveToLibrary(DlJob job, string name, string mime, string source, CancellationToken ct)
    {
        var replace = false;
        if (ReplaceNames.TryRemove(name.ToLowerInvariant(), out _)) { replace = true; job.AllowDuplicate = true; }
        else if (!job.AllowDuplicate)
        {
            var exists = false;
            try { exists = LibraryFiles.List().Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)); } catch { }
            if (exists && App.Host is { } host)
            {
                var choice = 0;
                try
                {
                    choice = await MainThread.InvokeOnMainThreadAsync(() => PremiumDialog.ChooseAsync(host,
                        "File already exists", $"{name} is already in your downloads.", new[] { "Keep both", "Replace", "Cancel" }, 2));
                }
                catch {   }
                if (choice < 0 || choice > 1) throw new DuplicateDownloadDeclinedException();
                replace = choice == 1;
                job.AllowDuplicate = true;
            }
        }
        if (SurfPlayStorage.PrivateDownloads)
        {
            var privateDir = SurfPlayStorage.PrivateDir;
            Directory.CreateDirectory(privateDir);
            var privateTemp = Path.Combine(privateDir, "." + Guid.NewGuid().ToString("N") + ".part");
            try
            {
                await using (var output = new FileStream(privateTemp, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, true))
                await using (var input = File.OpenRead(source))
                    await input.CopyToAsync(output, BufferSize, ct);
                if (replace) DeleteExistingLibraryFile(name);
                var privatePath = SurfPlayStorage.MoveToUniquePath(privateTemp, privateDir, name);
                job.OutputPath = privatePath;
                return privatePath;
            }
            catch { TryDelete(privateTemp); throw; }
        }
        if (SurfPlayStorage.UsesMediaStoreFallback)
        {
            if (replace) DeleteExistingLibraryFile(name);
            await SaveViaMediaStore(name, mime, source, ct);
            return "";
        }
        if (!SurfPlayStorage.HasAccess) throw new IOException("Storage access is not allowed. Turn on All files access for SurfPlay and retry.");

        var dir = SurfPlayStorage.DirFor(name, mime);
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, "." + Guid.NewGuid().ToString("N") + ".part");
        try
        {
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, true))
            await using (var input = File.OpenRead(source))
                await input.CopyToAsync(output, BufferSize, ct);

            if (replace) DeleteExistingLibraryFile(name);
            var finalPath = SurfPlayStorage.MoveToUniquePath(temp, dir, name);
            SurfPlayStorage.Scan(finalPath, mime);
            job.OutputPath = finalPath;
            return finalPath;
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    static async Task SaveViaMediaStore(string name, string mime, string source, CancellationToken ct)
    {
        var resolver = Platform.AppContext.ContentResolver ?? throw new IOException("Storage is unavailable");
        Android.Net.Uri? collection; string relative;
        if (SurfPlayStorage.DirFor(name, mime) == SurfPlayStorage.AudioDir) { collection = MediaStore.Audio.Media.ExternalContentUri; relative = "Music/SurfPlay/audio"; }
        else if (SurfPlayStorage.DirFor(name, mime) == SurfPlayStorage.VideoDir) { collection = MediaStore.Video.Media.ExternalContentUri; relative = "Movies/SurfPlay/video"; }
        else { collection = MediaStore.Files.GetContentUri("external"); relative = "Documents/SurfPlay/other"; }
        if (collection == null) throw new IOException("Storage is unavailable");

        Android.Net.Uri uri;
        lock (MediaStoreNameGate)
        {
            var existingNames = LibraryFiles.List().Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var displayName = name;
            if (existingNames.Contains(displayName))
            {
                var stem = Path.GetFileNameWithoutExtension(name);
                var ext = Path.GetExtension(name);
                for (var i = 1; i < 1000; i++)
                {
                    var candidate = $"{stem} ({i}){ext}";
                    if (!existingNames.Contains(candidate)) { displayName = candidate; break; }
                }
            }
            var values = new ContentValues();
            values.Put(MediaStore.IMediaColumns.DisplayName, displayName);
            values.Put(MediaStore.IMediaColumns.MimeType, mime);
            values.Put(MediaStore.IMediaColumns.RelativePath, relative);
            values.Put("is_pending", 1);
            uri = resolver.Insert(collection, values) ?? throw new IOException("Could not create the output file");
        }
        try
        {
            await using (var output = resolver.OpenOutputStream(uri) ?? throw new IOException("Could not open the output file"))
            await using (var input = File.OpenRead(source))
                await input.CopyToAsync(output, BufferSize, ct);
            var done = new ContentValues();
            done.Put("is_pending", 0);
            resolver.Update(uri, done, null, null);
        }
        catch
        {
            try { resolver.Delete(uri, null, null); } catch { }
            throw;
        }
    }

    async Task RunYoutube(DlJob job, CancellationToken ct)
    {
        var id = job.Id ?? throw new InvalidOperationException("Missing video id");
        var title = job.Title;
        var h = job.H;
        job.CanPause = false;
        var yt = Yt.C;
        var m = await Yt.Man(id);
        ct.ThrowIfCancellationRequested();

        var safe = SafeName(title);
        var ap = Path.Combine(CacheRoot, job.WorkId + ".a.mp4");
        var vp = Path.Combine(CacheRoot, job.WorkId + ".v.mp4");
        var mp = Path.Combine(CacheRoot, job.WorkId + ".m.mp4");
        DlProgress? progress = null;
        try
        {
            AudioOnlyStreamInfo? audio = Pick.Audios(m).Any() ? Pick.Audio(m, job.Ab) : null;

            if (h == 0)
            {
                if (audio == null) throw new IOException("No audio stream is available");
                var size = audio.Size.Bytes;
                EnsureSpace(size * 2 + 20_000_000);
                SetState(job, DlState.Downloading, "Downloading", false);
                var tracker = new DlProgress(job, () => Notify(false));
                progress = tracker;
                await yt.Videos.Streams.DownloadAsync(audio, ap, new Progress<double>(p => tracker.Report((long)(p * size), size)), ct);
                tracker.Stop();
                SetState(job, DlState.Merging, "Saving file");
                await SaveToLibrary(job, safe + ".m4a", "audio/mp4", ap, ct);
                job.BytesDone = job.BytesTotal = size;
                return;
            }

            var option = Pick.Get(m, h, true);
            var video = option.V;
            var name = $"{safe}_{video.VideoQuality.MaxHeight}p.mp4";

            if (option.A == null)
            {
                var size = video.Size.Bytes;
                EnsureSpace(size * 2 + 20_000_000);
                SetState(job, DlState.Downloading, "Downloading", false);
                var tracker = new DlProgress(job, () => Notify(false));
                progress = tracker;
                await yt.Videos.Streams.DownloadAsync(video, mp, new Progress<double>(p => tracker.Report((long)(p * size), size)), ct);
                tracker.Stop();
                SetState(job, DlState.Merging, "Saving file");
                await SaveToLibrary(job, name, "video/mp4", mp, ct);
                job.BytesDone = job.BytesTotal = size;
                return;
            }

            var a = option.A;
            long videoBytes = video.Size.Bytes, audioBytes = a.Size.Bytes, totalBytes = videoBytes + audioBytes;
            EnsureSpace(totalBytes * 2 + 20_000_000);
            SetState(job, DlState.Downloading, "Downloading", false);
            var mergeTracker = new DlProgress(job, () => Notify(false));
            progress = mergeTracker;
            await yt.Videos.Streams.DownloadAsync(video, vp, new Progress<double>(p => mergeTracker.Report((long)(p * videoBytes), totalBytes)), ct);
            await yt.Videos.Streams.DownloadAsync(a, ap, new Progress<double>(p => mergeTracker.Report(videoBytes + (long)(p * audioBytes), totalBytes)), ct);
            mergeTracker.Stop();
            ct.ThrowIfCancellationRequested();

            SetState(job, DlState.Merging, "Merging audio and video");
            var merged = Path.Combine(CacheRoot, job.WorkId + ".out.mp4");
            try
            {
                Merge(vp, ap, merged);
                ct.ThrowIfCancellationRequested();
                SetState(job, DlState.Merging, "Saving file");
                await SaveToLibrary(job, name, "video/mp4", merged, ct);
            }
            finally { TryDelete(merged); }
            job.BytesDone = job.BytesTotal = totalBytes;
        }
        finally
        {
            progress?.Stop();
            TryDelete(ap); TryDelete(vp); TryDelete(mp);
        }
    }

    async Task RunMuxedUrls(DlJob job, CancellationToken ct)
    {
        var videoUrl = job.Url!;
        var audioUrl = job.AudioUrl!;
        job.CanPause = false;
        var safe = SafeName(job.Title);
        var vp = Path.Combine(CacheRoot, job.WorkId + ".fv.mp4");
        var ap = Path.Combine(CacheRoot, job.WorkId + ".fa.mp4");
        var merged = Path.Combine(CacheRoot, job.WorkId + ".fm.mp4");
        DlProgress? progress = null;
        try
        {
            using var http = CreateClient(job.Ref, job.Headers, includeCookie: false);
            SetState(job, DlState.Downloading, "Downloading", false);
            var total = await RemoteLength(http, videoUrl, ct) + await RemoteLength(http, audioUrl, ct);
            EnsureSpace(Math.Max(total, 30_000_000) * 2 + 20_000_000);
            var tracker = new DlProgress(job, () => Notify(false));
            progress = tracker;
            long done = 0;
            void Count(long n) { done += n; tracker.Report(done, Math.Max(total, done)); }
            await CopyUrlToFile(http, videoUrl, vp, Count, ct);
            await CopyUrlToFile(http, audioUrl, ap, Count, ct);
            tracker.Stop();
            ct.ThrowIfCancellationRequested();

            SetState(job, DlState.Merging, "Merging audio and video");
            Merge(vp, ap, merged);
            ct.ThrowIfCancellationRequested();
            SetState(job, DlState.Merging, "Saving file");
            await SaveToLibrary(job, safe + ".mp4", "video/mp4", merged, ct);
            job.BytesDone = job.BytesTotal = done;
        }
        finally
        {
            progress?.Stop();
            TryDelete(vp); TryDelete(ap); TryDelete(merged);
        }
    }

    static async Task<long> RemoteLength(HttpClient http, string url, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            return resp.IsSuccessStatusCode ? resp.Content.Headers.ContentLength ?? 0 : 0;
        }
        catch (System.OperationCanceledException) { throw; }
        catch { return 0; }
    }

    static async Task CopyUrlToFile(HttpClient http, string url, string path, Action<long> onBytes, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        if ((resp.Content.Headers.ContentType?.MediaType ?? "").StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
            throw new IOException("The link returned a web page, not the video. Open the video in the browser and try again.");
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(path);
        var buffer = new byte[81920];
        int n;
        while ((n = await src.ReadAsync(buffer.AsMemory(), ct)) > 0)
        {
            await dst.WriteAsync(buffer.AsMemory(0, n), ct);
            onBytes(n);
        }
    }

    public static string BlobCacheDir
    {
        get { var d = Path.Combine(CacheRoot, "blob_downloads"); Directory.CreateDirectory(d); return d; }
    }

    static bool IsOwnCacheFile(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(BlobCacheDir) + Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.Ordinal);
        }
        catch { return false; }
    }

    async Task RunLocal(DlJob job, CancellationToken ct)
    {
        var source = job.LocalPath ?? throw new InvalidOperationException("Missing file");
        if (!File.Exists(source)) throw new IOException("The file is no longer available. Download it again from the website.");
        job.CanPause = false;
        var name = SafeFileName(job.FileName ?? job.Title);
        var mime = job.LocalMime is { Length: > 0 } m && m != "application/octet-stream" ? m : SurfPlayStorage.MimeFor(name);
        var size = new FileInfo(source).Length;
        job.BytesTotal = size;
        SetState(job, DlState.Merging, "Saving file");
        await SaveToLibrary(job, name, mime, source, ct);
        job.BytesDone = size;
        TryDelete(source);
    }

    internal static string CleanName(string name)
    {
        var sb = new System.Text.StringBuilder(name.Length);
        foreach (var c in name)
        {
            if (char.IsControl(c)) continue;
            sb.Append(c switch { '|' => '-', ':' => '-', '"' => '\'', '\\' or '/' or '*' or '?' or '<' or '>' => '_', _ => c });
        }
        var cleaned = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s{2,}", " ");
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"(\s*-\s*){2,}", " - ");
        return cleaned.Trim().Trim('.').Trim();
    }

    internal static string SafeFileName(string name)
    {
        name = CleanName(Path.GetFileName((name ?? "").Replace('\\', '/')));
        if (name.Length > 140) { var ext = Path.GetExtension(name); name = name[..Math.Max(1, 140 - ext.Length)] + ext; }
        return name.Length == 0 ? "download" : name;
    }

    static readonly string[] NotAFileExt = { ".php", ".asp", ".aspx", ".jsp", ".cgi", ".html", ".htm", ".shtml", ".do", ".action" };

    internal static string ExtFromMime(string mime) => (mime ?? "").Split(';')[0].Trim().ToLowerInvariant() switch
    {
        "video/mp4" => ".mp4", "video/x-matroska" => ".mkv", "video/webm" => ".webm", "video/quicktime" => ".mov", "video/x-msvideo" => ".avi",
        "video/3gpp" => ".3gp", "video/mp2t" => ".ts",
        "audio/mpeg" => ".mp3", "audio/mp4" or "audio/x-m4a" => ".m4a", "audio/aac" => ".aac", "audio/ogg" => ".ogg", "audio/flac" => ".flac", "audio/wav" or "audio/x-wav" => ".wav",
        "application/zip" or "application/x-zip-compressed" => ".zip", "application/vnd.rar" or "application/x-rar-compressed" => ".rar", "application/x-7z-compressed" => ".7z",
        "application/pdf" => ".pdf", "application/x-subrip" => ".srt", "text/vtt" => ".vtt",
        "image/jpeg" => ".jpg", "image/png" => ".png", "image/webp" => ".webp", "image/gif" => ".gif",
        _ => ""
    };

    static HttpClient CreateClient(string? referer, string headersJson, bool includeCookie = true, bool followRedirects = true)
    {
        var http = followRedirects ? new HttpClient { Timeout = TimeSpan.FromSeconds(60) }
            : new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Linux; Android 11) AppleWebKit/537.36 Chrome/120 Mobile Safari/537.36");
        if (Uri.TryCreate(referer, UriKind.Absolute, out var r)) http.DefaultRequestHeaders.Referrer = r;
        try
        {
            var headers = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(headersJson) ?? new();
            foreach (var pair in headers)
            {
                if (pair.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)) { http.DefaultRequestHeaders.Remove("User-Agent"); http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", pair.Value); }
                else if (pair.Key.Equals("Referer", StringComparison.OrdinalIgnoreCase)) { if (Uri.TryCreate(pair.Value, UriKind.Absolute, out var rr)) http.DefaultRequestHeaders.Referrer = rr; }
                else if (includeCookie && pair.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase)) http.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", pair.Value);
            }
        }
        catch {   }
        return http;
    }

    static string? CookieFromHeaders(string headersJson)
    {
        try
        {
            var headers = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(headersJson) ?? new();
            foreach (var pair in headers) if (pair.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase)) return pair.Value;
        }
        catch { }
        return null;
    }

    static string? BrowserCookie(Uri uri)
    {
        try { return Android.Webkit.CookieManager.Instance?.GetCookie(uri.ToString()); } catch { return null; }
    }

    static async Task<(HttpResponseMessage Resp, Uri Final)> SendFollow(HttpClient http, string url, long from, string? etag, string? lastModified, string? firstCookie, CancellationToken ct, long? to = null)
    {
        var current = new Uri(url);
        var downgraded = false;
        for (var hop = 0; hop < 8; hop++)
        {
            if (current.Scheme != Uri.UriSchemeHttp && current.Scheme != Uri.UriSchemeHttps) throw new IOException("This kind of link cannot be downloaded.");
            var request = new HttpRequestMessage(HttpMethod.Get, current);
            if (from > 0 || to.HasValue)
            {
                request.Headers.Range = new RangeHeaderValue(from, to);

                if (from > 0 && !string.IsNullOrEmpty(etag) && EntityTagHeaderValue.TryParse(etag, out var tag))
                    request.Headers.IfRange = new RangeConditionHeaderValue(tag);
                else if (from > 0 && DateTimeOffset.TryParse(lastModified, out var modified))
                    request.Headers.IfRange = new RangeConditionHeaderValue(modified);
            }
            if (!downgraded)
            {
                var cookie = hop == 0 ? firstCookie : null;
                if (string.IsNullOrWhiteSpace(cookie)) cookie = BrowserCookie(current);
                if (!string.IsNullOrWhiteSpace(cookie)) request.Headers.TryAddWithoutValidation("Cookie", cookie);
            }
            var resp = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            var code = (int)resp.StatusCode;
            if (code is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location is { } loc)
            {
                var next = loc.IsAbsoluteUri ? loc : new Uri(current, loc);
                resp.Dispose();
                if (current.Scheme == Uri.UriSchemeHttps && next.Scheme == Uri.UriSchemeHttp) downgraded = true;
                current = next;
                continue;
            }
            return (resp, current);
        }
        throw new IOException("The link redirects too many times.");
    }

    static string DecideFileName(DlJob job, HttpResponseMessage resp, string linkPath, string contentType)
    {
        static string Real(string? n)
        {
            if (string.IsNullOrWhiteSpace(n)) return "";
            string clean;
            try { clean = SafeFileName(Uri.UnescapeDataString(n.Trim().Trim('"'))); } catch { clean = SafeFileName(n.Trim().Trim('"')); }
            var e = Path.GetExtension(clean).ToLowerInvariant();
            return e.Length is > 1 and <= 6 && !NotAFileExt.Contains(e) ? clean : "";
        }
        var cd = resp.Content.Headers.ContentDisposition;
        var name = Real(cd?.FileNameStar);
        if (name.Length == 0) name = Real(cd?.FileName);
        if (name.Length == 0) name = Real(job.FileName);
        if (name.Length > 0) return name;

        var safe = SafeName(job.Title);
        var ext = Path.GetExtension(linkPath);
        if (string.IsNullOrEmpty(ext) || NotAFileExt.Contains(ext.ToLowerInvariant())) ext = ExtFromMime(contentType);
        if (string.IsNullOrEmpty(ext))
            ext = contentType.StartsWith("video/") ? ".mp4" : contentType.StartsWith("audio/") ? ".m4a" : contentType.StartsWith("image/") ? "." + contentType.Split('/')[1].Replace("jpeg", "jpg").Split('+')[0] : ".bin";
        return safe + ext;
    }

    async Task<bool> TryRunSegmented(HttpClient http, DlJob job, string url, string? firstCookie, CancellationToken ct)
    {
        const long MinimumBytes = 16L * 1024 * 1024;
        const long TargetSegmentBytes = 32L * 1024 * 1024;
        const int WorkerLimit = 3;
        var probe = await SendFollow(http, url, 0, null, null, firstCookie, ct, 0);
        using var probeResponse = probe.Resp;
        var range = probeResponse.Content.Headers.ContentRange;
        var total = range?.Length ?? 0;
        var supported = probeResponse.StatusCode == HttpStatusCode.PartialContent && range?.From == 0 && range?.To == 0 && total >= MinimumBytes;
        if (!supported) return false;

        var contentType = probeResponse.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        if (contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase)) return false;
        var fileName = DecideFileName(job, probeResponse, probe.Final.AbsolutePath, contentType);
        var mime = SurfPlayStorage.MimeFor(fileName);
        if (mime == "application/octet-stream") mime = contentType;
        var etag = probeResponse.Headers.ETag is { IsWeak: false } strong ? strong.ToString() : null;
        var segmentCount = (int)Math.Clamp((total + TargetSegmentBytes - 1) / TargetSegmentBytes, 2, WorkerLimit);
        var root = SegmentsRoot(job.WorkId);
        var partPath = PartPath(url);
        try
        {
            EnsureSpace(total * 2 + 24_000_000);
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);
            TryDelete(partPath);
            job.CanPause = false;
            job.BytesTotal = total;
            SetState(job, DlState.Downloading, $"Downloading · {segmentCount} connections", false);
            var progress = new DlProgress(job, () => Notify(false));
            long completed = 0;
            var tasks = new List<Task>(segmentCount);
            for (var i = 0; i < segmentCount; i++)
            {
                var index = i;
                var start = total * index / segmentCount;
                var end = total * (index + 1) / segmentCount - 1;
                var target = Path.Combine(root, index.ToString("D2") + ".part");
                tasks.Add(Task.Run(async () =>
                {
                    var segLen = end - start + 1;
                    for (var attempt = 0; ; attempt++)
                    {
                        try
                        {
                            var have = File.Exists(target) ? Math.Min(new FileInfo(target).Length, segLen) : 0L;
                            if (have >= segLen) return;
                            var from = start + have;
                            var response = await SendFollow(http, url, from, etag, null, firstCookie, ct, end);
                            using var responseMessage = response.Resp;
                            var cr = responseMessage.Content.Headers.ContentRange;
                            if (responseMessage.StatusCode != HttpStatusCode.PartialContent || cr?.From != from || cr?.To != end || cr?.Length != total)
                                throw new InvalidDataException("The server stopped honoring byte ranges. Retry this download to use the normal download mode.");
                            responseMessage.EnsureSuccessStatusCode();
                            await using var output = new FileStream(target, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, true);
                            await using var input = await responseMessage.Content.ReadAsStreamAsync(ct);
                            var buffer = new byte[BufferSize];
                            long written = have;
                            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            while (true)
                            {
                                stall.CancelAfter(StallTimeout);
                                var n = await input.ReadAsync(buffer.AsMemory(), stall.Token);
                                if (n <= 0) break;
                                await output.WriteAsync(buffer.AsMemory(0, n), ct);
                                written += n;
                                var all = Interlocked.Add(ref completed, n);
                                progress.Report(all, total);
                            }
                            await output.FlushAsync(ct);
                            if (written != segLen) throw new IOException("A download segment was incomplete. Retry the download.");
                            return;
                        }
                        catch (Exception ex) when (attempt < 3 && !ct.IsCancellationRequested &&
                                                   (ex is IOException || ex is HttpRequestException || ex is System.OperationCanceledException))
                        {
                            Android.Util.Log.Warn("SurfPlay.Download", $"Segment {index} resume {attempt + 1}: {ex.GetType().Name}");
                            await Task.Delay(1000 * (attempt + 1), ct);
                        }
                    }
                }, ct));
            }
            try
            {
                await Task.WhenAll(tasks);
            }
            catch (Exception ex) when (ex is not System.OperationCanceledException && ex is not DuplicateDownloadDeclinedException)
            {
                Android.Util.Log.Warn("SurfPlay.Download", "Segmented mode fallback: " + ex.GetType().Name);
                TryDelete(partPath);
                job.BytesDone = 0;
                job.BytesTotal = 0;
                job.Pct = 0;
                job.SpeedBps = 0;
                job.EtaSeconds = -1;
                job.CanPause = true;
                SetState(job, DlState.Queued, "Switching to standard download", false);
                return false;
            }
            finally { progress.Stop(); }

            SetState(job, DlState.Merging, "Joining download segments");
            await using (var output = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, true))
            {
                for (var i = 0; i < segmentCount; i++)
                {
                    var segment = Path.Combine(root, i.ToString("D2") + ".part");
                    await using var input = new FileStream(segment, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, true);
                    await input.CopyToAsync(output, BufferSize, ct);
                }
                await output.FlushAsync(ct);
            }
            if (new FileInfo(partPath).Length != total) throw new IOException("The combined download did not match the expected file size.");
            await SaveToLibrary(job, fileName, mime, partPath, ct);
            job.BytesDone = job.BytesTotal = total;
            TryDelete(partPath);
            return true;
        }
        finally
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        }
    }

    async Task RunUrl(DlJob job, CancellationToken ct)
    {
        var url = job.Url ?? throw new InvalidOperationException("Missing URL");
        if (!string.IsNullOrEmpty(job.AudioUrl)) { await RunMuxedUrls(job, ct); return; }
        using var http = CreateClient(job.Ref, job.Headers, includeCookie: false, followRedirects: false);
        var firstCookie = CookieFromHeaders(job.Headers);
        var safe = SafeName(job.Title);
        var path = new Uri(url).AbsolutePath.ToLowerInvariant();
        if (path.EndsWith(".m3u8", StringComparison.Ordinal)) { using var hlsClient = CreateClient(job.Ref, job.Headers); await RunHls(job, hlsClient, url, safe, ct); return; }

        var partPath = PartPath(url);
        var existing = File.Exists(partPath) ? new FileInfo(partPath).Length : 0L;
        if (existing > 0 && string.IsNullOrWhiteSpace(job.ETag) && string.IsNullOrWhiteSpace(job.LastModified))
        {
            TryDelete(partPath);
            existing = 0;
        }
        if (existing == 0 && await TryRunSegmented(http, job, url, firstCookie, ct)) return;
        HttpResponseMessage? resp = null;
        try
        {
            Uri final;
            (resp, final) = await SendFollow(http, url, existing, job.ETag, job.LastModified, firstCookie, ct);
            var partComplete = false;
            if (existing > 0 && resp.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                if (resp.Content.Headers.ContentRange?.Length == existing) partComplete = true;
                else
                {
                    resp.Dispose();
                    TryDelete(partPath);
                    existing = 0;
                    (resp, final) = await SendFollow(http, url, 0, null, null, firstCookie, ct);
                }
            }

            if (!partComplete)
            {
                resp.EnsureSuccessStatusCode();
                if (existing > 0 && resp.StatusCode == HttpStatusCode.OK) existing = 0;
                if (existing > 0 && resp.StatusCode == HttpStatusCode.PartialContent && resp.Content.Headers.ContentRange?.From != existing)
                {
                    TryDelete(partPath);
                    throw new IOException("The server returned an invalid resume range. Retry the download.");
                }
            }

            job.CanPause = partComplete || resp.StatusCode == HttpStatusCode.PartialContent ||
                resp.Headers.AcceptRanges.Any(x => x.Equals("bytes", StringComparison.OrdinalIgnoreCase));
            if (!partComplete)
            {
                job.ETag = resp.Headers.ETag is { IsWeak: false } strong ? strong.ToString() : null;
                job.LastModified = resp.Content.Headers.LastModified?.ToString("R");
            }

            var contentType = resp.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
            var fileName = DecideFileName(job, resp, final.AbsolutePath, contentType);
            var ext = Path.GetExtension(fileName);

            if (!partComplete && contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) &&
                !ext.Equals(".html", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".htm", StringComparison.OrdinalIgnoreCase))
                throw new IOException("The link returned a web page, not the file. Open the page in the browser and start the download again.");
            var known = SurfPlayStorage.MimeFor(fileName);
            var mime = known != "application/octet-stream" ? known : contentType;

            long total;
            if (partComplete) total = existing;
            else if (resp.StatusCode == HttpStatusCode.PartialContent)
                total = resp.Content.Headers.ContentRange?.Length ?? (resp.Content.Headers.ContentLength is > 0 ? resp.Content.Headers.ContentLength.Value + existing : 0);
            else total = resp.Content.Headers.ContentLength ?? 0;

            if (!partComplete)
            {
                if (total > 0) EnsureSpace(total - existing + total + 20_000_000);
                var append = existing > 0 && resp.StatusCode == HttpStatusCode.PartialContent;
                var start = append ? existing : 0;
                SetState(job, DlState.Downloading, "Downloading", false);
                var progress = new DlProgress(job, () => Notify(false), start);
                if (total > 0) job.BytesTotal = total;
                try
                {
                    await using var fs = new FileStream(partPath, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, true);
                    await using var input = await resp.Content.ReadAsStreamAsync(ct);
                    using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var buffer = new byte[BufferSize];
                    var done = start;
                    while (true)
                    {
                        stall.CancelAfter(StallTimeout);
                        var n = await input.ReadAsync(buffer.AsMemory(), stall.Token);
                        if (n <= 0) break;
                        await fs.WriteAsync(buffer.AsMemory(0, n), ct);
                        done += n;
                        progress.Report(done, total);
                    }
                    await fs.FlushAsync(ct);
                }
                finally { progress.Stop(); }
                if (total > 0 && new FileInfo(partPath).Length != total)
                    throw new IOException("The downloaded file size did not match the server's expected size. Retry to continue.");
            }

            if (job.ExtractAudio)
            {
                SetState(job, DlState.Merging, "Extracting audio");
                var m4a = partPath + ".m4a";
                ExtractAudioTrack(partPath, m4a);
                TryDelete(partPath);
                partPath = m4a;
                fileName = Path.ChangeExtension(fileName, ".m4a");
                mime = "audio/mp4";
            }
            var finalSize = new FileInfo(partPath).Length;
            SetState(job, DlState.Merging, "Saving file");
            await SaveToLibrary(job, fileName, mime, partPath, ct);
            job.BytesDone = job.BytesTotal = finalSize;
            TryDelete(partPath);
        }
        finally { resp?.Dispose(); }
    }

    sealed record HlsSegment(string Url, long? RangeLength = null, long? RangeOffset = null);
    sealed record HlsVariant(Uri Uri, int Height, long Bandwidth, bool SeparateAudio);

    async Task RunHls(DlJob job, HttpClient http, string url, string safe, CancellationToken ct)
    {
        job.CanPause = true;
        SetState(job, DlState.Running, "Reading playlist", false);
        var playlistUri = new Uri(url);
        var playlist = await http.GetStringAsync(playlistUri, ct);

        if (playlist.Contains("#EXT-X-STREAM-INF", StringComparison.Ordinal))
        {
            var variants = ParseHlsVariants(playlist, playlistUri);
            if (variants.Count == 0) throw new IOException("No video stream found in the HLS playlist");

            var preferred = QualityPolicy.Normalize(Preferences.Get("pq", 240));
            var chosen = variants.Where(x => x.Height > 0 && x.Height <= preferred)
                .OrderByDescending(x => x.Height).ThenByDescending(x => x.Bandwidth).FirstOrDefault();
            if (chosen == null && variants.All(x => x.Height <= 0))
                chosen = variants.OrderBy(x => x.Bandwidth).First();
            if (chosen == null) throw new IOException($"No HLS stream at {preferred}p or lower is available");
            if (chosen.SeparateAudio)
                throw new IOException("This stream keeps its audio in a separate playlist, which is not supported yet.");
            playlistUri = chosen.Uri;
            playlist = await http.GetStringAsync(playlistUri, ct);
        }

        if (System.Text.RegularExpressions.Regex.IsMatch(playlist, @"#EXT-X-KEY:[^\r\n]*METHOD=(?!NONE)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new IOException("Encrypted HLS streams are not supported");
        if (!playlist.Contains("#EXT-X-ENDLIST", StringComparison.Ordinal))
            throw new IOException("Live HLS downloads are not supported. Try a VOD video.");

        var segments = ParseHlsSegments(playlist, playlistUri, out var initSegment);
        if (segments.Count == 0) throw new IOException("No HLS video segments were found");

        var root = HlsRoot(job.WorkId);
        Directory.CreateDirectory(root);
        var fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(playlistUri + "\n" + playlist)));
        var fingerprintPath = Path.Combine(root, "playlist.sha256");
        var oldFingerprint = File.Exists(fingerprintPath) ? File.ReadAllText(fingerprintPath) : "";
        if (!string.Equals(oldFingerprint, fingerprint, StringComparison.Ordinal))
        {
            try { Directory.Delete(root, true); } catch { }
            Directory.CreateDirectory(root);
            File.WriteAllText(fingerprintPath, fingerprint);
        }

        var canonical = new int[segments.Count];
        var firstSeen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < segments.Count; i++)
        {
            var key = $"{segments[i].Url}|{segments[i].RangeOffset}|{segments[i].RangeLength}";
            if (!firstSeen.TryGetValue(key, out var first)) { first = i; firstSeen[key] = i; }
            canonical[i] = first;
        }
        string SegmentPath(int index) => Path.Combine(root, "segment_" + canonical[index].ToString("D6") + ".bin");
        var initPath = Path.Combine(root, "init.segment");

        var totalParts = segments.Count + (initSegment != null ? 1 : 0);
        var counted = new bool[segments.Count];
        var completed = 0;
        long bytes = 0;
        if (initSegment != null && File.Exists(initPath)) { completed++; bytes += new FileInfo(initPath).Length; }
        for (var i = 0; i < segments.Count; i++)
        {
            if (!File.Exists(SegmentPath(i))) continue;
            counted[i] = true;
            completed++;
            if (canonical[i] == i) bytes += new FileInfo(SegmentPath(i)).Length;
        }

        EnsureSpace(Math.Max(0, bytes) * 3 + 100_000_000);
        SetState(job, DlState.Downloading, "Downloading", false);
        var progress = new DlProgress(job, () => Notify(false), bytes, completed * 0.95 / totalParts);
        void OnBytes(long n) => progress.Report(Interlocked.Add(ref bytes, n), 0, completed * 0.95 / totalParts);

        var joined = Path.Combine(CacheRoot, job.WorkId + ".hls.ts");
        try
        {
            try
            {
                if (initSegment != null && !File.Exists(initPath))
                {
                    await DownloadHlsResource(http, initSegment, initPath, OnBytes, ct);
                    completed++;
                }
                for (var i = 0; i < segments.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var target = SegmentPath(i);
                    if (!File.Exists(target)) await DownloadHlsResource(http, segments[i], target, OnBytes, ct);
                    if (!counted[i]) { counted[i] = true; completed++; }
                    progress.Report(Interlocked.Read(ref bytes), 0, completed * 0.95 / totalParts);
                }
            }
            finally { progress.Stop(); }

            SetState(job, DlState.Merging, "Joining segments");
            await using (var output = new FileStream(joined, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, true))
            {
                if (initSegment != null)
                {
                    await using var init = File.OpenRead(initPath);
                    await init.CopyToAsync(output, BufferSize, ct);
                }
                for (var i = 0; i < segments.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    await using var part = File.OpenRead(SegmentPath(i));
                    await part.CopyToAsync(output, BufferSize, ct);
                }
                await output.FlushAsync(ct);
            }

            SetState(job, DlState.Merging, "Creating MP4");
            ct.ThrowIfCancellationRequested();
            var mp4 = Path.Combine(CacheRoot, job.WorkId + ".out.mp4");
            try
            {
                Remux(joined, mp4);
                SetState(job, DlState.Merging, "Saving file");
                await SaveToLibrary(job, safe + ".mp4", "video/mp4", mp4, ct);
            }
            finally { TryDelete(mp4); }
            job.BytesDone = job.BytesTotal = new FileInfo(joined).Length;
            try { Directory.Delete(root, true); } catch { }
        }
        finally { TryDelete(joined); }
    }

    static async Task DownloadHlsResource(HttpClient http, HlsSegment segment, string destination, Action<long> onBytes, CancellationToken ct)
    {
        var temp = destination + ".tmp";
        for (var attempt = 1; ; attempt++)
        {
            long attemptBytes = 0;
            try
            {
                await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, BufferSize, true))
                    await CopyHlsResource(http, segment, output, n => { attemptBytes += n; onBytes(n); }, ct);
                if (segment.RangeLength.HasValue && new FileInfo(temp).Length != segment.RangeLength.Value)
                    throw new IOException("An HLS segment was incomplete.");
                File.Move(temp, destination, true);
                return;
            }
            catch (System.OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) when (attempt < HlsSegmentAttempts)
            {
                onBytes(-attemptBytes);
                await Task.Delay(TimeSpan.FromSeconds(attempt), ct);
            }
            finally { TryDelete(temp); }
        }
    }

    static async Task CopyHlsResource(HttpClient http, HlsSegment segment, System.IO.Stream destination, Action<long> onBytes, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, segment.Url);
        if (segment.RangeLength.HasValue)
        {
            var start = segment.RangeOffset ?? 0;
            request.Headers.Range = new RangeHeaderValue(start, start + segment.RangeLength.Value - 1);
        }
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (segment.RangeLength.HasValue && response.StatusCode != HttpStatusCode.PartialContent)
            throw new IOException("The HLS server does not support byte-range requests");
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var buffer = new byte[BufferSize];
        while (true)
        {
            stall.CancelAfter(StallTimeout);
            var n = await source.ReadAsync(buffer.AsMemory(), stall.Token);
            if (n <= 0) break;
            await destination.WriteAsync(buffer.AsMemory(0, n), ct);
            onBytes(n);
        }
    }

    static List<HlsVariant> ParseHlsVariants(string playlist, Uri baseUri)
    {
        var lines = playlist.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).ToArray();
        var separateAudioGroups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            if (!line.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal)) continue;
            if (!line.Contains("TYPE=AUDIO", StringComparison.OrdinalIgnoreCase) || !line.Contains("URI=\"", StringComparison.Ordinal)) continue;
            var g = System.Text.RegularExpressions.Regex.Match(line, "GROUP-ID=\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (g.Success) separateAudioGroups.Add(g.Groups[1].Value);
        }

        var result = new List<HlsVariant>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (!lines[i].StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal)) continue;
            var uriLine = lines.Skip(i + 1).FirstOrDefault(x => x.Length > 0 && !x.StartsWith('#'));
            if (uriLine == null) continue;
            var resolution = System.Text.RegularExpressions.Regex.Match(lines[i], @"RESOLUTION=\d+x(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var bandwidth = System.Text.RegularExpressions.Regex.Match(lines[i], @"(?:AVERAGE-BANDWIDTH|BANDWIDTH)=(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var audio = System.Text.RegularExpressions.Regex.Match(lines[i], "AUDIO=\"([^\"]+)\"", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var height = resolution.Success ? int.Parse(resolution.Groups[1].Value) : 0;
            var bw = bandwidth.Success ? long.Parse(bandwidth.Groups[1].Value) : 0;
            var separate = audio.Success && separateAudioGroups.Contains(audio.Groups[1].Value);
            result.Add(new HlsVariant(new Uri(baseUri, uriLine), height, bw, separate));
        }
        return result;
    }

    static List<HlsSegment> ParseHlsSegments(string playlist, Uri baseUri, out HlsSegment? initSegment)
    {
        initSegment = null;
        var result = new List<HlsSegment>();
        long? nextRangeOffset = null;
        string? previousRangeUri = null;
        HlsSegment? pendingInit = null;
        long? pendingRangeLength = null;
        long? pendingRangeOffset = null;

        foreach (var raw in playlist.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.StartsWith("#EXT-X-MAP:", StringComparison.Ordinal))
            {
                var uriMatch = System.Text.RegularExpressions.Regex.Match(line, "URI=\\\"([^\\\"]+)\\\"");
                if (!uriMatch.Success) throw new IOException("HLS initialization segment URI was not found");
                long? length = null, offset = null;
                var range = System.Text.RegularExpressions.Regex.Match(line, "BYTERANGE=\\\"(\\d+)(?:@(\\d+))?\\\"");
                if (range.Success)
                {
                    length = long.Parse(range.Groups[1].Value);
                    offset = range.Groups[2].Success ? long.Parse(range.Groups[2].Value) : 0;
                }
                pendingInit = new HlsSegment(new Uri(baseUri, uriMatch.Groups[1].Value).ToString(), length, offset);
                continue;
            }
            if (line.StartsWith("#EXT-X-BYTERANGE:", StringComparison.Ordinal))
            {
                var m = System.Text.RegularExpressions.Regex.Match(line, @"#EXT-X-BYTERANGE:(\d+)(?:@(\d+))?");
                if (m.Success)
                {
                    pendingRangeLength = long.Parse(m.Groups[1].Value);
                    pendingRangeOffset = m.Groups[2].Success ? long.Parse(m.Groups[2].Value) : null;
                }
                continue;
            }
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var segmentUrl = new Uri(baseUri, line).ToString();
            if (pendingRangeLength.HasValue && !pendingRangeOffset.HasValue)
            {
                if (nextRangeOffset == null || !string.Equals(previousRangeUri, segmentUrl, StringComparison.Ordinal))
                    throw new IOException("Could not determine the HLS byte-range offset");
                pendingRangeOffset = nextRangeOffset;
            }
            result.Add(new HlsSegment(segmentUrl, pendingRangeLength, pendingRangeOffset));
            if (pendingRangeLength.HasValue && pendingRangeOffset.HasValue)
            {
                nextRangeOffset = pendingRangeOffset.Value + pendingRangeLength.Value;
                previousRangeUri = segmentUrl;
            }
            else
            {
                nextRangeOffset = null;
                previousRangeUri = null;
            }
            pendingRangeLength = null;
            pendingRangeOffset = null;
        }
        initSegment = pendingInit;
        return result;
    }

    static void Remux(string src, string outputPath)
    {
        var ex = new MediaExtractor();
        MediaMuxer? muxer = null;
        var started = false;
        try
        {
            ex.SetDataSource(src);
            muxer = new MediaMuxer(outputPath, MuxerOutputType.Mpeg4);
            var map = new Dictionary<int, int>();
            for (int i = 0; i < ex.TrackCount; i++)
            {
                var f = ex.GetTrackFormat(i) ?? throw new IOException("This HLS format cannot be converted to MP4");
                var mime = f.GetString(MediaFormat.KeyMime) ?? "";
                if (!mime.StartsWith("video/") && !mime.StartsWith("audio/")) continue;
                ex.SelectTrack(i);
                map[i] = muxer.AddTrack(f);
            }
            if (map.Count == 0) throw new IOException("This HLS format cannot be converted to MP4");
            muxer.Start();
            started = true;
            var buf = ByteBuffer.Allocate(2 << 20)!;
            var info = new MediaCodec.BufferInfo();
            while (true)
            {
                int size = ex.ReadSampleData(buf, 0);
                if (size < 0) break;
                if (map.TryGetValue(ex.SampleTrackIndex, out var ti))
                {
                    info.Set(0, size, ex.SampleTime, ((int)ex.SampleFlags & 1) != 0 ? MediaCodecBufferFlags.KeyFrame : 0);
                    muxer.WriteSampleData(ti, buf, info);
                }
                ex.Advance();
            }
            muxer.Stop();
            started = false;
        }
        finally
        {
            if (started) { try { muxer?.Stop(); } catch { } }
            try { muxer?.Release(); } catch { }
            ex.Release();
        }
    }

    static void ExtractAudioTrack(string inputPath, string outputPath)
    {
        var extractor = new MediaExtractor();
        MediaMuxer? muxer = null;
        var started = false;
        try
        {
            extractor.SetDataSource(inputPath);
            var track = -1;
            for (var i = 0; i < extractor.TrackCount; i++)
                if ((extractor.GetTrackFormat(i)?.GetString(MediaFormat.KeyMime) ?? "").StartsWith("audio/", StringComparison.OrdinalIgnoreCase)) { track = i; break; }
            if (track < 0) throw new IOException("This video has no sound track to save.");
            extractor.SelectTrack(track);
            muxer = new MediaMuxer(outputPath, MuxerOutputType.Mpeg4);
            var index = muxer.AddTrack(extractor.GetTrackFormat(track) ?? throw new IOException("The sound track could not be read."));
            muxer.Start();
            started = true;
            var buffer = ByteBuffer.Allocate(1 << 20)!;
            var info = new MediaCodec.BufferInfo();
            while (true)
            {
                var size = extractor.ReadSampleData(buffer, 0);
                if (size < 0) break;
                info.Set(0, size, extractor.SampleTime, MediaCodecBufferFlags.KeyFrame);
                muxer.WriteSampleData(index, buffer, info);
                extractor.Advance();
            }
            muxer.Stop();
            started = false;
        }
        finally
        {
            if (started) { try { muxer?.Stop(); } catch { } }
            try { muxer?.Release(); } catch { }
            try { extractor.Release(); } catch { }
        }
    }

    static void Merge(string videoPath, string audioPath, string outputPath)
    {
        var extractors = new List<MediaExtractor>();
        MediaMuxer? muxer = null;
        var started = false;
        try
        {
            foreach (var p in new[] { videoPath, audioPath })
            {
                var e = new MediaExtractor();
                extractors.Add(e);
                e.SetDataSource(p);
                e.SelectTrack(0);
            }
            muxer = new MediaMuxer(outputPath, MuxerOutputType.Mpeg4);
            var idx = extractors.Select(e => muxer.AddTrack(e.GetTrackFormat(0) ?? throw new IOException("A downloaded stream has no usable track"))).ToArray();
            muxer.Start();
            started = true;
            var buf = ByteBuffer.Allocate(2 << 20)!;
            var info = new MediaCodec.BufferInfo();
            var done = new bool[2];
            while (!done[0] || !done[1])
            {
                int i = done[0] ? 1 : done[1] ? 0 : (extractors[0].SampleTime <= extractors[1].SampleTime ? 0 : 1);
                int size = extractors[i].ReadSampleData(buf, 0);
                if (size < 0) { done[i] = true; continue; }
                info.Set(0, size, extractors[i].SampleTime, ((int)extractors[i].SampleFlags & 1) != 0 ? MediaCodecBufferFlags.KeyFrame : 0);
                muxer.WriteSampleData(idx[i], buf, info);
                extractors[i].Advance();
            }
            muxer.Stop();
            started = false;
        }
        finally
        {
            if (started) { try { muxer?.Stop(); } catch { } }
            try { muxer?.Release(); } catch { }
            foreach (var e in extractors) { try { e.Release(); } catch { } }
        }
    }
}
