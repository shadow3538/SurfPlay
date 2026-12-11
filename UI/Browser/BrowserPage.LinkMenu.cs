using Android.Content;
using System.Text.RegularExpressions;

namespace SurfPlay;

public partial class BrowserPage
{
    static readonly HttpClient ImageHttp = MakeImageHttp();

    static HttpClient MakeImageHttp()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Linux; Android 13) AppleWebKit/537.36 Chrome/120 Mobile Safari/537.36");
        return c;
    }

    sealed class HrefHandler : Android.OS.Handler
    {
        readonly Action<string?, string?, string?> _done;
        public HrefHandler(Action<string?, string?, string?> done) : base(Android.OS.Looper.MainLooper!) => _done = done;
        public override void HandleMessage(Android.OS.Message msg)
        {
            var d = msg.Data;
            _done(d?.GetString("url"), d?.GetString("title"), d?.GetString("src"));
        }
    }

    static bool IsHttpUrl(string? s) => Uri.TryCreate(s, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https");

    bool HandleLongPress(Android.Webkit.WebView wv, TabState tab)
    {
        var r = wv.GetHitTestResult();
        if (r == null) return false;
        var type = (int)r.Type;
        var extra = r.Extra ?? "";
        if (type == 7 && IsHttpUrl(extra)) { _ = ShowLinkMenuAsync(tab, extra, null, null); return true; }
        if (type == 5 && IsHttpUrl(extra)) { _ = ShowLinkMenuAsync(tab, null, extra, null); return true; }
        if (type == 8)
        {
            var image = IsHttpUrl(extra) ? extra : null;
            var handler = new HrefHandler((url, title, src) =>
                _ = ShowLinkMenuAsync(tab, IsHttpUrl(url) ? url : null, IsHttpUrl(src) ? src : image, title));
            wv.RequestFocusNodeHref(handler.ObtainMessage());
            return true;
        }
        return false;
    }

    async Task ShowLinkMenuAsync(TabState tab, string? link, string? image, string? title)
    {
        if (link == null && image == null) return;
        var items = new List<PopupItem>();
        var page = tab.Sniffer?.Page ?? tab.Url ?? "";
        var priv = tab.IsIncognito;
        if (link != null)
        {
            var l = link;
            if (!priv) items.Add(new PopupItem("＋", "Open in new tab", () => OpenInNewTab(l, false)));
            items.Add(new PopupItem("⧉", priv ? "Open in background (Private)" : "Open in background tab", () => OpenInBackgroundTab(l, priv)));
            items.Add(new PopupItem("◧", "Open in same group", () => OpenInBackgroundTab(l, priv, sameGroup: true)));
            items.Add(new PopupItem("🕶", priv ? "Open in new Private tab" : "Open in Private tab", () => OpenInNewTab(l, true)));
            items.Add(new PopupItem("⎘", "Copy link address", () => CopyText(l, "Link copied")));
            items.Add(new PopupItem("✧", "Copy clean link", () => CopyText(LinkCleaner.Clean(l), "Clean link copied")));
            items.Add(new PopupItem("↓", "Download link", () => DownloadUrl(l, page, false)));
            items.Add(new PopupItem("↗", "Share link", () => ShareLink(l, title)));
        }
        if (image != null)
        {
            var img = image;
            items.Add(new PopupItem("▧", "Open image in new tab", () => OpenInNewTab(img, priv), true, link != null));
            items.Add(new PopupItem("◧", "Preview image", () => PreviewImage(img)));
            items.Add(new PopupItem("⎘", "Copy image", () => CopyImageAsync(img, page)));
            items.Add(new PopupItem("↓", "Download image", () => DownloadUrl(img, page, true)));
            items.Add(new PopupItem("↗", "Share image", () => ShareImageAsync(img, page)));
        }
        var shown = link ?? image!;
        var host = HostOf(shown);
        var head = new PopupHeader(
            string.IsNullOrWhiteSpace(title) ? (link != null ? (host.Length > 0 ? host : "Link") : "Image") : title!.Trim(),
            shown, image);
        await PopupMenu.ShowAsync(this, items, head);
    }

    async Task OpenInNewTab(string url, bool incognito)
    {
        var before = _tabs.Count;
        await NewTab(incognito);
        if (_tabs.Count == before) return;
        Navigate(url);
    }

    // Loads the link in a new tab of the same mode but keeps you on the current tab.
    async Task OpenInBackgroundTab(string url, bool incognito, bool sameGroup = false)
    {
        if (_tabs.Count == 0 || _tab >= _tabs.Count) { await OpenInNewTab(url, incognito); return; }
        var current = _tabs[_tab];
        if (sameGroup) current.GroupId ??= Guid.NewGuid().ToString("N")[..8];
        await NewTab(incognito);
        if (_tabs.Count == 0 || ReferenceEquals(_tabs[_tab], current)) return;
        if (sameGroup) _tabs[_tab].GroupId = current.GroupId;
        Navigate(url);
        var back = _tabs.IndexOf(current);
        if (back >= 0) { SaveTab(); _tab = back; ShowTab(); }
        RefreshGroupStrip();
        AppToast.Show(sameGroup ? "Opened in this tab's group" : incognito ? "Opened in a background private tab" : "Opened in a background tab", ToastKind.Info);
    }

    static async Task CopyText(string text, string message)
    {
        try { await Clipboard.Default.SetTextAsync(text); } catch { }
        AppToast.Show(message, ToastKind.Info);
    }

    async Task DownloadUrl(string url, string referer, bool image)
    {
        string fileName;
        try { fileName = System.IO.Path.GetFileName(new Uri(url).AbsolutePath); }
        catch { fileName = image ? "image" : "download"; }
        if (string.IsNullOrWhiteSpace(fileName)) fileName = image ? "image" : "download";
        var privateNotice = IsCurrentTabIncognito
            ? "\n\nPrivate session: the file remains on this device; browser download history is cleared when you close private tabs."
            : "";
        if (!await PremiumDialog.ConfirmAsync(this, "Download this file?", fileName + "\nFrom: " + HostOf(url) + privateNotice, "Download", "Cancel")) return;
        var it = new Intent(Platform.AppContext, typeof(DownloadService));
        it.PutExtra("url", url);
        it.PutExtra("ref", referer);
        it.PutExtra("t", System.IO.Path.GetFileNameWithoutExtension(fileName));
        it.PutExtra("fn", fileName);
        it.PutExtra("incognito", IsCurrentTabIncognito);
        it.PutExtra("private_session_id", IsCurrentTabIncognito ? IncognitoProfile.CurrentSessionId : "");
        var started = await DownloadService.LaunchAsync(it, fileName);
        if (started) AppToast.Banner("Download started", fileName, ToastKind.Success, () => _ = NavigationService.OpenDownloads());
        else AppToast.Show("Download was not started. Try again.", ToastKind.Warning);
    }

    static async Task ShareLink(string url, string? title)
    {
        try { await Share.Default.RequestAsync(new ShareTextRequest { Uri = url, Title = "Share link", Text = title }); } catch { }
    }

    static async Task<string?> FetchImageToCache(string url, string referer)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (Uri.TryCreate(referer, UriKind.Absolute, out var r)) req.Headers.Referrer = r;
            using var resp = await ImageHttp.SendAsync(req);
            resp.EnsureSuccessStatusCode();
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            var type = resp.Content.Headers.ContentType?.MediaType ?? "";
            var ext = type.Contains("png") ? ".png" : type.Contains("webp") ? ".webp" : type.Contains("gif") ? ".gif" : ".jpg";
            var shareDir = System.IO.Path.Combine(FileSystem.CacheDirectory, "shared");
            Directory.CreateDirectory(shareDir);
            var path = System.IO.Path.Combine(shareDir, "img_" + Guid.NewGuid().ToString("N")[..8] + ext);
            await File.WriteAllBytesAsync(path, bytes);
            return path;
        }
        catch { return null; }
    }

    static async Task ShareImageAsync(string url, string referer)
    {
        AppToast.Show("Preparing image…", ToastKind.Info);
        var path = await FetchImageToCache(url, referer);
        if (path == null) { AppToast.Show("Could not load the image", ToastKind.Error); return; }
        try { await Share.Default.RequestAsync(new ShareFileRequest { Title = "Share image", File = new ShareFile(path) }); } catch { }
    }

    static async Task CopyImageAsync(string url, string referer)
    {
        var path = await FetchImageToCache(url, referer);
        if (path != null)
        {
            try
            {
                var ctx = Platform.AppContext;
                var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(ctx, ctx.PackageName + ".fileprovider", new Java.IO.File(path));
                var cm = (ClipboardManager?)ctx.GetSystemService(Context.ClipboardService);
                if (cm != null && uri != null)
                {
                    cm.PrimaryClip = ClipData.NewUri(ctx.ContentResolver, "image", uri);
                    AppToast.Show("Image copied", ToastKind.Info);
                    return;
                }
            }
            catch { }
        }
        await CopyText(url, "Could not copy the picture; image address copied");
    }

    async Task PreviewImage(string url)
    {
        var page = new ContentPage { BackgroundColor = Colors.Black };
        var image = new Image { Source = ImageSource.FromUri(new Uri(url)), Aspect = Aspect.AspectFit };
        var close = new IconButton("close", 20, 48, Colors.White, background: Color.FromArgb("#66000000")) { HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, 40, 14, 0) };
        SemanticProperties.SetDescription(close, "Close preview");
        close.Clicked += async (_, _) => { try { await Navigation.PopModalAsync(false); } catch { } };
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => { try { await Navigation.PopModalAsync(false); } catch { } };
        image.GestureRecognizers.Add(tap);
        page.Content = new Grid { Children = { image, close } };
        await Navigation.PushModalAsync(page, false);
    }
}

public static class LinkCleaner
{
    static readonly Regex Tracker = new("^(utm_.*|fbclid|gclid|dclid|msclkid|igshid|mc_cid|mc_eid|yclid|_hsenc|_hsmi|ref_src|ref_url|spm|si)$", RegexOptions.IgnoreCase);

    public static string Clean(string url)
    {
        try
        {
            var u = new Uri(url);
            if (string.IsNullOrEmpty(u.Query)) return url;
            var kept = u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => !Tracker.IsMatch(Uri.UnescapeDataString(p.Split('=')[0]))).ToList();
            var b = new UriBuilder(u) { Query = string.Join("&", kept) };
            return b.Uri.AbsoluteUri;
        }
        catch { return url; }
    }
}
