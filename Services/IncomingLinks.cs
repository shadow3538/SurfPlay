using System.Collections.Concurrent;

namespace SurfPlay;

public static class IncomingLinks
{
    static readonly ConcurrentQueue<string> Queue = new();
    static readonly object Gate = new();
    static string _lastUrl = "";
    static long _lastTick;

    public static event Action? Received;
    public static bool HasPending => !Queue.IsEmpty;

    public static void Push(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (url == _lastUrl && now - _lastTick < 1500) return;
            _lastUrl = url;
            _lastTick = now;
        }
        Queue.Enqueue(url);
        Received?.Invoke();
    }

    public static bool TryTake(out string url)
    {
        var ok = Queue.TryDequeue(out var u);
        url = u ?? "";
        return ok;
    }
}
