using Android.Webkit;

namespace SurfPlay;


internal static class BridgeSecurity
{
    internal static bool TryGetOrigin(string? value, out string origin)
    {
        origin = string.Empty;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo) || string.IsNullOrWhiteSpace(uri.Host)) return false;
        origin = uri.GetLeftPart(UriPartial.Authority).TrimEnd('/').ToLowerInvariant();
        return origin.Length > 0;
    }

    internal static bool IsAllowedPage(string? value)
    {
        if (!TryGetOrigin(value, out _) || !Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
        return uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
    }
}

public static class MediaSniff
{
    public const string Js = """
    (function(){if(window.__spSniff)return;window.__spSniff=1;var seen={};
    function norm(u){return String(u).replace(/\\u0026/g,'&').replace(/\\u002F/gi,'/').replace(/\\\//g,'/').replace(/&amp;/g,'&')}
    function push(u){try{u=norm(u);if(!/^https?:\/\//i.test(u)||seen[u]||u.length>2000)return;seen[u]=1;SurfPlaySniff.found("__N__",u)}catch(e){}}
    var keyrx=/"(?:playable_url(?:_quality_hd)?|browser_native_(?:hd|sd)_url|hd_src(?:_no_ratelimit)?|sd_src(?:_no_ratelimit)?|progressive_url|video_url|contentUrl|playAddr|downloadAddr|play_addr|download_url|src|url)"\s*:\s*"([^"]+)"/g;
    var filerx=/https?:(?:\\?\/){2}[^"'\s<>\\]+?\.(?:mp4|m4a|webm|m3u8|mpd|mov)(?:\?[^"'\s<>\\]*)?/gi;
    function scan(t){if(!t||t.length>2000000)return;var m;
      keyrx.lastIndex=0;while((m=keyrx.exec(t))){var u=norm(m[1]);if(/^https?:/i.test(u)&&/(\.mp4|\.m4a|\.webm|\.m3u8|\.mpd|\.mov|fbcdn|tiktok|cdninstagram|twimg|googlevideo)/i.test(u)&&!/\.(jpg|jpeg|png|webp|gif|js|css)(\?|$)/i.test(u))push(u)}
      filerx.lastIndex=0;while((m=filerx.exec(t)))push(m[0])}
    var of=window.fetch;if(of){window.fetch=function(){var p=of.apply(this,arguments);try{p.then(function(r){try{var ct=r.headers.get('content-type')||'';if(/json|text|xml|javascript/i.test(ct))r.clone().text().then(scan)}catch(e){}}).catch(function(){})}catch(e){}return p}}
    var oo=XMLHttpRequest.prototype.open;XMLHttpRequest.prototype.open=function(){this.addEventListener('load',function(){try{if(this.responseType===''||this.responseType==='text')scan(this.responseText)}catch(e){}});return oo.apply(this,arguments)};
    function dom(){try{
      [].forEach.call(document.querySelectorAll('video,source'),function(v){var s=v.currentSrc||v.src;if(s&&/^https?:/i.test(s))push(s)});
      [].forEach.call(document.querySelectorAll('meta[property="og:video"],meta[property="og:video:url"],meta[property="og:video:secure_url"],meta[name="twitter:player:stream"]'),function(m){if(m.content&&/\.(mp4|m3u8|mpd|webm|mov)/i.test(m.content))push(m.content)});
      [].forEach.call(document.querySelectorAll('script[type="application/ld+json"],script[type="application/json"],script#__UNIVERSAL_DATA_FOR_REHYDRATION__,script#SIGI_STATE'),function(s){scan(s.textContent)})}catch(e){}}
    dom();document.addEventListener('DOMContentLoaded',dom);setInterval(function(){if(document.visibilityState==='visible')dom()},6000);
    })();
    """;

    public static string ScriptFor(string token) => Js.Replace("__N__", token);

    public const string SelectJs = """
    (function(){try{if(document.getElementById('sp-select'))return;var s=document.createElement('style');s.id='sp-select';
    s.textContent='*{-webkit-user-select:text!important;user-select:text!important;-webkit-touch-callout:default!important}';(document.head||document.documentElement).appendChild(s)}catch(e){}})();
    """;

    public static bool Wanted(string? host) =>
        !string.IsNullOrEmpty(host) && !host.EndsWith("youtube.com", StringComparison.OrdinalIgnoreCase) && !host.EndsWith("youtu.be", StringComparison.OrdinalIgnoreCase);
}

sealed class SniffBridge : Java.Lang.Object
{
    public const string Name = "SurfPlaySniff";
    readonly Action<string> _found;
    readonly string _token;
    readonly Func<string?> _currentPage;
    public SniffBridge(Action<string> found, string token, Func<string?> currentPage) { _found = found; _token = token; _currentPage = currentPage; }

    [JavascriptInterface, Java.Interop.Export("found")]
    public void Found(string? nonce, string? url)
    {
        if (nonce != _token || !BridgeSecurity.IsAllowedPage(_currentPage())) return;
        if (!string.IsNullOrWhiteSpace(url) && url.Length < 2000 && Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) && string.IsNullOrEmpty(u.UserInfo)) _found(url);
    }
}
