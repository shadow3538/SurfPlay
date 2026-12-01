using YoutubeExplode.Videos.Streams;

namespace SurfPlay;

public record Opt(int H, IVideoStreamInfo V, AudioOnlyStreamInfo? A);

public static class Pick
{
    static bool Ok(VideoOnlyStreamInfo s) =>
        s.Container == Container.Mp4 && s.VideoCodec.StartsWith("avc1");

    public static IEnumerable<AudioOnlyStreamInfo> Audios(StreamManifest m) =>
        m.GetAudioOnlyStreams().Where(s => s.Container == Container.Mp4).OrderByDescending(s => s.Bitrate.BitsPerSecond);

    public static AudioOnlyStreamInfo Audio(StreamManifest m, long bps = 0) =>
        bps > 0 ? Audios(m).OrderBy(s => Math.Abs(s.Bitrate.BitsPerSecond - bps)).First() : Audios(m).First();

    static List<Opt> Opts(StreamManifest m, bool dl)
    {
        var list = new List<Opt>();

        var low = !dl && QualityPolicy.PreferredHeight() <= 360;
        AudioOnlyStreamInfo? Pk(IEnumerable<AudioOnlyStreamInfo> src)
        {
            var l = src.ToList();
            if (l.Count == 0) return null;
            if (!low) return l.OrderByDescending(s => s.Bitrate.BitsPerSecond).First();
            var pool = l.Where(s => s.Bitrate.BitsPerSecond >= 40_000).ToList();
            if (pool.Count == 0) pool = l;
            return pool.OrderBy(s => s.Bitrate.BitsPerSecond).First();
        }
        var a = Pk(m.GetAudioOnlyStreams().Where(s => s.Container == Container.Mp4));
        var any = Pk(m.GetAudioOnlyStreams());
        var wa = Pk(m.GetAudioOnlyStreams().Where(s => s.Container == Container.WebM)) ?? any;
        void Add(IVideoStreamInfo v, AudioOnlyStreamInfo? au)
        {
            var h = v.VideoQuality.MaxHeight;
            if (h > 0 && h <= 1080 && list.All(o => o.H != h)) list.Add(new Opt(h, v, au));
        }

        if (!dl && wa != null)
            foreach (var s in m.GetVideoOnlyStreams().Where(x => x.Container == Container.WebM && x.VideoCodec.StartsWith("vp9")).OrderByDescending(s => s.Bitrate.BitsPerSecond)) Add(s, wa);
        if (a != null) foreach (var s in m.GetVideoOnlyStreams().Where(Ok).OrderByDescending(s => s.Bitrate.BitsPerSecond)) Add(s, a);
        foreach (var s in m.GetMuxedStreams().OrderByDescending(s => s.Bitrate.BitsPerSecond)) Add(s, null);
        if (!dl && any != null) foreach (var s in m.GetVideoOnlyStreams().OrderByDescending(s => s.Bitrate.BitsPerSecond)) Add(s, any);
        return list.OrderByDescending(o => o.H).ToList();
    }

    public static List<int> Heights(StreamManifest m, bool dl = false) => Opts(m, dl).Select(o => o.H).ToList();

    public static Opt Get(StreamManifest m, int h, bool dl = false) =>
        Opts(m, dl).Where(o => o.H <= h).OrderByDescending(o => o.H).FirstOrDefault() ?? Opts(m, dl).OrderBy(o => o.H).First();
}
