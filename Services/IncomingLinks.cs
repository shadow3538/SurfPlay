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

    // URLs that arrived through Android Share (ACTION_SEND / SEND_MULTIPLE). These get the
    // compact download flow; plain VIEW intents keep opening in the browser.
    static readonly ConcurrentDictionary<string, byte> Shared = new();
    public static bool TakeShared(string url) => Shared.TryRemove(url, out _);

    public static void Push(string url, bool fromShare = false)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        lock (Gate)
        {
            var now = Environment.TickCount64;
            if (url == _lastUrl && now - _lastTick < 1500) return;
            _lastUrl = url;
            _lastTick = now;
        }
        if (fromShare) Shared[url] = 0;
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
