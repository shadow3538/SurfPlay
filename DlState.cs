namespace SurfPlay;

public static class DlState
{
    public const string Queued = "Queued";
    public const string Running = "Running";
    public const string Downloading = "Downloading";
    public const string Merging = "Merging";
    public const string Paused = "Paused";
    public const string Completed = "Completed";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";

    public static bool IsActive(string? state) =>
        state is Queued or Running or Downloading or Merging;

    public static bool IsFinished(string? state) => state is Completed or Failed or Cancelled;

    public static string Infer(string? status)
    {
        var s = status ?? "";
        if (s.StartsWith("Completed", StringComparison.OrdinalIgnoreCase)) return Completed;
        if (s.StartsWith("Cancel", StringComparison.OrdinalIgnoreCase)) return Cancelled;
        if (s.StartsWith("Paused", StringComparison.OrdinalIgnoreCase)) return Paused;
        if (s.Equals("Queued", StringComparison.OrdinalIgnoreCase)) return Queued;
        if (s.Equals("Running", StringComparison.OrdinalIgnoreCase)) return Running;
        if (s.StartsWith("Downloading", StringComparison.OrdinalIgnoreCase)) return Downloading;
        if (s.StartsWith("Merging", StringComparison.OrdinalIgnoreCase) ||
            s.StartsWith("Creating MP4", StringComparison.OrdinalIgnoreCase)) return Merging;
        return Failed;
    }

    public static string Bytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return bytes + " B";
        double v = bytes / 1024.0;
        if (v < 1024) return v.ToString("0") + " KB";
        v /= 1024;
        if (v < 1024) return v.ToString(v < 10 ? "0.0" : "0") + " MB";
        v /= 1024;
        return v.ToString("0.00") + " GB";
    }

    public static string Speed(double bytesPerSecond) =>
        bytesPerSecond < 1 ? "" : Bytes((long)bytesPerSecond) + "/s";

    public static string Eta(long seconds)
    {
        if (seconds < 0) return "";
        if (seconds < 60) return seconds + "s";
        var t = TimeSpan.FromSeconds(seconds);
        if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes:00}m";
        return $"{t.Minutes}m {t.Seconds:00}s";
    }
}
