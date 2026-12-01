using System.Diagnostics;

namespace SurfPlay;

sealed class DlProgress
{
    const double MinIntervalSeconds = 0.5;
    const long SaveIntervalMs = 3000;

    readonly DlJob _job;
    readonly Action _publish;
    readonly object _gate = new();
    readonly long _startTs = Stopwatch.GetTimestamp();
    long _lastTs;
    long _lastBytes;
    double _lastFraction;
    double _emaBytes;
    double _emaFraction;
    long _lastSaveTick = Environment.TickCount64;

    public DlProgress(DlJob job, Action publish, long baselineBytes = 0, double baselineFraction = 0)
    {
        _job = job;
        _publish = publish;
        _lastTs = _startTs;
        _lastBytes = baselineBytes;
        _lastFraction = baselineFraction;
        job.BytesDone = baselineBytes;
    }

    public void Report(long done, long total, double? fraction = null)
    {
        _job.BytesDone = done;
        if (total > 0) _job.BytesTotal = total;

        var now = Stopwatch.GetTimestamp();
        if ((now - Interlocked.Read(ref _lastTs)) / (double)Stopwatch.Frequency < MinIntervalSeconds) return;
        if (!Monitor.TryEnter(_gate)) return;
        try
        {
            var dt = (now - _lastTs) / (double)Stopwatch.Frequency;
            if (dt < MinIntervalSeconds) return;

            var delta = Math.Max(0, done - _lastBytes);
            var instant = delta / dt;
            _emaBytes = _emaBytes <= 0 ? instant : 0.35 * instant + 0.65 * _emaBytes;

            var f = fraction ?? (total > 0 ? Math.Min(1.0, (double)done / total) : -1);
            if (f >= 0)
            {
                _job.Pct = (int)Math.Clamp(f * 100, 0, 99);
                var instantFraction = Math.Max(0, f - _lastFraction) / dt;
                _emaFraction = _emaFraction <= 0 ? instantFraction : 0.35 * instantFraction + 0.65 * _emaFraction;
                _lastFraction = f;
            }

            _job.SpeedBps = _emaBytes;
            if (total > 0 && _emaBytes > 1) _job.EtaSeconds = (long)Math.Ceiling(Math.Max(0, total - done) / _emaBytes);
            else if (f > 0.02 && _emaFraction > 1e-6) _job.EtaSeconds = (long)Math.Ceiling((1 - f) / _emaFraction);
            else _job.EtaSeconds = -1;

            _lastBytes = done;
            Interlocked.Exchange(ref _lastTs, now);
            _job.UpdatedAt = DateTimeOffset.UtcNow;

            var tick = Environment.TickCount64;
            if (tick - _lastSaveTick >= SaveIntervalMs)
            {
                _lastSaveTick = tick;
                DownloadRepository.Save();
            }
        }
        finally { Monitor.Exit(_gate); }
        DownloadRepository.NotifyChanged();
        _publish();
    }

    public void Stop()
    {
        _job.SpeedBps = 0;
        _job.EtaSeconds = -1;
    }
}
