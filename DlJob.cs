using System.Text.Json.Serialization;

namespace SurfPlay;

public class DlJob
{
    public static readonly List<DlJob> All = new();
    public string WorkId { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";

    public string Status { get; set; } = DlState.Queued;

    public string State { get; set; } = "";
    public int Pct { get; set; }
    public string? Id { get; set; }
    public string? Url { get; set; }
    public string? Ref { get; set; }

    public string? AudioUrl { get; set; }

    public bool ExtractAudio { get; set; }
    public int H { get; set; }
    public string Format { get; set; } = "auto";
    public long Ab { get; set; }
    public bool Wifi { get; set; }
    public bool AllowDuplicate { get; set; }
    public string Headers { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public long BytesDone { get; set; }

    public long BytesTotal { get; set; }
    public double SpeedBps { get; set; }

    public long EtaSeconds { get; set; } = -1;

    public bool CanPause { get; set; }
    public string? ETag { get; set; }

    public string? LastModified { get; set; }

    public string? FileName { get; set; }

    public string? LocalPath { get; set; }
    public string? LocalMime { get; set; }

    public string? OutputPath { get; set; }
    public string? Sha256 { get; set; }

    [JsonIgnore] public bool IsPrivate { get; set; }
    [JsonIgnore] public string PrivateSessionId { get; set; } = "";
    [JsonIgnore] public bool IsActive => DlState.IsActive(State);

    [JsonIgnore]
    public string DetailLine
    {
        get
        {
            switch (State)
            {
                case DlState.Completed:
                    return BytesDone > 0 ? "Completed · " + DlState.Bytes(BytesDone) : "Completed";
                case DlState.Failed:
                    return Status;
                case DlState.Cancelled:
                    return "Cancelled";
                case DlState.Queued:
                    return "Waiting in queue";
                case DlState.Merging:
                    return Status;
            }
            var parts = new List<string>();
            parts.Add(State == DlState.Paused ? "Paused" : State == DlState.Running ? "Starting" : "Downloading");
            if (BytesTotal > 0) parts.Add($"{Pct}% · {DlState.Bytes(BytesDone)} / {DlState.Bytes(BytesTotal)}");
            else if (BytesDone > 0) parts.Add(DlState.Bytes(BytesDone) + (Pct > 0 ? $" · {Pct}%" : " downloaded"));
            else if (Pct > 0) parts.Add(Pct + "% downloaded");
            return string.Join(" — ", parts);
        }
    }

    [JsonIgnore]
    public string SpeedLine
    {
        get
        {
            if (State != DlState.Downloading) return "";
            var speed = DlState.Speed(SpeedBps);
            var eta = DlState.Eta(EtaSeconds);
            if (speed.Length == 0 && eta.Length == 0) return "";
            if (eta.Length == 0) return "Speed: " + speed;
            if (speed.Length == 0) return "Remaining: " + eta;
            return $"Speed: {speed} · Remaining: {eta}";
        }
    }
}
