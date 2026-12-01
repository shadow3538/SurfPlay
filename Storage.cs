using Android.Content;
using Android.OS;
using Android.Provider;

namespace SurfPlay;

public static class SurfPlayStorage
{
    static readonly object NameGate = new();
    static readonly object LayoutGate = new();
    static bool _layoutReady;
    static string StorageBase =>
        Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0";
    public static string Root => Path.Combine(StorageBase, "SurfPlay");
    public static string VideoDir => Path.Combine(Root, "video");
    public static string AudioDir => Path.Combine(Root, "audio");
    public static string OtherDir => Path.Combine(Root, "other");

    static IEnumerable<string> LegacyRoots
    {
        get
        {
            yield return Path.Combine(StorageBase, "mytube");
            yield return Path.Combine(StorageBase, "MyTube");
        }
    }

    public static void EnsureLayout()
    {
        if (UsesMediaStoreFallback || !HasAccess || _layoutReady) return;
        lock (LayoutGate)
        {
            if (_layoutReady) return;
            try
            {
                Directory.CreateDirectory(VideoDir);
                Directory.CreateDirectory(AudioDir);
                Directory.CreateDirectory(OtherDir);
                foreach (var legacy in LegacyRoots)
                {
                    foreach (var (oldName, destination) in new[] { ("video", VideoDir), ("Video", VideoDir), ("audio", AudioDir), ("Audio", AudioDir), ("other", OtherDir), ("Other", OtherDir) })
                        MigrateLegacyFolder(Path.Combine(legacy, oldName), destination);
                    try
                    {
                        if (Directory.Exists(legacy) && !Directory.EnumerateFileSystemEntries(legacy).Any())
                            Directory.Delete(legacy, false);
                    }
                    catch { }
                }
                _layoutReady = !LegacyFilesRemain();
            }
            catch {   }
        }
    }

    static bool LegacyFilesRemain()
    {
        try
        {
            return LegacyRoots.Any(r => Directory.Exists(r) &&
                Directory.EnumerateFiles(r, "*", SearchOption.AllDirectories).Any());
        }
        catch { return true; }
    }

    static void MigrateLegacyFolder(string sourceDir, string destinationDir)
    {
        if (!Directory.Exists(sourceDir)) return;
        foreach (var source in Directory.EnumerateFiles(sourceDir))
        {
            try
            {
                var destination = UniquePath(destinationDir, Path.GetFileName(source));
                File.Move(source, destination);
            }
            catch {   }
        }
        try
        {
            if (!Directory.EnumerateFileSystemEntries(sourceDir).Any())
                Directory.Delete(sourceDir, false);
        }
        catch { }
    }

    public static bool UsesMediaStoreFallback => true;

    public static bool HasAccess => true;

    public const string PrivateKey = "private_downloads";

    public static bool PrivateDownloads => Preferences.Get(PrivateKey, false);

    public static string PrivateDir
    {
        get
        {
            var baseDir = Platform.AppContext.GetExternalFilesDir(null)?.AbsolutePath ?? FileSystem.AppDataDirectory;
            return Path.Combine(baseDir, "downloads");
        }
    }

    public static bool IsAudioName(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".m4a" or ".mp3" or ".aac" or ".ogg" or ".opus" or ".wav" or ".flac";

    public static bool IsVideoName(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".mp4" or ".mkv" or ".webm" or ".mov" or ".m4v" or ".3gp" or ".ts";

    public static string DirFor(string name, string mime) =>
        IsAudioName(name) || mime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) ? AudioDir :
        IsVideoName(name) || mime.StartsWith("video/", StringComparison.OrdinalIgnoreCase) ? VideoDir : OtherDir;

    public static string MimeFor(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".mp4" or ".m4v" => "video/mp4",
        ".webm" => "video/webm",
        ".mkv" => "video/x-matroska",
        ".mov" => "video/quicktime",
        ".3gp" => "video/3gpp",
        ".ts" => "video/mp2t",
        ".m4a" => "audio/mp4",
        ".mp3" => "audio/mpeg",
        ".aac" => "audio/aac",
        ".ogg" or ".opus" => "audio/ogg",
        ".wav" => "audio/wav",
        ".flac" => "audio/flac",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".pdf" => "application/pdf",
        _ => "application/octet-stream"
    };

    static string FindUniquePath(string dir, string fileName)
    {
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        if (!File.Exists(path)) return path;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        for (var i = 1; i < 1000; i++)
        {
            path = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(path)) return path;
        }
        return Path.Combine(dir, $"{stem} ({Guid.NewGuid():N}){ext}");
    }

    public static string UniquePath(string dir, string fileName)
    {
        lock (NameGate) return FindUniquePath(dir, fileName);
    }

    public static string MoveToUniquePath(string source, string dir, string fileName)
    {
        lock (NameGate)
        {
            var finalPath = FindUniquePath(dir, fileName);
            File.Move(source, finalPath);
            return finalPath;
        }
    }

    public static void Scan(string path, string mime)
    {
        try { Android.Media.MediaScannerConnection.ScanFile(Platform.AppContext, new[] { path }, new[] { mime }, null); }
        catch {   }
    }

