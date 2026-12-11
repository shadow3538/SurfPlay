namespace SurfPlay;

// Desktop site: desktop user agent + wide viewport + the page's viewport meta forced to 1280 px.
public partial class BrowserPage
{
    // WebView settings as they were before desktop mode, so turning it off restores them.
    sealed class MobileView
    {
        public bool Wide, Overview, Zoom, ZoomButtons;
        public AndroidX.WebKit.IScriptHandler? Script;
    }

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Android.Webkit.WebView, MobileView> _mobileViews = new();

    const string DesktopViewportJs = """
        (function(){
        if(window.top!==window||window.__spDesktop)return;window.__spDesktop=1;
        try{
          Object.defineProperty(Navigator.prototype,'platform',{get:function(){return 'Linux x86_64';},configurable:true});
          Object.defineProperty(Navigator.prototype,'maxTouchPoints',{get:function(){return 0;},configurable:true});
        }catch(e){}
        var wide='width=1280';
        function fix(m){
          if(m&&m.tagName==='META'&&(m.getAttribute('name')||'').toLowerCase()==='viewport'&&m.getAttribute('content')!==wide)
            m.setAttribute('content',wide);
        }
        function all(){var l=document.getElementsByTagName('meta');for(var i=0;i<l.length;i++)fix(l[i]);return l;}
        var early=new MutationObserver(function(ms){
          for(var i=0;i<ms.length;i++){var a=ms[i].addedNodes;for(var j=0;j<a.length;j++)fix(a[j]);}
        });
        early.observe(document,{childList:true,subtree:true});
        function ready(){
          early.disconnect();all();
          var h=document.head;if(!h)return;
          if(!h.querySelector('meta[name="viewport" i]')){var m=document.createElement('meta');m.name='viewport';m.content=wide;h.appendChild(m);}
          // Single-page sites may rewrite it later; watching only <head> is cheap.
          new MutationObserver(all).observe(h,{childList:true,subtree:true,attributes:true,attributeFilter:['content']});
        }
        if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',ready);else ready();
        })();
        """;

    void ApplyDesktopMode(TabState tab, Android.Webkit.WebView wv)
    {
        var s = wv.Settings;
        s.UserAgentString = tab.DesktopMode ? DesktopUserAgent(tab.DefaultUserAgent) : tab.DefaultUserAgent;

        var saved = _mobileViews.TryGetValue(wv, out var mobile);
        if (!tab.DesktopMode)
        {
            if (!saved) return; // this WebView was never switched to desktop
            s.UseWideViewPort = mobile!.Wide;
            s.LoadWithOverviewMode = mobile.Overview;
            s.BuiltInZoomControls = mobile.Zoom;
            s.DisplayZoomControls = mobile.ZoomButtons;
            try { mobile.Script?.Remove(); } catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Desktop", "remove script: " + ex.Message); }
            _mobileViews.Remove(wv);
            return;
        }
        if (saved) return;

        mobile = new MobileView
        {
            Wide = s.UseWideViewPort, Overview = s.LoadWithOverviewMode,
            Zoom = s.BuiltInZoomControls, ZoomButtons = s.DisplayZoomControls
        };
        s.UseWideViewPort = true;
        s.LoadWithOverviewMode = true;
        s.SetSupportZoom(true);
        s.BuiltInZoomControls = true;
        s.DisplayZoomControls = false;
        try { mobile.Script = AndroidX.WebKit.WebViewCompat.AddDocumentStartJavaScript(wv, DesktopViewportJs, new HashSet<string> { "*" }); }
        catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Desktop", "viewport script: " + ex.Message); }
        _mobileViews.Add(wv, mobile);
    }
}
