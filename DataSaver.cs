namespace SurfPlay;

public static class DataSaver
{
    public const string ModeKey = "datasaver_mode";
    public const string BlockImagesKey = "datasaver_block_images";

    public enum Mode { Off = 0, MobileDataOnly = 1, Always = 2 }

    public static Mode Current => (Mode)Math.Clamp(Preferences.Get(ModeKey, (int)Mode.MobileDataOnly), 0, 2);

    public static bool Active => Current switch
    {
        Mode.Always => true,
        Mode.MobileDataOnly => !NetworkManager.IsWifi,
        _ => false
    };

    public static bool BlockImages => Active && Preferences.Get(BlockImagesKey, false);

    public static void Apply(Android.Webkit.WebView webView)
    {
        try { webView.Settings.LoadsImagesAutomatically = !BlockImages; }
        catch {   }
    }

    public const string PageJs =
        "(function(){try{" +
        "if(window.__mtDataSaver)return;window.__mtDataSaver=1;" +
        "if(/(^|\\.)(youtube\\.com|youtu\\.be|googlevideo\\.com)$/.test(location.hostname))return;" +
        "try{var c=navigator.connection;if(c){Object.defineProperty(c,'saveData',{get:function(){return true},configurable:true});}}catch(e){}" +
        "function fix(n){if(!n||n.nodeType!==1)return;var t=n.tagName;" +
        "if(t==='VIDEO'||t==='AUDIO'){if(!n.autoplay&&n.paused)n.preload='none';}" +
        "else if(t==='IMG'||t==='IFRAME'){if(!n.getAttribute('loading'))n.setAttribute('loading','lazy');}" +
        "if(n.querySelectorAll){var l=n.querySelectorAll('video,audio,img,iframe');for(var i=0;i<l.length;i++)fix(l[i]);}}" +
        "new MutationObserver(function(ms){for(var i=0;i<ms.length;i++){var a=ms[i].addedNodes;for(var j=0;j<a.length;j++)fix(a[j]);}})" +
        ".observe(document,{childList:true,subtree:true});" +
        "document.addEventListener('DOMContentLoaded',function(){fix(document.documentElement);});" +
        "}catch(e){}})();";
}
