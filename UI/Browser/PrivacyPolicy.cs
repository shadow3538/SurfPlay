namespace SurfPlay;

public static class PrivacyPolicy
{
    public const string SafeBrowsingKey = "browser_safebrowsing";
    public const string ThirdPartyCookiesKey = "browser_third_party_cookies";
    public const string HttpsOnlyKey = "browser_https_only";

    public const string WebRtcKey = "block_webrtc";

    public static bool BlockWebRtc => Preferences.Get(WebRtcKey, true);
    public const string WebRtcJs = """
    (function(){
      if(window.__spRtcBlocked)return;window.__spRtcBlocked=true;
      var blocked=['RTCPeerConnection','webkitRTCPeerConnection','mozRTCPeerConnection','RTCDataChannel','RTCIceCandidate','RTCSessionDescription','RTCRtpSender','RTCRtpReceiver','RTCSctpTransport','RTCDtlsTransport','RTCIceTransport'];
      blocked.forEach(function(k){try{Object.defineProperty(window,k,{value:undefined,configurable:false,writable:false})}catch(e){try{window[k]=undefined}catch(x){}}});
      function denied(){var e=new Error('WebRTC is disabled by SurfPlay privacy settings');e.name='NotAllowedError';return Promise.reject(e)}
      try{
        var md=navigator.mediaDevices;
        if(md){['getUserMedia','getDisplayMedia'].forEach(function(k){try{Object.defineProperty(md,k,{value:denied,configurable:false,writable:false})}catch(e){try{md[k]=denied}catch(x){}}});
          try{Object.defineProperty(md,'enumerateDevices',{value:function(){return Promise.resolve([])},configurable:false,writable:false})}catch(e){}}
      }catch(e){}
      ['getUserMedia','webkitGetUserMedia','mozGetUserMedia'].forEach(function(k){try{Object.defineProperty(navigator,k,{value:function(a,b){if(typeof b==='function')b({name:'NotAllowedError',message:'Blocked by SurfPlay'});else if(typeof a==='function')a({name:'NotAllowedError',message:'Blocked by SurfPlay'})},configurable:false,writable:false})}catch(e){}});
    })();
    """;

    public static bool HttpsOnly => Preferences.Get(HttpsOnlyKey, true);

    static bool IsLocalHost(string host)
    {
        if (string.IsNullOrEmpty(host)) return true;
        if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _)) return true;
        var h = host.ToLowerInvariant();
        return !h.Contains('.') || h.EndsWith(".local") || h.EndsWith(".lan") || h.EndsWith(".internal") || h.EndsWith(".home.arpa");
    }

    static readonly System.Text.RegularExpressions.Regex TrackRx = new(
        "^(utm_.*|fbclid|gclid|gbraid|wbraid|dclid|msclkid|igshid|mc_cid|mc_eid|yclid|twclid|ttclid|_hsenc|_hsmi|mkt_tok|vero_id|li_fat_id)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);
    static string _lastCleaned = "";
    static long _lastCleanedAt;

    public static string StripTracking(string url)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Query.Length < 2) return url;
            var parts = u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries);
            var kept = parts.Where(p => !TrackRx.IsMatch(Uri.UnescapeDataString(p.Split('=')[0]))).ToArray();
            if (kept.Length == parts.Length) return url;
            var clean = new UriBuilder(u) { Query = string.Join("&", kept) }.Uri.AbsoluteUri;

            var now = System.Environment.TickCount64;
            if (clean == _lastCleaned && now - _lastCleanedAt < 5000) return url;
            _lastCleaned = clean; _lastCleanedAt = now;
            return clean;
        }
        catch { return url; }
    }

    public static string UpgradeHttpUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return url ?? string.Empty;
        if (!HttpsOnly || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttp || IsLocalHost(uri.Host)) return url;
        try
        {
            var builder = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps };
            if (uri.IsDefaultPort || uri.Port == 80) builder.Port = -1;
            return builder.Uri.AbsoluteUri;
        }
        catch { return url; }
    }

    public static void Apply(Android.Webkit.WebView webView)
    {
        try
        {
            var settings = webView.Settings;
            settings.AllowFileAccess = false;
            settings.AllowContentAccess = false;
            settings.AllowFileAccessFromFileURLs = false;
            settings.AllowUniversalAccessFromFileURLs = false;
            settings.SetGeolocationEnabled(false);
            settings.SaveFormData = false;

            settings.SavePassword = false;

            settings.MixedContentMode = Android.Webkit.MixedContentHandling.NeverAllow;

            settings.JavaScriptCanOpenWindowsAutomatically = false;
        }
        catch { }

        try
        {
            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.O)
                webView.Settings.SafeBrowsingEnabled = Preferences.Get(SafeBrowsingKey, true);
        }
        catch { }

        try
        {
            Android.Webkit.CookieManager.Instance?.SetAcceptThirdPartyCookies(
                webView, Preferences.Get(ThirdPartyCookiesKey, false));
        }
        catch { }
    }

    public static string FingerprintingStatus =>
        "Optional site-level masking changes a few canvas, audio and hardware signals. Other identifiers and rendering traits remain visible; this may break some sites and is not complete fingerprinting protection.";
}