    public static async Task<bool> EnsureAccessAsync()
    {
        if (HasAccess) return true;
        var host = App.Host;
        var open = host != null && await PremiumDialog.ConfirmAsync(host, "Allow storage access",
            "SurfPlay saves downloads in the SurfPlay folder (SurfPlay/video and SurfPlay/audio) at the phone's internal storage root. Android needs “All files access” for that. Turn it on for SurfPlay, then start the download again.",
            "Open settings", "Not now");
        if (!open) return false;
        var ctx = Platform.AppContext;
        try
        {
            var intent = new Intent(Settings.ActionManageAppAllFilesAccessPermission, Android.Net.Uri.Parse("package:" + ctx.PackageName));
            intent.AddFlags(ActivityFlags.NewTask);
            ctx.StartActivity(intent);
        }
        catch
        {
            try
            {
                var intent = new Intent(Settings.ActionManageAllFilesAccessPermission);
                intent.AddFlags(ActivityFlags.NewTask);
                ctx.StartActivity(intent);
            }
            catch { }
        }
        return false;
    }
}

public static class LibraryFiles
{
    public static List<FileItem> List()
    {
        var result = new List<FileItem>();
        try
        {
            SurfPlayStorage.EnsureLayout();
            ListPrivate(result);
            if (SurfPlayStorage.UsesMediaStoreFallback) ListMediaStore(result);
            else
                foreach (var dir in new[] { SurfPlayStorage.VideoDir, SurfPlayStorage.AudioDir, SurfPlayStorage.OtherDir })
                {
                    if (!Directory.Exists(dir)) continue;
                    foreach (var info in new DirectoryInfo(dir).EnumerateFiles().Where(f => !f.Name.StartsWith('.')))
                        result.Add(new FileItem(info.Name, Android.Net.Uri.FromFile(new Java.IO.File(info.FullName))?.ToString() ?? "", SurfPlayStorage.MimeFor(info.Name), info.Length, info.FullName)
                            { Added = info.LastWriteTimeUtc });
                }
        }
        catch {   }
        return result.OrderByDescending(f => f.Added).ToList();
    }

    static void ListPrivate(List<FileItem> result)
    {
        try
        {
            var dir = SurfPlayStorage.PrivateDir;
            if (!Directory.Exists(dir)) return;
            foreach (var info in new DirectoryInfo(dir).EnumerateFiles().Where(f => !f.Name.StartsWith('.')))
                result.Add(new FileItem(info.Name, Android.Net.Uri.FromFile(new Java.IO.File(info.FullName))?.ToString() ?? "", SurfPlayStorage.MimeFor(info.Name), info.Length, info.FullName)
                    { Added = info.LastWriteTimeUtc });
        }
        catch { }
    }

    static void ListMediaStore(List<FileItem> result)
    {
        var resolver = Platform.AppContext.ContentResolver;
        if (resolver == null) return;
        var sources = new (Android.Net.Uri? Uri, string Folder, string LegacyFolder)[]
        {
            (MediaStore.Video.Media.ExternalContentUri, "Movies/SurfPlay%", "Movies/mytube%"),
            (MediaStore.Audio.Media.ExternalContentUri, "Music/SurfPlay%", "Music/mytube%"),
            (MediaStore.Files.GetContentUri("external"), "Documents/SurfPlay%", "Documents/mytube%")
        };
        foreach (var (uri, folder, legacyFolder) in sources)
        {
            if (uri == null) continue;
            using var c = resolver.Query(uri, new[] { "_id", "_display_name", "mime_type", "_size", "date_added" },
                "relative_path LIKE ? OR relative_path LIKE ?", new[] { folder, legacyFolder }, "date_added DESC");
            while (c != null && c.MoveToNext())
                result.Add(new FileItem(c.GetString(1) ?? "?", ContentUris.WithAppendedId(uri, c.GetLong(0)).ToString() ?? "", c.GetString(2) ?? "", c.GetLong(3))
                    { Added = DateTimeOffset.FromUnixTimeSeconds(c.GetLong(4)).UtcDateTime });
        }
    }

    public static Android.Net.Uri? ShareableUri(FileItem f)
    {
        if (f.Path.Length == 0) return Android.Net.Uri.Parse(f.Uri);
        try
        {
            var resolver = Platform.AppContext.ContentResolver;
            var files = MediaStore.Files.GetContentUri("external");
            if (resolver != null && files != null)
            {
                using var c = resolver.Query(files, new[] { "_id" }, "_data = ?", new[] { f.Path }, null);
                if (c != null && c.MoveToFirst()) return ContentUris.WithAppendedId(files, c.GetLong(0));
            }
        }
        catch { }
        try
        {
            if (f.Path.Length > 0 && File.Exists(f.Path))
                return AndroidX.Core.Content.FileProvider.GetUriForFile(Platform.AppContext,
                    Platform.AppContext.PackageName + ".fileprovider", new Java.IO.File(f.Path));
        }
        catch { }
        return null;
    }

    public static void Delete(FileItem f)
    {
        if (f.Path.Length > 0)
        {
            var shareable = ShareableUri(f);
            try { File.Delete(f.Path); } catch { }
            if (shareable != null) try { Platform.AppContext.ContentResolver?.Delete(shareable, null, null); } catch { }
            return;
        }
        try { Platform.AppContext.ContentResolver?.Delete(Android.Net.Uri.Parse(f.Uri)!, null, null); } catch { }
    }
}
