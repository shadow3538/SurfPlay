using System.Text.Json;
using Android.Webkit;

namespace SurfPlay;

public sealed class SiteRule
{
    public string? Cookies { get; set; }
    public bool NoScripts { get; set; }
    public bool Fingerprint { get; set; }
    public List<string> Hidden { get; set; } = new();
}

public static class SiteRules
{
    const string Key = "site_rules_v1";
    static readonly object Gate = new();
    static Dictionary<string, SiteRule>? _all;

    static Dictionary<string, SiteRule> All()
    {
        lock (Gate)
        {
            if (_all != null) return _all;
            try { _all = JsonSerializer.Deserialize<Dictionary<string, SiteRule>>(Preferences.Get(Key, "{}")) ?? new(); }
            catch { _all = new(); }
            return _all;
        }
    }

    public static SiteRule Get(string host)
    {
        var key = AdBlock.SiteKey(host);
        lock (Gate) return All().TryGetValue(key, out var r) ? r : new SiteRule();
    }

    public static void Edit(string host, Action<SiteRule> change)
    {
        var key = AdBlock.SiteKey(host);
        if (key.Length == 0) return;
        lock (Gate)
        {
            var all = All();
            if (!all.TryGetValue(key, out var rule)) all[key] = rule = new SiteRule();
            change(rule);

            if (rule.Cookies == null && !rule.NoScripts && !rule.Fingerprint && rule.Hidden.Count == 0) all.Remove(key);
            try { Preferences.Set(Key, JsonSerializer.Serialize(all)); } catch { }
        }
    }

    public static string CookieMode(string host) =>
        Get(host).Cookies ?? (Preferences.Get(PrivacyPolicy.ThirdPartyCookiesKey, false) ? "all" : "third");

    public static void ApplyTo(Android.Webkit.WebView view, string host)
    {
        try
        {
            var rule = Get(host);
            view.Settings.JavaScriptEnabled = !rule.NoScripts;
            var mode = CookieMode(host);
            var cookies = CookieManager.Instance;
            cookies?.SetAcceptCookie(mode != "none");
            cookies?.SetAcceptThirdPartyCookies(view, mode == "all");
        }
        catch { }
    }

    public static string HiddenJs(string host)
    {
        var list = Get(host).Hidden;
        if (list.Count == 0) return "";
        var css = string.Join(",", list) + "{display:none!important}";
        return "(function(){try{var s=document.getElementById('sp-hide');if(!s){s=document.createElement('style');s.id='sp-hide';(document.head||document.documentElement).appendChild(s)}s.textContent=" +
               JsonSerializer.Serialize(css) + "}catch(e){}})();";
    }

    public const string FingerprintJs = """
    (function(){try{if(window.__spFp)return;window.__spFp=1;
    var td=HTMLCanvasElement.prototype.toDataURL;
    HTMLCanvasElement.prototype.toDataURL=function(){try{var c=this.getContext('2d');if(c&&this.width>0&&this.height>0){var d=c.getImageData(0,0,1,1);d.data[0]=(d.data[0]+1)%256;c.putImageData(d,0,0)}}catch(e){}return td.apply(this,arguments)};
    var gi=CanvasRenderingContext2D.prototype.getImageData;
    CanvasRenderingContext2D.prototype.getImageData=function(){var r=gi.apply(this,arguments);try{if(r.data.length>3)r.data[0]=(r.data[0]+1)%256}catch(e){}return r};
    try{Object.defineProperty(navigator,'hardwareConcurrency',{get:function(){return 4}})}catch(e){}
    try{Object.defineProperty(navigator,'deviceMemory',{get:function(){return 4}})}catch(e){}
    try{var ab=AudioBuffer.prototype.getChannelData;AudioBuffer.prototype.getChannelData=function(){var a=ab.apply(this,arguments);if(a.length>0)a[0]+=1e-7;return a}}catch(e){}
    }catch(e){}})();
    """;

