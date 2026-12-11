using YoutubeExplode.Videos.Streams;

namespace SurfPlay;

public record Opt(int H, IVideoStreamInfo V, AudioOnlyStreamInfo? A, bool WebM = false);

public static class Pick
{
    static bool Ok(VideoOnlyStreamInfo s) =>
        s.Container == Container.Mp4 && s.VideoCodec.StartsWith("avc1");

    public static IEnumerable<AudioOnlyStreamInfo> Audios(StreamManifest m) =>
        m.GetAudioOnlyStreams().Where(s => s.Container == Container.Mp4).OrderByDescending(s => s.Bitrate.BitsPerSecond);

    public static IEnumerable<AudioOnlyStreamInfo> WebmAudios(StreamManifest m) =>
        m.GetAudioOnlyStreams().Where(s => s.Container == Container.WebM &&
            (s.AudioCodec.StartsWith("opus", StringComparison.OrdinalIgnoreCase) || s.AudioCodec.StartsWith("vorbis", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(s => s.Bitrate.BitsPerSecond);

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
        var wa = Pk(WebmAudios(m));
        void Add(IVideoStreamInfo v, AudioOnlyStreamInfo? au)
        {
            var h = v.VideoQuality.MaxHeight;
            if (h > 0 && (!dl || (v.Container == Container.Mp4 && v.VideoCodec.StartsWith("avc1"))) &&
                list.All(o => o.H != h))
                list.Add(new Opt(h, v, au));
        }

        if (a != null) foreach (var s in m.GetVideoOnlyStreams().Where(Ok).OrderByDescending(s => s.Bitrate.BitsPerSecond)) Add(s, a);
        if (wa != null)
            foreach (var s in m.GetVideoOnlyStreams().Where(x => x.Container == Container.WebM && x.VideoCodec.StartsWith("vp9", StringComparison.OrdinalIgnoreCase)).OrderByDescending(s => s.Bitrate.BitsPerSecond))
            {
                var h = s.VideoQuality.MaxHeight;
                if (h > 0 && list.All(o => o.H != h)) list.Add(new Opt(h, s, wa, true));
            }
        var muxed = m.GetMuxedStreams();
        if (dl) muxed = muxed.Where(s => s.Container == Container.Mp4 && s.VideoCodec.StartsWith("avc1"));
        foreach (var s in muxed.OrderByDescending(s => s.Bitrate.BitsPerSecond)) Add(s, null);
        if (!dl && any != null) foreach (var s in m.GetVideoOnlyStreams().OrderByDescending(s => s.Bitrate.BitsPerSecond)) Add(s, any);
        return list.OrderByDescending(o => o.H).ToList();
    }


    public static List<Opt> DownloadOptions(StreamManifest m)
    {
        var result = new List<Opt>();
        var mp4Audio = m.GetAudioOnlyStreams()
            .Where(a => a.Container == Container.Mp4)
            .OrderByDescending(a => a.Bitrate.BitsPerSecond).FirstOrDefault();
        var webmAudio = WebmAudios(m).FirstOrDefault();

        foreach (var v in m.GetVideoOnlyStreams())
        {
            var isMp4 = v.Container == Container.Mp4 && v.VideoCodec.StartsWith("avc1", StringComparison.OrdinalIgnoreCase);
            var isWebm = v.Container == Container.WebM && v.VideoCodec.StartsWith("vp9", StringComparison.OrdinalIgnoreCase);
            if (!isMp4 && !isWebm) continue;
            var audio = isMp4 ? mp4Audio : webmAudio;
            if (audio == null) continue;
            var height = v.VideoQuality.MaxHeight;
            if (height <= 0) continue;
            result.Add(new Opt(height, v, audio, isWebm));
        }

        foreach (var v in m.GetMuxedStreams())
        {
            var isMp4 = v.Container == Container.Mp4 && v.VideoCodec.StartsWith("avc1", StringComparison.OrdinalIgnoreCase);
            var isWebm = v.Container == Container.WebM && v.VideoCodec.StartsWith("vp9", StringComparison.OrdinalIgnoreCase);
            if (!isMp4 && !isWebm) continue;
            var height = v.VideoQuality.MaxHeight;
            if (height <= 0) continue;
            result.Add(new Opt(height, v, null, isWebm));
        }

        return result
            .GroupBy(o => (o.H, o.WebM))
            .Select(g => g.OrderByDescending(o => o.V.Bitrate.BitsPerSecond).First())
            .OrderByDescending(o => o.H)
            .ThenBy(o => o.WebM ? 1 : 0)
            .ThenByDescending(o => o.V.Bitrate.BitsPerSecond)
            .ToList();
    }

    public static Opt GetDownload(StreamManifest m, int height, string format)
    {
        var options = DownloadOptions(m);
        var matching = options.Where(o => string.Equals(format, "webm", StringComparison.OrdinalIgnoreCase) ? o.WebM :
            string.Equals(format, "mp4", StringComparison.OrdinalIgnoreCase) ? !o.WebM : true);
        var selected = matching.Where(o => o.H <= height).OrderByDescending(o => o.H)
            .ThenByDescending(o => o.V.Bitrate.BitsPerSecond).FirstOrDefault();
        return selected ?? matching.OrderBy(o => o.H).ThenByDescending(o => o.V.Bitrate.BitsPerSecond).FirstOrDefault()
            ?? Get(m, height, true);
    }

    public static List<int> Heights(StreamManifest m, bool dl = false) => Opts(m, dl).Select(o => o.H).ToList();

    public static Opt Get(StreamManifest m, int h, bool dl = false) =>
        Opts(m, dl).Where(o => o.H <= h).OrderByDescending(o => o.H).FirstOrDefault() ?? Opts(m, dl).OrderBy(o => o.H).First();
}
