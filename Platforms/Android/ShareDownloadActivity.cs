using System.Text.RegularExpressions;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using YoutubeExplode.Videos;
// MAUI's implicit usings also import types with these names; make the Android ones win in this file.
using Color = Android.Graphics.Color;
using Button = Android.Widget.Button;
using View = Android.Views.View;
using ProgressBar = Android.Widget.ProgressBar;

namespace SurfPlay;

// Share target. A link shared from another app (Chrome, Brave...) opens this small translucent
// card ON TOP of that app: the user picks a quality and the download starts in SurfPlay's
// download service. SurfPlay itself is not brought to the front. Links that have nothing
// downloadable are handed to the normal SurfPlay browser instead.
[Activity(Label = "SurfPlay Download", Theme = "@android:style/Theme.Translucent.NoTitleBar", Exported = true,
    ExcludeFromRecents = true, TaskAffinity = "", ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
[IntentFilter(new[] { Intent.ActionSend }, Categories = new[] { Intent.CategoryDefault }, DataMimeType = "text/plain")]
[IntentFilter(new[] { Intent.ActionSendMultiple }, Categories = new[] { Intent.CategoryDefault }, DataMimeType = "text/plain")]
public class ShareDownloadActivity : Activity
{
    sealed record Choice(int Height, string Label, string Size, Action Go);

    const string BrowserUa = "Mozilla/5.0 (Linux; Android 13; Mobile) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Mobile Safari/537.36";

    string _url = "";
    string _title = "";
    bool _dark;
    int _bg, _fg, _muted, _row, _accent;
    TextView _titleView = null!, _statusView = null!;
    ProgressBar _spinner = null!;
    LinearLayout _options = null!, _card = null!;
    Button _cancel = null!;

    int Dp(float v) => (int)(v * Resources!.DisplayMetrics!.Density + .5f);

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var url = IntentLinkReader.Read(Intent).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(url)) { Finish(); return; }
        _url = url;
        _dark = Microsoft.Maui.Storage.Preferences.Get("theme", 0) switch
        {
            1 => false,
            2 => true,
            _ => (Resources?.Configuration?.UiMode & Android.Content.Res.UiMode.NightMask) == Android.Content.Res.UiMode.NightYes
        };
        _bg = Color.ParseColor(_dark ? "#14182A" : "#FFFFFF");
        _fg = Color.ParseColor(_dark ? "#F4F7FF" : "#17243A");
        _muted = Color.ParseColor(_dark ? "#9FB0C7" : "#6B778C");
        _row = Color.ParseColor(_dark ? "#1F2540" : "#F1F4FA");
        _accent = Color.ParseColor("#3B82F6");
        BuildUi();
        _ = DetectAsync();
    }

    void BuildUi()
    {
        var root = new FrameLayout(this);
        root.SetBackgroundColor(Color.ParseColor("#66000000"));
        root.Click += (_, _) => Finish();

        var width = Math.Min((int)(Resources!.DisplayMetrics!.WidthPixels - Dp(36)), Dp(380));
        _card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _card.SetPadding(Dp(16), Dp(16), Dp(16), Dp(12));
        var shape = new GradientDrawable();
        shape.SetColor(_bg);
        shape.SetCornerRadius(Dp(20));
        _card.Background = shape;
        _card.Clickable = true;   // taps on the card must not close it

        _titleView = new TextView(this) { Text = "Checking link…" };
        _titleView.SetTextColor(new Color(_fg));
        _titleView.SetTextSize(Android.Util.ComplexUnitType.Sp, 15);
        _titleView.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
        _titleView.SetMaxLines(2);
        _titleView.Ellipsize = Android.Text.TextUtils.TruncateAt.End;
        _card.AddView(_titleView);

        var urlView = new TextView(this) { Text = Compact(_url) };
        urlView.SetTextColor(new Color(_muted));
        urlView.SetTextSize(Android.Util.ComplexUnitType.Sp, 11);
        urlView.SetSingleLine(true);
        urlView.Ellipsize = Android.Text.TextUtils.TruncateAt.Middle;
        _card.AddView(urlView);

        var statusRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        statusRow.SetGravity(GravityFlags.CenterVertical);
        statusRow.SetPadding(0, Dp(12), 0, Dp(6));
        _spinner = new ProgressBar(this) { Indeterminate = true };
        statusRow.AddView(_spinner, new LinearLayout.LayoutParams(Dp(22), Dp(22)));
        _statusView = new TextView(this) { Text = "Finding available qualities…" };
        _statusView.SetTextColor(new Color(_muted));
        _statusView.SetTextSize(Android.Util.ComplexUnitType.Sp, 13);
        _statusView.SetPadding(Dp(10), 0, 0, 0);
        statusRow.AddView(_statusView);
        _card.AddView(statusRow);

        _options = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _card.AddView(_options);

        _cancel = new Button(this) { Text = "Cancel" };
        _cancel.SetAllCaps(false);
        _cancel.SetTextColor(new Color(_muted));
        _cancel.SetBackgroundColor(Color.Transparent);
        _cancel.Click += (_, _) => Finish();
        _card.AddView(_cancel, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(44)) { TopMargin = Dp(4) });

        var lp = new FrameLayout.LayoutParams(width, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal) { TopMargin = Dp(56) };
        root.AddView(_card, lp);
        SetContentView(root);
    }

    static string Compact(string url)
    {
        try { var u = new Uri(url); return u.Host + (u.AbsolutePath.Length > 1 ? u.AbsolutePath : ""); } catch { return url; }
    }

    // ---------- detection ----------

    async Task DetectAsync()
    {
        try
        {
            var vid = VideoId.TryParse(_url);
            var playlist = _url.Contains("list=PL", StringComparison.OrdinalIgnoreCase) || _url.Contains("/playlist", StringComparison.OrdinalIgnoreCase);
            List<Choice> choices;
            if (vid != null && !playlist) choices = await YouTubeChoices(vid.Value.Value);
            else if (BrowserPage.LooksLikeDirectMedia(_url)) choices = await DirectChoices(new[] { _url }, _url);
            else if (SiteExtractors.Matches(_url) && await SiteExtractors.ExtractAsync(_url) is { } site)
            {
                _title = site.Title;
                RunOnUiThread(() => _titleView.Text = _title);
                choices = site.Options.Select(o =>
                {
                    var q = QualityOf(o.Item.Kind);
                    return new Choice(q, o.Item.Kind, o.Info.Size, () => StartDirect(o.Item, q));
                }).ToList();
            }
            else choices = await PageChoices();

            if (choices.Count == 0) { OpenInApp(); return; }
            ShowChoices(choices);
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("SurfPlay.Share", "Detect: " + ex.GetType().Name + " " + ex.Message);
            if (VideoId.TryParse(_url) != null) ShowMessage("Could not read this video. Check the link or try again.");
            else OpenInApp();
        }
    }

    async Task<List<Choice>> YouTubeChoices(string id)
    {
        var video = await Yt.C.Videos.GetAsync(id);
        _title = video.Title;
        RunOnUiThread(() => _titleView.Text = _title);
        var man = await Yt.Man(id);
        var list = new List<Choice>();
        foreach (var o in Pick.DownloadOptions(man))
        {
            var h = o.H;
            var res = h switch { 2160 => "4K", 4320 => "8K", 1440 => "QHD", _ => h + "p" };
            var format = o.WebM ? "webm" : "mp4";
            var size = o.V.Size.Bytes + (o.A?.Size.Bytes ?? 0);
            list.Add(new Choice(h, $"{res} · {(o.WebM ? "WebM" : "MP4")}", MediaProbe.Mb(size), () => StartYouTube(id, h, 0, format)));
        }
        var audio = Pick.Audios(man).FirstOrDefault();
        if (audio != null)
        {
            var bps = audio.Bitrate.BitsPerSecond;
            list.Add(new Choice(0, "🎧 Audio · M4A", MediaProbe.Mb(audio.Size.Bytes), () => StartYouTube(id, 0, bps, "auto")));
        }
        return list;
    }

    async Task<List<Choice>> DirectChoices(IEnumerable<string> urls, string refr, IReadOnlyDictionary<string, int>? labels = null)
    {
        using var gate = new SemaphoreSlim(6); // limited phone and network: a few probes at a time
        async Task<List<Choice>> One(string u)
        {
            await gate.WaitAsync();
            try
            {
                var list = new List<Choice>();
                if (u.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) || Dash.IsMpd(u))
                {
                    var opts = await MediaProbe.HlsOptionsAsync(u, refr);
                    if (opts.Count == 0 && !Dash.IsMpd(u)) list.Add(new Choice(-1, "Stream (HLS)", "", () => StartDirect(new FacebookMedia.Item("Stream (HLS)", u, false), 0)));
                    foreach (var (item, info) in opts)
                    {
                        var q = QualityOf(item.Kind);
                        list.Add(new Choice(q, item.Kind, info.Size, () => StartDirect(item, q)));
                    }
                    return list;
                }
                var probe = await MediaProbe.Probe(u, refr);
                if (probe.Format == "HTML") return list;
                var audio = probe.Format is "MP3" or "M4A" or "AAC" or "OGG" or "OPUS" or "WAV";
                // Height: the page's label, else the file's own header, else a mark in the address.
                var quality = labels != null && labels.TryGetValue(u, out var l) ? l : 0;
                var silent = false;
                if (quality == 0 && !audio && await Mp4Info.InspectAsync(u, refr) is { Video: true } file)
                {
                    quality = file.Height;
                    silent = !file.Audio;
                }
                if (quality == 0) quality = QualityFromUrl(u);
                var kind = audio ? "Audio file" : quality > 0 ? quality + "p" : "Video";
                var it = new FacebookMedia.Item(kind, u, audio);
                var text = (audio ? "🎧 " : "") + kind + (silent ? " (no sound)" : "") + " · " + probe.Format;
                list.Add(new Choice(audio ? 0 : quality, text, probe.Size, () => StartDirect(it, quality)));
                return list;
            }
            finally { gate.Release(); }
        }
        var all = await Task.WhenAll(urls.Select(One));
        return all.SelectMany(x => x).ToList();
    }

    // A normal page: read its HTML for media addresses (og:video, <source>, <video>, JSON players).
    async Task<List<Choice>> PageChoices()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(9) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", BrowserUa);
        http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "text/html,*/*");
        string html;
        using (var resp = await http.GetAsync(_url, HttpCompletionOption.ResponseHeadersRead))
        {
            if (!resp.IsSuccessStatusCode) return new List<Choice>();
            var type = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (type.StartsWith("video/") || type.StartsWith("audio/") || type.Contains("mpegurl") || type.Contains("dash+xml"))
                return await DirectChoices(new[] { _url }, _url);
            if (!type.Contains("html")) return new List<Choice>();
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            html = System.Text.Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 2_000_000));
        }
        var t = Regex.Match(html, @"<meta[^>]+property=[""']og:title[""'][^>]+content=[""']([^""']+)", RegexOptions.IgnoreCase);
        if (!t.Success) t = Regex.Match(html, @"<title[^>]*>([^<]+)</title>", RegexOptions.IgnoreCase);
        _title = t.Success ? System.Net.WebUtility.HtmlDecode(t.Groups[1].Value).Trim() : Compact(_url);
        RunOnUiThread(() => _titleView.Text = _title);

        var text = html.Replace("\\/", "/").Replace("&amp;", "&").Replace("\\u0026", "&");
        var labels = PageQuality.Read(text, _url);
        var matched = Regex.Matches(text, @"https?://[^""'\s<>\\]+?\.(?:mp4|m3u8|mpd|webm)(?:\?[^""'\s<>\\]*)?", RegexOptions.IgnoreCase)
            .Select(m => m.Value);
        var found = labels.Keys.Concat(matched).Distinct().Take(30).ToList();
        if (found.Count == 0) return new List<Choice>();
        var choices = await DirectChoices(found, _url, labels);
        // A master playlist's own child lists are not extra choices.
        if (choices.Any(c => c.Height > 0)) choices.RemoveAll(c => c.Height < 0);
        // Same resolution found twice: keep the first.
        return choices.GroupBy(c => c.Height > 0 ? c.Height.ToString() : c.Label + c.Size)
            .Select(g => g.OrderBy(c => c.Label.Contains("(no sound)") ? 1 : 0).First())
            .OrderByDescending(c => c.Height).ToList();
    }

    static int QualityOf(string kind) =>
        Regex.Match(kind, @"(\d{3,4})p") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;

    static int QualityFromUrl(string url) =>
        Regex.Match(url, @"(?<![0-9])(2160|1440|1080|720|480|360|240)p?(?![0-9])") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;

    // ---------- UI ----------

    void ShowChoices(List<Choice> all)
    {
        RunOnUiThread(() =>
        {
            _spinner.Visibility = ViewStates.Gone;
            _statusView.Text = "Choose a quality";
            _options.RemoveAllViews();
            // 360 / 720 / 1080 first; everything else behind "Show more".
            var common = new[] { 1080, 720, 360 };
            var primary = all.Where(c => common.Contains(c.Height)).Take(3).ToList();
            foreach (var c in all) { if (primary.Count >= 3) break; if (!primary.Contains(c)) primary.Add(c); }
            var rest = all.Where(c => !primary.Contains(c)).ToList();
            if (all.Count <= 3) { primary = all; rest = new List<Choice>(); }
            foreach (var c in primary) _options.AddView(OptionRow(c));
            if (rest.Count > 0)
            {
                var more = MoreRow($"⋯ Show more ({rest.Count})");
                more.Click += (_, _) =>
                {
                    _options.RemoveView(more);
                    foreach (var c in rest) _options.AddView(OptionRow(c));
                };
                _options.AddView(more);
            }
        });
    }

    TextView MoreRow(string text)
    {
        var v = new TextView(this) { Text = text };
        v.SetTextColor(new Color(_accent));
        v.SetTextSize(Android.Util.ComplexUnitType.Sp, 14);
        v.SetPadding(Dp(12), Dp(12), Dp(12), Dp(12));
        v.Clickable = true;
        return v;
    }

    View OptionRow(Choice c)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(Dp(14), Dp(12), Dp(14), Dp(12));
        var shape = new GradientDrawable();
        shape.SetColor(_row);
        shape.SetCornerRadius(Dp(12));
        row.Background = shape;
        row.Clickable = true;
        var label = new TextView(this) { Text = c.Label };
        label.SetTextColor(new Color(_fg));
        label.SetTextSize(Android.Util.ComplexUnitType.Sp, 14);
        row.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var size = new TextView(this) { Text = c.Size };
        size.SetTextColor(new Color(_muted));
        size.SetTextSize(Android.Util.ComplexUnitType.Sp, 12);
        row.AddView(size);
        var arrow = new TextView(this) { Text = "  ⬇" };
        arrow.SetTextColor(new Color(_accent));
        row.AddView(arrow);
        row.Click += (_, _) => { row.Enabled = false; c.Go(); };
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(6) };
        row.LayoutParameters = lp;
        return row;
    }

    void ShowMessage(string text)
    {
        RunOnUiThread(() => { _spinner.Visibility = ViewStates.Gone; _statusView.Text = text; });
    }

    void OpenInApp()
    {
        RunOnUiThread(() =>
        {
            try
            {
                var i = new Intent(this, typeof(MainActivity));
                i.SetAction(Intent.ActionView);
                i.SetData(Android.Net.Uri.Parse(_url));
                i.AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop | ActivityFlags.ClearTop);
                StartActivity(i);
            }
            catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Share", "OpenInApp: " + ex.Message); }
            Finish();
        });
    }

    // ---------- starting downloads ----------

    void StartYouTube(string id, int h, long ab, string format)
    {
        var title = string.IsNullOrWhiteSpace(_title) ? "YouTube video" : _title;
        var it = new Intent(this, typeof(DownloadService));
        it.PutExtra("id", id);
        it.PutExtra("h", h);
        it.PutExtra("ab", ab);
        it.PutExtra("fmt", format);
        it.PutExtra("t", title);
        it.PutExtra("wifi", Microsoft.Maui.Storage.Preferences.Get("wifi", false));
        it.PutExtra("allow_duplicate", false);
        it.PutExtra("incognito", false);
        it.PutExtra("private_session_id", "");
        Launch(it);
    }

    void StartDirect(FacebookMedia.Item pick, int quality)
    {
        var audio = pick.AudioOnly;
        var title = string.IsNullOrWhiteSpace(_title) ? Compact(_url) : _title;
        var suffix = audio ? " (audio)" : quality > 0 ? $" ({quality}p)" : "";
        var baseName = SurfPlay.DownloadService.SafeFileName(title + suffix);
        var refr = _url;
        var headers = new Dictionary<string, string> { ["User-Agent"] = BrowserUa, ["Referer"] = refr };
        var it = new Intent(this, typeof(DownloadService));
        it.PutExtra("url", pick.Url);
        if (pick.AudioUrl != null) it.PutExtra("audio_url", pick.AudioUrl);
        it.PutExtra("ref", refr);
        // A shared link comes from outside SurfPlay: no browser cookies are attached.
        it.PutExtra("headers", System.Text.Json.JsonSerializer.Serialize(headers));
        it.PutExtra("t", baseName);
        if (audio) it.PutExtra("fn", baseName + ".m4a");
        it.PutExtra("incognito", false);
        it.PutExtra("private_session_id", "");
        Launch(it);
    }

    void Launch(Intent intent)
    {
        _ = Task.Run(async () =>
        {
            bool started;
            try { started = await SurfPlay.DownloadService.LaunchAsync(intent, null); }
            catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Share", "Launch: " + ex.Message); started = false; }
            RunOnUiThread(() =>
            {
                Toast.MakeText(this, started ? "Download started in SurfPlay" : "The download could not start", ToastLength.Short)?.Show();
                Finish();
            });
        });
    }
}