    public static string PickerScriptFor(string token) => PickerJs.Replace("__N__", token);
    public const string PickerJs = """
    (function(){if(window.__spPick)return;window.__spPick=1;
    var bar=document.createElement('div');
    bar.style.cssText='position:fixed;left:8px;right:8px;top:8px;z-index:2147483647;background:#1B2638;color:#fff;font:600 14px sans-serif;padding:12px 14px;border-radius:14px;display:flex;justify-content:space-between;align-items:center';
    bar.innerHTML='<span>Tap what you want to hide</span><b id="sp-c" style="padding:4px 10px;border:1px solid #fff;border-radius:10px">Cancel</b>';
    var box=document.createElement('div');
    box.style.cssText='position:fixed;pointer-events:none;border:2px solid #4C8DFF;background:rgba(76,141,255,.18);z-index:2147483646;display:none';
    document.documentElement.appendChild(box);document.documentElement.appendChild(bar);
    function sel(el){
      if(el.id&&document.querySelectorAll('#'+CSS.escape(el.id)).length==1)return '#'+CSS.escape(el.id);
      var p=[];
      while(el&&el.nodeType==1&&el!==document.body){
        var s=el.tagName.toLowerCase();
        if(el.id){p.unshift('#'+CSS.escape(el.id));break}
        var c=(el.className&&typeof el.className=='string')?el.className.trim().split(/\s+/).filter(function(x){return x&&x.length<40&&!/\d{3,}/.test(x)}).slice(0,2):[];
        if(c.length)s+='.'+c.map(CSS.escape).join('.');
        var par=el.parentElement;
        if(par){var sib=[].filter.call(par.children,function(x){return x.tagName==el.tagName});if(sib.length>1)s+=':nth-of-type('+(sib.indexOf(el)+1)+')'}
        p.unshift(s);el=el.parentElement}
      return p.join(' > ')}
    function done(cancel){document.removeEventListener('click',onC,true);document.removeEventListener('touchstart',onT,true);bar.remove();box.remove();window.__spPick=0;if(cancel){try{SurfPlayPick.cancel("__N__")}catch(e){}}}
    function onT(e){var t=e.target;if(bar.contains(t))return;var r=t.getBoundingClientRect();box.style.display='block';box.style.left=r.left+'px';box.style.top=r.top+'px';box.style.width=r.width+'px';box.style.height=r.height+'px'}
    function onC(e){var t=e.target;
      if(bar.contains(t)){if(t.id=='sp-c'){e.preventDefault();e.stopPropagation();done(true)}return}
      e.preventDefault();e.stopPropagation();var s=sel(t);done(false);try{SurfPlayPick.picked("__N__",s)}catch(x){}}
    document.addEventListener('touchstart',onT,true);document.addEventListener('click',onC,true)})();
    """;
}

sealed class PickBridge : Java.Lang.Object
{
    public const string Name = "SurfPlayPick";
    readonly Action<string, string> _picked;
    readonly Action _cancel;
    readonly Func<string?> _token;
    readonly Func<string?> _currentPage;
    public PickBridge(Action<string, string> picked, Action cancel, Func<string?> token, Func<string?> currentPage) { _picked = picked; _cancel = cancel; _token = token; _currentPage = currentPage; }

    [JavascriptInterface, Java.Interop.Export("picked")]
    public void Picked(string? nonce, string? selector)
    {
        var active = _token();
        if (active == null || nonce != active || !BridgeSecurity.IsAllowedPage(_currentPage())) return;
        if (!string.IsNullOrWhiteSpace(selector) && selector.Length < 400) _picked(active, selector);
    }

    [JavascriptInterface, Java.Interop.Export("cancel")]
    public void Cancel(string? nonce)
    {
        var active = _token();
        if (active != null && nonce == active && BridgeSecurity.IsAllowedPage(_currentPage())) _cancel();
    }
}
