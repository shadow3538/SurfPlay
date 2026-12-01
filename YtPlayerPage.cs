using Microsoft.Maui.Layouts;
using Label = Microsoft.Maui.Controls.Label;
using Button = Microsoft.Maui.Controls.Button;
using Android.Content;
using Android.Content.PM;
using Android.Views;
using AndroidX.Media3.ExoPlayer;
using View = Microsoft.Maui.Controls.View;
using AndroidX.Media3.Common;
using AndroidX.Media3.DataSource;
using AndroidX.Media3.DataSource.Cache;
using AndroidX.Media3.ExoPlayer.Source;
using AndroidX.Media3.ExoPlayer.Hls;
using YoutubeExplode.Videos.Streams;

namespace SurfPlay;

public class YtPlayerPage : ContentPage
{
    const string Ua = "Mozilla/5.0 (Linux; Android 11) AppleWebKit/537.36 Chrome/120 Mobile Safari/537.36";
    static YtPlayerPage? _activePage;
    public static bool IsCurrentPipTarget => _activePage is { _closed: false } page && App.Tabs?.Navigation.ModalStack.Contains(page) == true;
    bool _minimized;
    readonly PlayerSurface _s = new();
    readonly Label _title = new() { TextColor = Colors.White, FontSize = 14, FontAttributes = FontAttributes.Bold, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation, Margin = new Thickness(12, 6) };
    readonly Label _status = new() { TextColor = Colors.White, FontSize = 12, HorizontalOptions = LayoutOptions.Center };
    readonly Button _auto;
    readonly Button _loop;
    readonly IconButton _fullscreen, _exitFs;
    readonly View _topBar, _bottomBar;
    const string LoopKey = "loop_one";
    readonly List<Hit> _list;
    int _i, _seq;
    bool _started, _closed, _loading;
    readonly bool _single;
    Task<bool>? _recTask; string? _recFor;
    StreamManifest? _man;
    List<int> _hs = new();
    long _startMs;
    DateTime _lastAutoSwitch = DateTime.MinValue;
    int _healthyBufferTicks;
    int _currentHeight;
    DateTime _playStartedUtc = DateTime.MinValue;
    static List<Hit>? _lastList;
    IDispatcherTimer? _timer;
    bool _fullscreenActive;
    bool _pipActive;
    bool _attachExistingPlayback;
    bool _lastWifiState;
    bool _pendingNetworkQualityUpdate;
    ScreenOrientation _previousOrientation = ScreenOrientation.Unspecified;

    static string AutoText() => AutoPlay.Enabled ? "🔁 Auto ✓" : "🔁 Auto";

    static string LoopText() => Preferences.Get(LoopKey, false) ? "↻ Loop ✓" : "↻ Loop";

    static Button Btn(string t) => new()
    {
        Text = t, BackgroundColor = Color.FromArgb("#332E4058"), TextColor = Colors.White,
        FontSize = 14, FontAttributes = FontAttributes.Bold, Padding = new Thickness(9, 0),
        HeightRequest = 38, MinimumWidthRequest = 38, CornerRadius = 19,
        BorderWidth = 1, BorderColor = Color.FromArgb("#44FFFFFF")
    };

    static IconButton IBtn(string icon) => new(icon, 20, 40, Colors.White, background: Color.FromArgb("#332E4058"));

