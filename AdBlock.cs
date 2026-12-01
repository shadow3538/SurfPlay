namespace SurfPlay;

public static class AdBlock
{
    public static bool Enabled = true;

    public static volatile int Version;

    static volatile HashSet<string> _off = new(Preferences.Get("adoff", "").Split(',', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);

    static readonly HashSet<string> SecondLevel = new(StringComparer.OrdinalIgnoreCase)
    {
        "co.uk", "org.uk", "ac.uk", "gov.uk", "com.au", "net.au", "org.au", "co.in", "com.bd", "net.bd", "org.bd", "gov.bd", "edu.bd",
        "co.jp", "com.br", "com.cn", "co.nz", "co.za", "com.pk", "com.sg", "com.my", "com.tr", "com.mx", "co.id", "com.hk", "com.tw"
    };

    public static string SiteKey(string host)
    {
        host = (host ?? "").Trim().TrimEnd('.').ToLowerInvariant();
        if (host.Length == 0 || System.Net.IPAddress.TryParse(host, out _)) return host;
        var p = host.Split('.');
        if (p.Length <= 2) return host;
        var lastTwo = p[^2] + "." + p[^1];
        return SecondLevel.Contains(lastTwo) && p.Length >= 3 ? string.Join('.', p[^3..]) : lastTwo;
    }

    public static bool IsThirdParty(string pageHost, string requestHost) =>
        pageHost.Length > 0 && requestHost.Length > 0 && !string.Equals(SiteKey(pageHost), SiteKey(requestHost), StringComparison.OrdinalIgnoreCase);

    public static bool Active(string host) => Enabled && !_off.Contains(SiteKey(host));

    const string SiteAllowKey = "adblock_site_allow_v1";
    static volatile HashSet<string> _siteAllows = LoadSiteAllows();
    static HashSet<string> LoadSiteAllows() => new(Preferences.Get(SiteAllowKey, "").Split('\n', StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
    static string SiteAllowEntry(string pageHost, string requestHost) => SiteKey(pageHost) + "|" + requestHost.Trim().TrimEnd('.').ToLowerInvariant();
    public static bool IsSiteRequestAllowed(string pageHost, string requestHost) =>
        pageHost.Length > 0 && requestHost.Length > 0 && _siteAllows.Contains(SiteAllowEntry(pageHost, requestHost));
    public static bool AddSiteRequestAllow(string pageHost, string requestHost)
    {
        requestHost = (requestHost ?? "").Trim().TrimEnd('.').ToLowerInvariant();
        if (SiteKey(pageHost).Length == 0 || Uri.CheckHostName(requestHost) != UriHostNameType.Dns) return false;
        var next = new HashSet<string>(_siteAllows, StringComparer.OrdinalIgnoreCase) { SiteAllowEntry(pageHost, requestHost) };
        _siteAllows = next;
        Version++;
        Preferences.Set(SiteAllowKey, string.Join("\n", next));
        return true;
    }
    public static bool RemoveSiteRequestAllow(string pageHost, string requestHost)
    {
        var next = new HashSet<string>(_siteAllows, StringComparer.OrdinalIgnoreCase);
        var removed = next.Remove(SiteAllowEntry(pageHost, requestHost));
        if (removed) { _siteAllows = next; Version++; Preferences.Set(SiteAllowKey, string.Join("\n", next)); }
        return removed;
    }
    public static string[] GetSiteRequestAllows(string pageHost) => _siteAllows
        .Where(x => x.StartsWith(SiteKey(pageHost) + "|", StringComparison.OrdinalIgnoreCase))
        .Select(x => x[(x.IndexOf('|') + 1)..]).OrderBy(x => x).ToArray();

    public static void SetSite(string host, bool enabled)
    {
        var key = SiteKey(host);
        if (key.Length == 0) return;
        var next = new HashSet<string>(_off, StringComparer.OrdinalIgnoreCase);
        if (enabled) next.Remove(key); else next.Add(key);
        _off = next;
        Version++;
        Preferences.Set("adoff", string.Join(',', next));
    }

    static volatile HashSet<string> _hosts = new(StringComparer.OrdinalIgnoreCase);
    public static int HostRuleCount => _hosts.Count + FilterRuleEngine.NetworkRuleCount;
    public static int CosmeticRuleCount => FilterRuleEngine.CosmeticRuleCount;
    public static int UnsupportedRuleCount => FilterRuleEngine.UnsupportedRuleCount;
    static string _cosmetic = "";
    public static string CosmeticJs => _cosmetic;
    public static string CosmeticJsFor(string pageHost) => FilterRuleEngine.CosmeticJsFor(pageHost);

    static readonly string[] DownloadSel = { "download", "dl-", "-dl", "_dl", "dlbtn", "btn-dl", "getfile", "get-file", "get_file", "direct-link", "mirror" };

    static readonly string[] BadSel = { ":has", ":-abp", ":xpath", ":matches", ":style", ":remove", ":contains", ":not(:", "{", "}", ";", "\\", "</style" };

    internal static void LoadFilterData(string hostsText, string easyListText, string easyPrivacyText)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (hostsText ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && (parts[0] == "0.0.0.0" || parts[0] == "127.0.0.1") &&
                parts[1] != "localhost" && parts[1] != "0.0.0.0" &&
                Uri.CheckHostName(parts[1]) == UriHostNameType.Dns)
                set.Add(parts[1].TrimEnd('.').ToLowerInvariant());
        }

        FilterRuleEngine.Load(easyListText ?? "", easyPrivacyText ?? "");
        _hosts = set;
        Version++;
        _cosmetic = "";
    }

    public static bool IsBlockedFor(string pageHost, string requestHost) =>
        IsThirdParty(pageHost, requestHost) && IsBlocked(requestHost);

    internal static FilterRuleEngine.FilterMatch? EvaluateRequest(string pageUrl, string requestUrl, FilterRuleEngine.ResourceKind kind) =>
        FilterRuleEngine.Evaluate(pageUrl, requestUrl, kind);
    internal static bool? EvaluatePopup(string pageUrl, string targetUrl) => FilterRuleEngine.EvaluatePopup(pageUrl, targetUrl);

    static readonly string[] FileHosts =
    {
        "drive.google.com", "docs.google.com", "drive.usercontent.google.com", "googleusercontent.com", "dropbox.com", "dropboxusercontent.com",
        "mediafire.com", "mega.nz", "mega.io", "pixeldrain.com", "gofile.io", "1fichier.com", "terabox.com", "teraboxapp.com", "4shared.com",
        "sendspace.com", "krakenfiles.com", "workupload.com", "wetransfer.com", "we.tl", "onedrive.live.com", "1drv.ms", "sharepoint.com",
        "github.com", "githubusercontent.com", "sourceforge.net", "archive.org", "mirrors.kernel.org"
    };

    public static bool IsFileHost(string host) => !string.IsNullOrEmpty(host) && Sniffer.HostIn(host, FileHosts);

    static readonly HashSet<string> DownloadExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".webm", ".m4v", ".3gp", ".ts", ".mp3", ".m4a", ".aac", ".flac", ".wav", ".ogg", ".opus",
        ".zip", ".rar", ".7z", ".tar", ".gz", ".pdf", ".epub", ".iso", ".srt", ".vtt", ".apk", ".xapk", ".exe", ".msi"
    };