    YtPlayerPage(List<Hit> list, int start, bool attachExistingPlayback = false)
    {
        _list = list; _i = Math.Clamp(start, 0, Math.Max(0, list.Count - 1));
        _single = list.Count == 1;
        if (!attachExistingPlayback) _lastList = list;
        _attachExistingPlayback = attachExistingPlayback;
        BackgroundColor = Colors.Black;
        var close = IBtn("chevron-down");
        close.Clicked += async (_, _) => await MinimizeAsync();
        var gear = IBtn("sliders");
        gear.Clicked += async (_, _) => await Gear();
        var pip = IBtn("pip");
        pip.Clicked += (_, _) => EnterPip();
        var dl = IBtn("download");
        dl.Clicked += async (_, _) => { await FluentMotion.PressAsync(dl, 0.90); var h = _list[_i]; await DownloadSheet.Show(h.Id, h.Title); };
        _auto = Btn(AutoText());
        _auto.Clicked += (_, _) => { AutoPlay.Enabled = !AutoPlay.Enabled; _auto.Text = AutoText(); };
        _fullscreen = IBtn("fullscreen");
        _fullscreen.Clicked += (_, _) => ToggleFullscreen();
        _loop = Btn(LoopText());
        _loop.Clicked += (_, _) =>
        {
            Preferences.Set(LoopKey, !Preferences.Get(LoopKey, false));
            _loop.Text = LoopText();
            ApplyLoop();
            AppToast.Show(Preferences.Get(LoopKey, false) ? "Loop on: this video repeats." : "Loop off.", ToastKind.Info);
        };
        var prev = IBtn("skip-prev"); prev.Clicked += async (_, _) => await Step(-1);
        var next = IBtn("skip-next"); next.Clicked += async (_, _) => await Step(1);

        var top = new Grid { Padding = new Thickness(10, 8), ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        top.Add(close, 0, 0);
        var actions = new FlexLayout
        {
            Direction = FlexDirection.Row, Wrap = FlexWrap.Wrap,
            JustifyContent = FlexJustify.End, AlignItems = FlexAlignItems.Center,
            HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center
        };
        foreach (var control in new View[] { _loop, _auto, _fullscreen, pip, dl, gear })
        {
            control.Margin = new Thickness(2);
            actions.Children.Add(control);
        }
        top.Add(actions, 2, 0);
        var bottom = new VerticalStackLayout
        {
            Spacing = 7, Padding = new Thickness(0, 8, 0, 22),
            Children = { _title, new HorizontalStackLayout { Spacing = 24, HorizontalOptions = LayoutOptions.Center, Children = { prev, _status, next } } }
        };
        var root = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) }, BackgroundColor = Colors.Black, Padding = new Thickness(0, 4) };
        root.Add(top, 0, 0);
        root.Add(_s, 0, 1);
        root.Add(bottom, 0, 2);
        _topBar = top; _bottomBar = bottom;

        _exitFs = new IconButton("fullscreen-exit", 20, 44, Colors.White, background: Color.FromArgb("#66000000")) { HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, 12, 16, 0), IsVisible = false };
        _exitFs.Clicked += (_, _) => RestoreFullscreen();
        Grid.SetRowSpan(_exitFs, 3);
        root.Add(_exitFs);
        Content = root;
        Application.Current!.ModalPopped += OnPopped;
        _activePage = this;
    }

    static void Trace(string m) => Android.Util.Log.Info("SurfPlay.Nav", m);

    public static async Task Open(List<Hit> list, int start, long startMs = 0)
    {
        var old = _activePage;
        if (old != null)
        {
            var nav = App.Tabs!.Navigation;
            var onStack = nav.ModalStack.Contains(old);
            old.Retire();
            if (onStack) { try { await nav.PopModalAsync(false); } catch { } }
        }
        var page = new YtPlayerPage(list, start) { _startMs = startMs };
        _activePage = page;
        Trace("Open new page");
        PlaybackState.Set(PlayState.Full, "open");
        await App.Tabs!.Navigation.PushModalAsync(page, false);
    }

    void Retire()
    {
        _closed = true; _minimized = false;
        _seq++;
        try { Application.Current!.ModalPopped -= OnPopped; } catch { }
        NetworkManager.WifiStateChanged -= OnPlaybackNetworkChanged;
        _timer?.Stop();
        _s.Suspended = true;
        PlayerManager.Detach(_s);
        if (_activePage == this) _activePage = null;
    }

    public static async Task<bool> RestoreFloatingAsync()
    {
        if (_activePage == null || !_activePage._minimized) return false;
        await _activePage.RestoreFromFloatingAsync();
        return true;
    }

    public async Task MinimizeAsync()
    {
        if (_closed || _minimized || App.Tabs == null) return;
        Trace("Minimize to background audio");
        if (!PlaybackState.Set(PlayState.Floating, "minimize-audio")) return;
        _minimized = true;
        _s.Suspended = true;
        RestoreFullscreen();
        _timer?.Stop();
        Yt.PlaybackNeeds = false;
        PlayerManager.Detach(_s);

        PlaybackService.SetVideo(false);
        try { await App.Tabs.Navigation.PopModalAsync(false); }
        catch
        {
            _minimized = false;
            _s.Suspended = false;
            PlaybackState.Set(PlayState.Full, "minimize-audio-failed");
            PlaybackService.SetVideo(PlaybackService.AppVisible);
            PlayerManager.Attach(_s);
            _timer?.Start();
        }
    }

    public async Task RestoreFromFloatingAsync()
    {
        if (_closed || !_minimized || App.Tabs == null) return;
        Trace("Restore player from background audio");
        if (!PlaybackState.Set(PlayState.Full, "restore-player")) return;
        _minimized = false;
        try
        {
            await App.Tabs.Navigation.PushModalAsync(this, false);
            _s.Suspended = false;
            PlaybackService.SetVideo(PlaybackService.AppVisible);
            _timer?.Start();
            await Task.Delay(80);
            PlayerManager.Attach(_s);
        }
        catch
        {
            PlaybackState.Set(PlayState.Floating, "restore-player-failed");
            _minimized = true;
            _s.Suspended = true;
            PlaybackService.SetVideo(false);
        }
    }

    void CleanupPlayback()
    {
        Application.Current!.ModalPopped -= OnPopped;
        NetworkManager.WifiStateChanged -= OnPlaybackNetworkChanged;
        PlaybackState.Set(PlayState.Stopped, "cleanup");
        PlaybackService.IsLive = false;
        if (_activePage == this) _lastList = null;
        _seq++;
        _timer?.Stop();
        Yt.PlaybackNeeds = false;
        PlayerManager.EndNativeSession(stopPlayback: true);
        PlayerManager.Detach(_s);
        if (_activePage == this) _activePage = null;
    }

    public static async Task<bool> OpenCurrentPlaybackAsync()
    {
        if (await RestoreFloatingAsync()) return true;
        var item = PlaybackService.Player?.CurrentMediaItem;
        var mediaId = item?.MediaId ?? string.Empty;
        if (!mediaId.StartsWith("yt:", StringComparison.Ordinal) || App.Tabs == null) return false;

        if (_activePage is { _closed: false } live && App.Tabs.Navigation.ModalStack.Contains(live)) return true;
        _activePage?.Retire();
        var id = mediaId[3..];
        var title = item?.MediaMetadata?.Title?.ToString();
        if (string.IsNullOrWhiteSpace(title)) title = "Now playing";
        var known = _lastList?.FindIndex(x => x.Id == id) ?? -1;
        var hit = new Hit(id, title, "", $"https://i.ytimg.com/vi/{id}/mqdefault.jpg", "");
        var page = known >= 0 ? new YtPlayerPage(_lastList!, known, true) : new YtPlayerPage(new List<Hit> { hit }, 0, true);
        _activePage = page;
        PlaybackState.Set(PlayState.Full, "notification-attach");
        await App.Tabs.Navigation.PushModalAsync(page, false);
        return true;
    }

    void OnPopped(object? s, ModalPoppedEventArgs e)
    {
        if (e.Modal != this) return;
        Trace("OnPopped minimized=" + _minimized);
        if (_minimized) return;
        RestoreFullscreen();
        _closed = true;
        try { if (PlaybackService.Player is { } pl) pl.RepeatMode = 0; } catch { }
        CleanupPlayback();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_started) return;
        _started = true;
        var ctx = Platform.AppContext;
        if (PlaybackService.Player == null)
        {
            ctx.StartService(new Intent(ctx, typeof(PlaybackService)));
            for (int i = 0; i < 60 && PlaybackService.Player == null; i++) await Task.Delay(50);
        }
        _lastWifiState = NetworkManager.IsWifi;
        NetworkManager.WifiStateChanged += OnPlaybackNetworkChanged;
        PlaybackService.Next = () => MainThread.BeginInvokeOnMainThread(async () => await Step(1));
        PlaybackService.Prev = () => MainThread.BeginInvokeOnMainThread(async () => await Step(-1));

        PlaybackService.OnEnded = () => MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (_closed) return;
            if (_i + 1 < _list.Count) { await Step(1); return; }

            if (await AppendRecommendationAsync() && !_closed && _i + 1 < _list.Count) await Step(1);
        });
        PlaybackService.OnNearEnd = () =>
        {
            try
            {
                if (_closed) return;
                if (_i + 1 < _list.Count) _ = Yt.Man(_list[_i + 1].Id);
                else if (_single) _ = Task.Run(async () => { if (await AppendRecommendationAsync() && !_closed && _i + 1 < _list.Count) _ = Yt.Man(_list[_i + 1].Id); });
            }
            catch { }
        };
        _timer = Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) =>
        {
            var p = PlaybackService.Player;
            if (p == null || _closed) return;
            if (_loading) { Yt.PlaybackNeeds = true; return; }
            if (!PlaybackService.AppVisible) return;

            if (NetworkManager.IsWifi != _lastWifiState) OnPlaybackNetworkChanged(NetworkManager.IsWifi);

            var bufferedMs = Math.Max(0, p.BufferedPosition - p.CurrentPosition);
            Yt.PlaybackNeeds = p.PlayWhenReady &&
                (p.PlaybackState == 2 || bufferedMs < PlaybackService.TargetBufferMs / 2);
            AutoQualityTick(p, bufferedMs);
        };
        _timer.Start();
        if (_attachExistingPlayback)
        {
            ApplyLoop();
            var player = PlaybackService.Player;
            if (player?.CurrentMediaItem != null)
            {
                _title.Text = _list[_i].Title;
                _currentHeight = PlaybackService.CurrentQualityHeight;
                _status.Text = _currentHeight > 0 ? $"Playing · {_currentHeight}p" : "Playing";
                PlayerManager.Attach(_s);
                _ = LoadManifestForControls(_list[_i].Id);
                return;
            }
        }
        await Load(_i);
    }

    async Task LoadManifestForControls(string id)
    {
        try
        {
            var manifest = await Yt.Man(id);
            if (_closed || !_attachExistingPlayback) return;
            _man = manifest;
            _hs = Pick.Heights(manifest);
            if (_pendingNetworkQualityUpdate)
            {
                _pendingNetworkQualityUpdate = false;
                OnPlaybackNetworkChanged(NetworkManager.IsWifi);
            }
        }
        catch {   }
    }

    Task<bool> AppendRecommendationAsync()
    {
        if (!_single || _closed || _i >= _list.Count) return Task.FromResult(false);
        var cur = _list[_i].Id;
        if (_recFor == cur && _recTask != null) return _recTask;
        _recFor = cur;
        return _recTask = Task.Run(async () =>
        {
            try
            {
                var next = await YtNext.ResolveAsync(cur, null, null);
                if (string.IsNullOrEmpty(next) || next == cur || _closed) return false;
                var title = await YtNext.TitleAsync(next);
                return await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    if (_closed || _i >= _list.Count || _list[_i].Id != cur) return false;
                    if (_i + 1 < _list.Count) return true;
                    _list.Add(new Hit(next, title, "", $"https://i.ytimg.com/vi/{next}/mqdefault.jpg", ""));
                    return true;
                });
            }
            catch (Exception ex) { Android.Util.Log.Warn("SurfPlay.Autoplay", ex.GetType().Name); return false; }
        });
    }

    async Task Step(int d)
    {
        var n = _i + d;
        if (n < 0 || n >= _list.Count || _closed) return;
        await Load(n);
    }

    async Task Load(int i)
    {
        var my = ++_seq;
        _i = i; _loading = true;
        var h = _list[i];
        Yt.PlaybackNeeds = true;
        _title.Text = h.Title;
        _status.Text = "Loading...";
        PlaybackService.Player?.Stop();
        try
        {
            PlaybackService.IsLive = false;
            StreamManifest man;
            try { man = await Yt.Man(h.Id); }
            catch
            {
                var liveUrl = await TryLiveUrl(h.Id);
                if (_closed || my != _seq) return;
                if (liveUrl == null) throw;
                PlayLive(liveUrl);
                return;
            }
            if (_closed || my != _seq) return;
            _man = man;
            _hs = Pick.Heights(man);
            var audioOnlyRequested = Preferences.Get("audio_only", false);
            if (audioOnlyRequested)
            {
                var audioTarget = NetworkManager.IsWifi ? 128_000L : 96_000L;
                var audio = Pick.Audios(man)
                    .OrderBy(x => Math.Abs(x.Bitrate.BitsPerSecond - audioTarget))
                    .FirstOrDefault();
                if (audio != null)
                {
                    PlayAudio(audio, _startMs);
                    _startMs = 0;
                    return;
                }
            }

            if (_hs.Count == 0) throw new Exception("No compatible video stream is available.");
            var pref = QualityPolicy.PreferredHeight();
            var sel = QualityPolicy.SelectStartHeight(_hs);
            if (sel == 0) throw new Exception($"No stream at {pref}p or lower is available. Choose a lower quality in Settings.");
            Play(sel, _startMs);
            if (audioOnlyRequested) _status.Text = $"Audio-only unavailable · {sel}p";
            _startMs = 0;
        }
        catch (Exception ex) { if (!_closed && my == _seq) _status.Text = "Playback failed: " + ex.Message; }
        finally
        {
            if (my == _seq)
            {
                _loading = false;
                if (_pendingNetworkQualityUpdate)
                {
                    _pendingNetworkQualityUpdate = false;
                    OnPlaybackNetworkChanged(NetworkManager.IsWifi);
                }
            }
        }
    }

    void OnPlaybackNetworkChanged(bool wifi)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_closed || wifi == _lastWifiState) return;
            if (_loading || _man == null || _hs.Count == 0)
            {
                _pendingNetworkQualityUpdate = true;
                return;
            }
            _lastWifiState = wifi;
            if (PlaybackService.AudioOnly)
            {
                _status.Text = wifi ? "Wi-Fi connected · audio only" : "Mobile data · audio only";
                return;
            }

            var cap = QualityPolicy.StartCap(wifi);
            var target = _hs.Where(h => h <= cap).DefaultIfEmpty(_hs.Min()).Max();
            if (target <= 0 || target == _currentHeight) return;
            var position = Math.Max(0, PlaybackService.Player?.CurrentPosition ?? 0);
            _status.Text = wifi
                ? (QualityPolicy.WifiAuto ? $"Wi-Fi Auto · switching to {target}p" : $"Wi-Fi manual · {target}p")
                : $"Mobile data limit · switching to {target}p";
            Play(target, position);
        });
    }

    void AutoQualityTick(IExoPlayer p, long bufferedMs)
    {
        if (!NetworkManager.IsWifi || !QualityPolicy.WifiAuto || _loading || _man == null || _hs.Count == 0 || _currentHeight <= 0) return;

        if (DateTime.UtcNow - _playStartedUtc < TimeSpan.FromSeconds(12)) return;
        var next = QualityPolicy.ChooseAdaptiveHeight(_hs, _currentHeight, bufferedMs, p.PlaybackState);
        if (next == _currentHeight) { if (bufferedMs >= 32_000 && p.PlaybackState == 3) _healthyBufferTicks++; else _healthyBufferTicks = 0; return; }

        var downgrade = next < _currentHeight;
        if (!downgrade && _healthyBufferTicks < 8) { _healthyBufferTicks++; return; }
        if (DateTime.UtcNow - _lastAutoSwitch < TimeSpan.FromSeconds(QualityPolicy.AutoCooldownSeconds)) return;
        _lastAutoSwitch = DateTime.UtcNow; _healthyBufferTicks = 0;
        QualityPolicy.LastAutoHeight = next;
        var position = Math.Max(0, p.CurrentPosition);
        _status.Text = $"Auto quality · switching to {next}p";
        Play(next, position);
    }

    static void ApplyLoop()
    {
        try { if (PlaybackService.Player is { } pl) pl.RepeatMode = Preferences.Get(LoopKey, false) && !PlaybackService.IsLive ? 1 : 0; } catch { }
    }

    void Play(int h, long pos)
    {
        var p = PlaybackService.Player;
        if (p == null || _man == null) return;
        var o = Pick.Get(_man, h);
        _currentHeight = h;
        _playStartedUtc = DateTime.UtcNow;
        PlaybackService.IsLive = false;
        if (NetworkManager.IsWifi && QualityPolicy.WifiAuto) QualityPolicy.LastAutoHeight = o.H;
        PlayerManager.BeginNativeSession("yt:" + _list[_i].Id);
        var f = new ProgressiveMediaSource.Factory(VideoStreamCache.Factory(Ua));
        var meta = new MediaMetadata.Builder().SetTitle(_list[_i].Title)!.Build();
        var vi = new MediaItem.Builder().SetUri(o.V.Url)!.SetMediaId("yt:" + _list[_i].Id)!.SetCustomCacheKey(VideoStreamCache.Key("yt:" + _list[_i].Id, "v" + h))!.SetMediaMetadata(meta)!.Build();
        var vs = f.CreateMediaSource(vi)
            ?? throw new InvalidOperationException("Video media source could not be created.");
        if (o.A == null) p.SetMediaSource(vs, pos);
        else
        {
            var audioItem = new MediaItem.Builder().SetUri(o.A.Url)!.SetCustomCacheKey(VideoStreamCache.Key("yt:" + _list[_i].Id, "a" + o.A.Bitrate.BitsPerSecond))!.Build()
                ?? throw new InvalidOperationException("Audio media item could not be created.");
            var audioSource = f.CreateMediaSource(audioItem) ?? throw new InvalidOperationException("Audio source could not be created.");
            p.SetMediaSource(new MergingMediaSource(vs, audioSource), pos);
        }
        p.Prepare();
        p.PlayWhenReady = true;
        ApplyLoop();
        PlaybackService.SetAudioOnly(false);
        PlaybackService.CurrentQualityHeight = o.H;
        _status.Text = NetworkManager.IsWifi && QualityPolicy.WifiAuto ? $"Auto · {o.H}p" : $"Manual · {o.H}p";
        if (!_minimized) PlayerManager.Attach(_s);
    }

    static async Task<string?> TryLiveUrl(string id)
    {
        try
        {
            var t = Yt.C.Videos.Streams.GetHttpLiveStreamUrlAsync(id).AsTask();
            if (await Task.WhenAny(t, Task.Delay(8000)) == t) return await t;
        }
        catch { }
        return null;
    }

    void PlayLive(string url)
    {
        var p = PlaybackService.Player;
        if (p == null) return;
        _man = null; _hs = new(); _currentHeight = 0;
        PlaybackService.IsLive = true;
        PlayerManager.BeginNativeSession("yt:" + _list[_i].Id);
        var upstream = new DefaultHttpDataSource.Factory().SetUserAgent(Ua)!;
        var meta = new MediaMetadata.Builder().SetTitle(_list[_i].Title)!.Build();
        var item = new MediaItem.Builder().SetUri(url)!.SetMediaId("yt:" + _list[_i].Id)!.SetMediaMetadata(meta)!.Build();
        var source = new HlsMediaSource.Factory(upstream).CreateMediaSource(item)
            ?? throw new InvalidOperationException("Live media source could not be created.");
        p.SetMediaSource(source);
        p.Prepare();
        p.PlayWhenReady = true;
        ApplyLoop();
        PlaybackService.SetAudioOnly(false);
        PlaybackService.CurrentQualityHeight = 0;
        _status.Text = "🔴 LIVE";
        if (!_minimized) PlayerManager.Attach(_s);
        LiveUi.Apply(_s.Native);
    }

    void PlayAudio(AudioOnlyStreamInfo audio, long pos)
    {
        var p = PlaybackService.Player;
        if (p == null) return;
        _playStartedUtc = DateTime.UtcNow;
        PlaybackService.IsLive = false;
        PlayerManager.BeginNativeSession("yt:" + _list[_i].Id);
        var meta = new MediaMetadata.Builder().SetTitle(_list[_i].Title)!.Build();
        var item = new MediaItem.Builder().SetUri(audio.Url)!.SetMediaId("yt:" + _list[_i].Id)!.SetCustomCacheKey(VideoStreamCache.Key("yt:" + _list[_i].Id, "a" + audio.Bitrate.BitsPerSecond))!.SetMediaMetadata(meta)!.Build();
        var factory = new ProgressiveMediaSource.Factory(VideoStreamCache.Factory(Ua));
        var source = factory.CreateMediaSource(item)
            ?? throw new InvalidOperationException("Audio media source could not be created.");
        p.SetMediaSource(source, Math.Max(0, pos));
        p.Prepare();
        p.PlayWhenReady = true;
        ApplyLoop();
        PlaybackService.SetAudioOnly(true);
        PlaybackService.CurrentQualityHeight = 0;
        _status.Text = $"Audio-only · {(audio.Bitrate.BitsPerSecond / 1000.0):0} kbps";
        if (!_minimized) PlayerManager.Attach(_s);
    }

    async Task Gear()
    {
        var audioOnly = Preferences.Get("audio_only", false);
        var choices = new[] { "📺 Quality", "⏩ Speed", audioOnly ? "🎧 Turn video on" : "🎧 Audio-only" };
        var k = await Sheet.Pick(this, "Player", choices);
        var p = PlaybackService.Player;
        if (k == 0)
        {
            if (PlaybackService.IsLive) { await PremiumDialog.InfoAsync(this, "Live stream", "Live streams adapt their quality automatically."); return; }
            if (_man == null || _hs.Count == 0) return;
            var cap = QualityPolicy.PreferredHeight();
            var allowed = _hs.Where(x => x <= cap).OrderByDescending(x => x).ToList();
            if (allowed.Count == 0) { await PremiumDialog.InfoAsync(this, "Quality unavailable", $"No stream at {cap}p or lower is available."); return; }
            var i = await Sheet.Pick(this, "Quality", allowed.Select(x => x + "p").ToList());
            if (i >= 0)
            {
                var autoWasOn = NetworkManager.IsWifi && QualityPolicy.WifiAuto;
                QualityPolicy.SetManualHeightForCurrentNetwork(allowed[i]);
                QualityPolicy.LastAutoHeight = 0;
                if (autoWasOn) AppToast.Show("Wi-Fi Auto turned off: " + allowed[i] + "p stays fixed.", ToastKind.Info);
                Play(allowed[i], p?.CurrentPosition ?? 0);
                _status.Text = $"Manual quality · {allowed[i]}p";
            }
        }
        else if (k == 1)
        {
            var sp = new[] { 0.75f, 1f, 1.25f, 1.5f, 2f };
            var i = await Sheet.Pick(this, "Speed", sp.Select(x => x + "x").ToList());
            if (i >= 0) p?.SetPlaybackSpeed(sp[i]);
        }
        else if (k == 2 && _man != null)
        {
            var position = p?.CurrentPosition ?? 0;
            Preferences.Set("audio_only", !audioOnly);
            await LoadAtCurrentPosition(position);
        }
    }

    async Task LoadAtCurrentPosition(long position)
    {
        _startMs = Math.Max(0, position);
        await Load(_i);
    }

    Android.App.PictureInPictureParams BuildPipParams(bool autoEnter)
    {
        var builder = new Android.App.PictureInPictureParams.Builder();
        var ratio = 16d / 9d;
        try
        {
            var player = PlaybackService.Player;
            var size = player?.GetType().GetProperty("VideoSize")?.GetValue(player);
            if (size != null)
            {
                var width = Convert.ToInt32(size.GetType().GetProperty("Width")?.GetValue(size) ?? 0);
                var height = Convert.ToInt32(size.GetType().GetProperty("Height")?.GetValue(size) ?? 0);
                var pixelRatio = Convert.ToDouble(size.GetType().GetProperty("PixelWidthHeightRatio")?.GetValue(size) ?? 1d);
                if (width > 0 && height > 0 && pixelRatio > 0) ratio = width * pixelRatio / height;
            }
        }
        catch { }
        ratio = Math.Clamp(ratio, 1d / 2.39d, 2.39d);
        builder.SetAspectRatio(new Android.Util.Rational((int)Math.Round(ratio * 1000), 1000));
        try
        {
            var rect = new Android.Graphics.Rect();
            if (_s.Native?.GetGlobalVisibleRect(rect) == true && rect.Width() > 0 && rect.Height() > 0)
                builder.SetSourceRectHint(rect);
        }
        catch { }
        if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.S)
        {
            builder.SetSeamlessResizeEnabled(true);
            builder.SetAutoEnterEnabled(autoEnter);
        }
        return builder.Build()!;
    }

    void EnterPip()
    {
        var activity = Platform.CurrentActivity;
        if (activity == null || Android.OS.Build.VERSION.SdkInt < Android.OS.BuildVersionCodes.O ||
            !activity.PackageManager!.HasSystemFeature(PackageManager.FeaturePictureInPicture))
        {
            AppToast.Show("Picture in picture is not available on this phone", ToastKind.Warning);
            return;
        }
        try
        {
            _s.Native?.HideController();
            var parameters = BuildPipParams(true);
            activity.SetPictureInPictureParams(parameters);
            activity.EnterPictureInPictureMode(parameters);
        }
        catch { AppToast.Show("Could not start picture in picture", ToastKind.Warning); }
    }

    public static bool TryEnterPipOnLeave()
    {
        var page = _activePage;
        var player = PlaybackService.Player;
        if (page == null || page._closed || page._minimized || page._pipActive || player == null ||
            !player.PlayWhenReady || App.Tabs?.Navigation.ModalStack.Contains(page) != true ||
            Android.OS.Build.VERSION.SdkInt < Android.OS.BuildVersionCodes.O) return false;
        try
        {
            var activity = Platform.CurrentActivity;
            if (activity == null || !activity.PackageManager!.HasSystemFeature(PackageManager.FeaturePictureInPicture)) return false;
            page._s.Native?.HideController();
            var parameters = page.BuildPipParams(true);
            activity.SetPictureInPictureParams(parameters);
            return activity.EnterPictureInPictureMode(parameters);
        }
        catch { return false; }
    }

    public static void OnPipChanged(bool inPip)
    {
        var page = _activePage;
        if (page == null) return;
        page._pipActive = inPip;
        if (inPip)
        {
            // The app lifecycle may have disabled video tracks during the PiP transition.
            PlaybackService.AppVisible = true;
            PlaybackService.SetVideo(true);
            page._s.Native?.Player?.Play();
        }
        page._topBar.IsVisible = !inPip && !page._fullscreenActive;
        page._bottomBar.IsVisible = !inPip && !page._fullscreenActive;
        page._exitFs.IsVisible = !inPip && page._fullscreenActive;
        if (inPip) page._s.Native?.HideController();
    }

    void ToggleFullscreen()
    {
        if (_fullscreenActive) { RestoreFullscreen(); return; }
        var activity = Platform.CurrentActivity;
        var window = activity?.Window;
        var decor = window?.DecorView;
        if (activity == null || window == null || decor == null) return;

        _previousOrientation = activity.RequestedOrientation;
        activity.RequestedOrientation = ScreenOrientation.SensorLandscape;
        try
        {
            var c = AndroidX.Core.View.WindowCompat.GetInsetsController(window, decor);
            if (c != null)
            {
                c.SystemBarsBehavior = AndroidX.Core.View.WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
                c.Hide(AndroidX.Core.View.WindowInsetsCompat.Type.SystemBars());
            }
        }
        catch { }

        _topBar.IsVisible = false;
        _bottomBar.IsVisible = false;
        _exitFs.IsVisible = true;
        _fullscreenActive = true;
        _fullscreen.SetIcon("fullscreen-exit");
    }

    void RestoreFullscreen()
    {
        if (!_fullscreenActive) return;
        var activity = Platform.CurrentActivity;
        var decor = activity?.Window?.DecorView;
        if (activity != null) activity.RequestedOrientation = _previousOrientation;
        try
        {
            if (activity?.Window is { } window && decor != null)
                AndroidX.Core.View.WindowCompat.GetInsetsController(window, decor)?.Show(AndroidX.Core.View.WindowInsetsCompat.Type.StatusBars());
        }
        catch { }
        SystemUi.Apply();
        _topBar.IsVisible = true;
        _bottomBar.IsVisible = true;
        _exitFs.IsVisible = false;
        _fullscreenActive = false;
        _fullscreen.SetIcon("fullscreen");
    }

    protected override bool OnBackButtonPressed()
    {
        if (_fullscreenActive) { RestoreFullscreen(); return true; }
        return App.HandleBack(this) || base.OnBackButtonPressed();
    }
}