    public static bool LooksLikeDownload(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        var ext = Path.GetExtension(path);
        return ext.Length > 1 && DownloadExt.Contains(ext);
    }

    public static bool IsBlocked(string host)
    {
        if (!Enabled || string.IsNullOrEmpty(host) || IsFileHost(host)) return false;
        while (host.Contains('.'))
        {
            if (_hosts.Contains(host)) return true;
            host = host[(host.IndexOf('.') + 1)..];
        }
        return false;
    }

    public const string YtAdJs = """
    (function () {
      if (window.__mtAd) return; window.__mtAd = 2;
      var KEYS = ['adPlacements', 'playerAds', 'adSlots', 'adBreakHeartbeatParams', 'adBreakParams'];
      var CARDS = ['adSlotRenderer', 'promotedSparklesWebRenderer', 'promotedSparklesTextSearchRenderer', 'compactPromotedVideoRenderer',
        'promotedVideoRenderer', 'bannerPromoRenderer', 'statementBannerRenderer', 'inFeedAdLayoutRenderer', 'displayAdRenderer',
        'videoMastheadAdV3Renderer', 'primetimePromoRenderer', 'brandVideoSingletonRenderer', 'brandVideoShelfRenderer', 'searchPyvRenderer',
        'playerLegacyDesktopWatchAdsRenderer', 'adBreakServiceRenderer', 'actionCompanionAdRenderer'];
      function hasCard(it) {
        if (!it || typeof it !== 'object') return false;
        for (var i = 0; i < CARDS.length; i++) if (CARDS[i] in it) return true;
        var c = it.richItemRenderer && it.richItemRenderer.content;
        if (c) for (var j = 0; j < CARDS.length; j++) if (CARDS[j] in c) return true;
        return false;
      }
      var budget = 0;
      function walk(o, d) {
        if (!o || typeof o !== 'object' || d > 12 || budget-- < 0) return;
        if (Array.isArray(o)) {
          for (var i = o.length - 1; i >= 0; i--) { if (hasCard(o[i])) o.splice(i, 1); else walk(o[i], d + 1); }
          return;
        }
        for (var k = 0; k < KEYS.length; k++) if (KEYS[k] in o) { try { delete o[KEYS[k]]; } catch (e) {} }
        for (var key in o) { var v = o[key]; if (v && typeof v === 'object') walk(v, d + 1); }
      }
      function prune(o) { budget = 30000; try { walk(o, 0); } catch (e) {} return o; }
      var _parse = JSON.parse;
      try {
        JSON.parse = function (t, r) {
          var v = _parse.call(this, t, r);
          try { if (v && typeof v === 'object' && (v.streamingData || v.playerResponse || v.adPlacements || v.responseContext || v.contents)) prune(v); } catch (e) {}
          return v;
        };
      } catch (e) {}
      try {
        var _f = window.fetch;
        window.fetch = function () {
          var a = arguments, u = '';
          try { u = typeof a[0] === 'string' ? a[0] : ((a[0] && a[0].url) || ''); } catch (e) {}
          var p = _f.apply(this, a);
          if (!/\/youtubei\/v1\/(player|next|browse|search|reel)/.test(u)) return p;
          return p.then(function (res) {
            return res.clone().text().then(function (t) {
              try {
                var j = _parse.call(JSON, t); prune(j);
                return new Response(JSON.stringify(j), { status: res.status, statusText: res.statusText, headers: res.headers });
              } catch (e) { return res; }
            });
          });
        };
      } catch (e) {}
      ['ytInitialPlayerResponse', 'ytInitialData'].forEach(function (name) {
        try {
          var cur;
          Object.defineProperty(window, name, { configurable: true, get: function () { return cur; }, set: function (x) { cur = prune(x); } });
        } catch (e) {}
      });

      var CSS1 = 'ytd-ad-slot-renderer,ytd-in-feed-ad-layout-renderer,ytd-display-ad-renderer,ytd-promoted-sparkles-web-renderer,ytd-promoted-video-renderer,' +
        'ytd-banner-promo-renderer,ytd-statement-banner-renderer,ytd-video-masthead-ad-v3-renderer,ytd-primetime-promo-renderer,#masthead-ad,#player-ads,' +
        'ytm-promoted-sparkles-web-renderer,ytm-promoted-video-renderer,ytm-companion-slot,ytm-ad-slot-renderer,ad-slot-renderer,.ytp-ad-overlay-container,' +
        '.ytp-ad-module,.ytp-ad-image-overlay,.ytp-ad-text-overlay,.ytp-paid-content-overlay,ytd-enforcement-message-view-model{display:none!important}';
      var CSS2 = 'ytd-rich-item-renderer:has(ytd-ad-slot-renderer),ytd-rich-section-renderer:has(ytd-ad-slot-renderer),ytm-rich-item-renderer:has(ad-slot-renderer),' +
        'ytm-item-section-renderer:has(ytm-promoted-sparkles-web-renderer){display:none!important}';
      function addStyles() {
        try {
          var root = document.head || document.documentElement;
          if (!root) { document.addEventListener('DOMContentLoaded', addStyles, { once: true }); return; }
          [CSS1, CSS2].forEach(function (css) { var s = document.createElement('style'); s.textContent = css; root.appendChild(s); });
        } catch (e) {}
      }
      addStyles();

      var inAd = false, prevMuted = false, prevRate = 1;
      function tick() {
        try {
          var pl = document.querySelector('.html5-video-player');
          var v = document.querySelector('video.html5-main-video') || document.querySelector('video');
          var ad = !!pl && (pl.classList.contains('ad-showing') || pl.classList.contains('ad-interrupting'));
          if (ad && v) {
            if (!inAd) { inAd = true; prevMuted = v.muted; prevRate = v.playbackRate || 1; }
            v.muted = true; v.playbackRate = 16;
            if (isFinite(v.duration) && v.duration > 0) v.currentTime = v.duration;
            var b = document.querySelector('.ytp-skip-ad-button,.ytp-ad-skip-button,.ytp-ad-skip-button-modern,.ytp-ad-skip-button-container button,.ytp-ad-overlay-close-button');
            if (b) b.click();
          } else if (inAd && v) {
            inAd = false; v.muted = prevMuted; v.playbackRate = prevRate;
          }
          var enf = document.querySelector('ytd-enforcement-message-view-model');
          if (enf) {
            var dlg = enf.closest('tp-yt-paper-dialog') || enf;
            dlg.remove();
            var bd = document.querySelector('tp-yt-iron-overlay-backdrop'); if (bd) bd.remove();
            if (document.body) document.body.style.overflow = '';
            if (v && v.paused) { var pr = v.play(); if (pr && pr.catch) pr.catch(function () {}); }
          }
        } catch (e) {}
      }
      setInterval(tick, 1000);
    })();
    """;

    public const string Js = """
    (function(){try{
    var st=document.createElement('style');
    st.textContent='.adsbygoogle,ins.adsbygoogle,[id^=google_ads],[id*=ad-slot],[class*=ad-banner],[class*=adsbox]{display:none!important}';
    (document.head||document.documentElement).appendChild(st);
    }catch(e){}})();
    """;
}
