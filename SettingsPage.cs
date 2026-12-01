namespace SurfPlay;

public class SettingsPage : ContentPage
{
    readonly VerticalStackLayout _root = new() { Padding = new Thickness(18, 14, 18, 36), Spacing = 5 };
    readonly SearchBar _search = new() { Placeholder = "Search settings", HeightRequest = 48, Margin = new Thickness(0, 4, 0, 12) };
    readonly List<(string SearchText, View View)> _sections = new();
    View? _homeContent;

    public SettingsPage(bool modal = false)
    {
        SurfPlayDesign.ApplyPage(this);
        if (modal)
        {
            var back = new IconButton("arrow-left", 24) { HorizontalOptions = LayoutOptions.Start };
            back.Clicked += async (_, _) => { if (Navigation.ModalStack.Count > 0) await Navigation.PopModalAsync(); };
            _root.Add(back);
        }

        var hero = new Border
        {
            Padding = new Thickness(18, 18), Margin = new Thickness(0, 8, 0, 16),
            Background = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(SurfPlayDesign.Dark ? "#263B59" : "#FFFFFF"), 0f),
                new(Color.FromArgb(SurfPlayDesign.Dark ? "#1D2A43" : "#E7F3FF"), 1f)
            }, new Point(0, 0), new Point(1, 1))
        };
        SurfPlayDesign.ApplyCard(hero, 26, true);
        hero.Background = SurfPlayDesign.HeroGradient();
        var heroGrid = new Grid { ColumnSpacing = 14, ColumnDefinitions = { new ColumnDefinition(new GridLength(76)), new ColumnDefinition(GridLength.Star) } };
        var brandTile = new Border { WidthRequest = 68, HeightRequest = 68, Padding = 0, StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 18 }, BackgroundColor = Colors.Transparent,
            Content = new Image { Source = "surfplay_mark", Aspect = Aspect.AspectFit, WidthRequest = 64, HeightRequest = 64 } };
        heroGrid.Add(brandTile, 0, 0);
        var heroTitle = SurfPlayDesign.Heading("Settings", 28);
        var heroHint = new Label { Text = "Shape your browser, player and privacy.", FontSize = 12, TextColor = SurfPlayDesign.Muted };
        var heroVersion = new Label { Text = "SURFPLAY  ·  VERSION " + AppInfo.VersionString, FontSize = 9, CharacterSpacing = 1.2, TextColor = SurfPlayDesign.Muted };
        heroGrid.Add(new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 4, Children = { heroTitle, heroHint, heroVersion } }, 1, 0);
        hero.Content = heroGrid;
        _root.Add(hero);
        GlassDesign.ApplyGlassSearch(_search);
        var searchGlass = new Border
        {
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 18 },
            Padding = new Thickness(8, 0), Margin = new Thickness(0, 0, 0, 10), Content = _search
        };
        GlassDesign.ApplyGlass(searchGlass, prominent: true);
        _root.Add(searchGlass);
        _search.TextChanged += (_, _) => FilterSections();

        _root.Add(SettingsKit.QuickTiles(
            ("🚫", "AdBlock", "adblock", true, v => AdBlock.Enabled = v),
            ("⏭", "AutoPlay", AutoPlay.Key, true, v => AutoPlay.Enabled = v)));
        var settingsHeading = new Label { Text = "PERSONALIZE YOUR EXPERIENCE", FontSize = 11, CharacterSpacing = 1.4, FontAttributes = FontAttributes.Bold, Margin = new Thickness(5, 20, 5, 8) };
        Tokens.Themed(settingsHeading, Label.TextColorProperty, "MutedLight", "MutedDark");
        _root.Add(settingsHeading);

        QualityPolicy.Initialize();
        AddSection("Media & Playback", "Video quality, autoplay and background audio", "media playback player quality video autoplay background resolution youtube native player battery audio only wifi mobile data notification", body =>
        {
            SubHead(body, "Playback");
            SettingsKit.Toggle(body, "⏭", "Autoplay", "Automatically play the next video", AutoPlay.Key, true, v => AutoPlay.Enabled = v);
            SettingsKit.Toggle(body, "▶", "YouTube web player", "Open videos in the browser", "ytweb", true);
            SettingsKit.Toggle(body, "📺", "Use Native Player for YouTube ads", "Play in SurfPlay Player when supported", "adswitch", false);
            SettingsKit.Toggle(body, "🎧", "Audio-only playback", "Prefer an audio stream for supported YouTube videos", "audio_only", false);
            SubHead(body, "Quality");
            SettingsKit.Row(body, "📱", "Mobile data quality", "Maximum resolution on mobile data", () => QualityPolicy.MobileHeight + "p", async () =>
            {
                var values = QualityPolicy.AvailableResolutions.ToArray();
                var i = await Sheet.Pick(this, "Mobile data quality", values.Select(x => x + "p").ToList());
                if (i >= 0) QualityPolicy.SetMobileHeight(values[i]);
            });
            SettingsKit.Row(body, "📶", "Wi-Fi quality", "Maximum resolution on Wi-Fi", () => (QualityPolicy.WifiAuto ? "Auto · up to " + QualityPolicy.WifiMaxHeight : QualityPolicy.WifiHeight + "p"), async () =>
            {
                var values = QualityPolicy.AvailableResolutions.ToArray();
                var i = await Sheet.Pick(this, "Wi-Fi quality", values.Select(x => x + "p").ToList());
                if (i >= 0)
                {
                    if (QualityPolicy.WifiAuto) QualityPolicy.SetWifiAuto(false);
                    QualityPolicy.SetWifiHeight(values[i]);
                }
            });
            SettingsKit.Toggle(body, "⚡", "Auto quality on Wi-Fi", "SurfPlay Player adapts to buffering and available streams; manual selection turns Auto off. The YouTube web player follows the same limits (mobile data cap, Wi-Fi manual, Wi-Fi Auto up to the limit).", QualityPolicy.WifiAutoKey, false, v => QualityPolicy.SetWifiAuto(v));
            SettingsKit.Row(body, "🎞", "Wi-Fi Auto quality limit", "Maximum resolution allowed in Auto mode", () => QualityPolicy.WifiMaxHeight + "p", async () =>
            {
                var values = QualityPolicy.AvailableResolutions.ToArray();
                var i = await Sheet.Pick(this, "Wi-Fi Auto limit", values.Select(x => x + "p").ToList());
                if (i >= 0) QualityPolicy.SetWifiMaxHeight(values[i]);
            });
            SubHead(body, "Background & notifications");
            SettingsKit.Row(body, "🔋", "Background playback support", "Open Android battery optimization settings", null, () =>
            {
                try { var i = new Android.Content.Intent(Android.Provider.Settings.ActionIgnoreBatteryOptimizationSettings); i.AddFlags(Android.Content.ActivityFlags.NewTask); Platform.AppContext.StartActivity(i); } catch { }
                return Task.CompletedTask;
            });
            SettingsKit.Row(body, "🔔", "Notification settings", "Manage Android app notifications", null, () =>
            {
                var ctx = Platform.AppContext;
                var intent = new Android.Content.Intent(Android.Provider.Settings.ActionAppNotificationSettings);
                intent.PutExtra(Android.Provider.Settings.ExtraAppPackage, ctx.PackageName);
                intent.AddFlags(Android.Content.ActivityFlags.NewTask);
                ctx.StartActivity(intent);
                return Task.CompletedTask;
            });
        });

        AddSection("Browser & Search", "Search engine, tabs, reading and start screen", "browser search engine tabs session incognito private shortcuts start screen customize customization wallpaper themes accent color top stories news sources articles copy text selection reading desktop", body =>
        {
            SubHead(body, "Search & history");
            SettingsKit.Row(body, "⌕", "Default search engine", "Used when searching from the address bar", () => Preferences.Get("browser_search_engine", "Google"), async () =>
            {
                var choices = new[] { "Google", "Bing", "DuckDuckGo" };
                var selected = await Sheet.Pick(this, "Choose search engine", choices.ToList());
                if (selected >= 0) Preferences.Set("browser_search_engine", choices[selected]);
            });
            SubHead(body, "Tabs");
            SettingsKit.Row(body, "▢", "Maximum tabs", "Each tab is a separate WebView and uses memory", () => TabLimit.Label(TabLimit.Value), async () =>
            {
                var names = TabLimit.Options.Select(TabLimit.Label).ToArray();
                var i = await Sheet.Pick(this, "Maximum tabs", names);
                if (i < 0) return;
                var value = TabLimit.Options[i];
                TabLimit.Set(value);
                var open = App.BrowserPage?.OpenTabCount ?? 0;
                if (value == 0 || value > 8)
                    AppToast.Show("More tabs use more memory. Phones with 4 GB RAM may slow down.", ToastKind.Warning);
                else if (value > 0 && open > value)
                    AppToast.Show($"You have {open} tabs open. None are closed, but new tabs are blocked until you are under {value}.", ToastKind.Info);
                else AppToast.Show("Tab limit set to " + TabLimit.Label(value).ToLowerInvariant() + ".", ToastKind.Success);
            });
            SettingsKit.Info(body, "🕶", "Private browsing", "Open a private tab from the browser menu. Its history is never saved.");
            SubHead(body, "Reading");
            SettingsKit.Toggle(body, "✎", "Allow copying text on every site", "Select and copy text even where a website switches selection off", "browser_force_select", true);
            SubHead(body, "Start screen layout");
            SettingsKit.Toggle(body, "◉", "Quick access shortcuts", "Show the circular website shortcuts on the browser start screen", "start_show_quick_access", true, _ => App.BrowserPage?.ApplyStartPagePreferences());
            SettingsKit.Toggle(body, "▦", "Browser tools", "Show History, Saved and New tab shortcuts", "start_show_browser_tools", true, _ => App.BrowserPage?.ApplyStartPagePreferences());
            SettingsKit.Toggle(body, "🛡", "Privacy at a glance", "Show the privacy summary card on the start screen", "start_show_privacy_card", true, _ => App.BrowserPage?.ApplyStartPagePreferences());
            SettingsKit.Toggle(body, "📰", "Top stories on start screen", "Shows news headlines from a public feed. Turn off to stop these requests", ArticleFeed.EnabledKey, false, _ => App.BrowserPage?.ReloadArticles());
            SettingsKit.Row(body, "🗞", "News sources & categories", "Pick sources by category or add any news website", () => ArticleFeed.SelectedCount + " on", async () =>
            {
                await Navigation.PushModalAsync(new NewsSourcesPage(), false);
            });
            SettingsKit.Row(body, "↺", "Reset quick access shortcuts", "Restores the default circular shortcut list", null, async () =>
            {
                if (!await PremiumDialog.ConfirmAsync(this, "Reset shortcuts", "Replace your shortcuts with the defaults?", "Reset", "Cancel", true)) return;
                QuickAccess.ResetToDefaults();
                App.BrowserPage?.RefreshQuickAccess();
            });
        });

        AddSection("Downloads", "Download rules, manager and saved files", "download downloads files manager wifi resume location history", body =>
        {
            SubHead(body, "Downloads");
            SettingsKit.Toggle(body, "📶", "Download on Wi-Fi only", "Avoid using mobile data", "wifi", false);
            SettingsKit.Row(body, "⬇", "Download manager", "Active and completed downloads", () => { int n; lock (DlJob.All) n = DlJob.All.Count(j => j.IsActive || j.State == DlState.Paused); return n > 0 ? n + " active" : ""; }, NavigationService.OpenDownloads);
            SettingsKit.Row(body, "📁", "Downloaded files", "Open, share or delete", null, NavigationService.OpenFiles);
            SettingsKit.Info(body, "💾", "Save folder", "Movies/SurfPlay/video · Music/SurfPlay/audio");
            SettingsKit.Toggle(body, "🔒", "Private downloads", "Keep downloads inside SurfPlay only. Other apps, the gallery and file managers cannot see them, and they are deleted if you uninstall SurfPlay", SurfPlayStorage.PrivateKey, false);
            SettingsKit.Row(body, "🗑", "Clear download history", "Removes finished entries. Saved files stay on your device", null, async () =>
            {
                if (!await PremiumDialog.ConfirmAsync(this, "Clear download history", "Completed, failed and cancelled entries will be removed from the list. Downloaded files are not deleted. Continue?", "Clear", "Cancel", true)) return;
                var n = DownloadRepository.ClearFinished();
                await PremiumDialog.InfoAsync(this, "Done", n == 1 ? "1 entry removed." : n + " entries removed.");
            });
        });

        AddSection("Privacy & Security", "Protection, permissions, cookies and browsing data", "privacy security https ssl certificate mixed content data adblock ads cookies safe browsing tracker clear cache browsing history data saver images memory preload mobile", body =>
        {
            SubHead(body, "Privacy");
            SettingsKit.Toggle(body, "🚫", "Ad blocker", "Blocks ads in supported network requests", "adblock", true, v => AdBlock.Enabled = v);
            SettingsKit.Toggle(body, "🛡", "Safe Browsing", "Warns about harmful sites in supported Android WebView versions", PrivacyPolicy.SafeBrowsingKey, true, _ => ReapplyBrowserPrivacy());
            SettingsKit.Toggle(body, "🔒", "HTTPS-only mode", "Tries HTTPS for HTTP links; it does not silently fall back to HTTP. Local addresses are not changed", PrivacyPolicy.HttpsOnlyKey, true);
            SettingsKit.Toggle(body, "🔐", "App lock", "Ask for your phone PIN, pattern or fingerprint to open SurfPlay. Also hides it from screenshots and recent apps", AppLock.Key, false, v =>
            {
                if (v && !AppLock.Available()) AppToast.Show("Set a screen lock in Android Settings first", ToastKind.Warning);
                ScreenGuard.Apply();
            });
            SettingsKit.Toggle(body, "🌐", "Hide WebRTC APIs", "Hides WebRTC APIs from websites. Some video calls may stop working; this does not guarantee that sites cannot infer your IP address. Applies to new tabs", PrivacyPolicy.WebRtcKey, true);
            SettingsKit.Toggle(body, "📋", "Detect copied YouTube links", "Reads the clipboard when SurfPlay opens. Off by default so copied passwords are never read", "clip_watch", false);
            SettingsKit.Toggle(body, "🍪", "Third-party Cookies", "Disabling this reduces cross-site tracking; some sites may have login issues", PrivacyPolicy.ThirdPartyCookiesKey, false, _ => ReapplyBrowserPrivacy());
            SettingsKit.Row(body, "📋", "Filter lists", "Resource-aware network rules, exceptions and cosmetic filters; unsupported syntax is skipped", () => FilterListManager.Summary, async () =>
            {
                if (FilterListManager.IsUpdating) { AppToast.Show("Filter lists are already updating", ToastKind.Info); return; }
                AppToast.Show("Updating browser filter lists…", ToastKind.Info);
                var ok = await FilterListManager.UpdateNowAsync();
                AppToast.Show(ok ? "Filter lists updated" : FilterListManager.Status, ok ? ToastKind.Success : ToastKind.Warning);
            });
            SubHead(body, "Browsing data");
            SettingsKit.Row(body, "⌂", "Browsing history", "View previously visited websites", null, () => Navigation.PushModalAsync(new BrowserHistoryPage()));
            SettingsKit.Row(body, "🕘", "Clear browsing history", "Pages you visited. Cookies and downloads are kept", null, async () =>
            {
                if (!await PremiumDialog.ConfirmAsync(this, "Clear browsing history", "The list of visited pages will be deleted. Continue?", "Delete", "Cancel", true)) return;
                App.BrowserPage?.ClearBrowsingHistory();
                await PremiumDialog.InfoAsync(this, "Done", "Browsing history cleared.");
            });
            SettingsKit.Row(body, "📦", "Clear web cache", "Temporary files saved by websites", null, async () =>
            {
                if (!await PremiumDialog.ConfirmAsync(this, "Clear web cache", "Temporary website files will be deleted. You stay signed in. Continue?", "Delete", "Cancel", true)) return;
                App.BrowserPage?.ClearWebCache();
                await PremiumDialog.InfoAsync(this, "Done", "Web cache cleared.");
            });
            SettingsKit.Row(body, "🍪", "Clear cookies and site data", "Signs you out of websites. Downloads are kept", null, async () =>
            {
                if (!await PremiumDialog.ConfirmAsync(this, "Clear cookies and site data", "Cookies and site storage will be deleted and you will be signed out of websites. Continue?", "Delete", "Cancel", true)) return;
                App.BrowserPage?.WipeBrowsingData();
                await PremiumDialog.InfoAsync(this, "Done", "Cookies and site data cleared.");
            }, Tokens.Get("Danger"));
            _ = CacheManager.RefreshAsync();
            SettingsKit.Row(body, "🧹", "Clear app cache", "Video buffer, site icons and temporary files. Downloads, bookmarks and settings are kept", () => CacheManager.SizeLabel, async () =>
            {
                if (!await PremiumDialog.ConfirmAsync(this, "Clear app cache", "Saved video data, site icons and temporary files will be deleted. Downloads and settings are kept. Continue?", "Clear", "Cancel", true)) return;
                var (ok, message) = await CacheManager.ClearAsync();
                AppToast.Show(message, ok ? ToastKind.Success : ToastKind.Warning);
            });
            SubHead(body, "Data saver");
            SettingsKit.Segment(body, "📉", "Data saver", new[] { "Off", "Mobile data", "Always" }, () => Preferences.Get(DataSaver.ModeKey, (int)DataSaver.Mode.MobileDataOnly), i =>
            {
                Preferences.Set(DataSaver.ModeKey, i);
                App.BrowserPage?.ApplyDataPolicyToAllTabs();
            });
            SettingsKit.Toggle(body, "🖼", "Block images when data saver is on", "Pages load without pictures. Turns back on by itself on Wi-Fi in Mobile data mode", DataSaver.BlockImagesKey, false, _ => App.BrowserPage?.ApplyDataPolicyToAllTabs());
            var note = new Label { Text = "Data saver asks sites for lighter content, delays media preloading, lazy-loads images on supported pages and skips SurfPlay's own background prefetching. It does not compress traffic like a proxy, so savings depend on the website. Video quality follows Media & playback settings. Changes apply to the next page you open.", FontSize = 12, Margin = new Thickness(4, 6) };
            Tokens.Themed(note, Label.TextColorProperty, "MutedLight", "MutedDark");
            body.Add(note);
            SettingsKit.Info(body, "📶", "Current network", NetworkManager.Profile + (DataSaver.Active ? " · data saver active" : " · data saver inactive"));
        });

        AddSection("Appearance & Theme", "App theme, colours, wallpaper and visual style", "appearance theme light dark system colour color palette picture background browser home wallpaper glass wallpaper", body =>
        {
            SubHead(body, "Appearance");
            SettingsKit.Toggle(body, "◈", "Frosted Glass UI", "Translucent surfaces with lightweight highlights; no live background blur", "surfplay_glass_enabled", true, _ => { GlassDesign.Enabled = Preferences.Get("surfplay_glass_enabled", true); GlassDesign.RefreshAll(); });
            SettingsKit.Segment(body, "🎨", "App theme", new[] { "System", "Light", "Dark" }, () => Preferences.Get("theme", 0), i => { Preferences.Set("theme", i); App.ApplyTheme(); ThemePalette.Apply(); });
            SettingsKit.Row(body, "🌈", "App color palette", "Choose a color with live swatch previews", () => ThemePalette.Accent.ToArgbHex(), async () =>
            {
                var picker = new ThemeColorPickerPage();
                await Navigation.PushModalAsync(picker, false);
                await picker.Result;
                AppToast.Show("SurfPlay theme updated.", ToastKind.Success);
            });
            SettingsKit.Row(body, "🖼", "Create theme from picture", "Extract a matching color palette from your photo", () => Preferences.Get(ThemePalette.SourceKey, "color") == "picture" ? "Photo palette" : "Choose picture", async () => { await ThemePalette.ChoosePictureAsync(this); });
            SettingsKit.Row(body, "🖼", "Start screen wallpaper", "Choose a built-in wallpaper, colour or your own picture", () => Preferences.Get(BrowserBackground.ModeKey, 0) switch { 1 => "Colour", 2 => "Your picture", 3 => Preferences.Get(BrowserBackground.WallpaperKey, "wallpaper_aurora") switch { "wallpaper_peach" => "Peach", "wallpaper_ocean" => "Ocean", "wallpaper_mist" => "Mist", "wallpaper_prism" => "Prism", "wallpaper_botanical" => "Botanical", "wallpaper_ember" => "Ember", _ => "Aurora" }, _ => "Default" }, () => BrowserBackground.ChooseAsync(this));
        });

        AddSection("Advanced Settings", "System behaviour, updates and app information", "advanced system navigation gesture bar hide bottom updates update checker release notes about version developer maintenance", body =>
        {
            SubHead(body, "System");
            SettingsKit.Toggle(body, "▁", "Hide gesture bar", "Hides the bottom navigation bar. Swipe up from the edge to show it briefly", SystemUi.HideNavKey, false, _ => SystemUi.Apply());
            SubHead(body, "Updates & about");
            SettingsKit.Toggle(body, "↻", "Check for updates automatically", "Looks at github.com once in a while and tells you when a new SurfPlay is released. Turn off to stay fully offline", UpdateChecker.EnabledKey, true);
            SettingsKit.Row(body, "⬇", "Check for updates now", "Find out if a newer SurfPlay is available", () => "v" + AppInfo.VersionString, () => UpdateChecker.CheckAsync(true));
            SettingsKit.Row(body, "ⓘ", "About SurfPlay", "Release notes and version information", () => "v" + AppInfo.VersionString, NavigationService.OpenAbout);
        });

        _homeContent = new ScrollView { Content = _root };
        Content = _homeContent;

        _ = Task.Delay(4500).ContinueWith(_ => MainThread.BeginInvokeOnMainThread(() => _ = PrebuildAsync()));
        var settingsIntroPlayed = false;
        Loaded += async (_, _) =>
        {
            if (settingsIntroPlayed) return;
            settingsIntroPlayed = true;
            var firstItems = _sections.Select(x => x.View).Take(6).ToArray();
            await Task.WhenAll(new[] { GlassDesign.RevealAsync(hero, 150, 4) }
                .Concat(firstItems.Select(item => GlassDesign.RevealAsync(item, 150, 4))));
        };
    }

    static void SubHead(VerticalStackLayout body, string text)
    {
        var l = new Label { Text = text.ToUpperInvariant(), FontSize = 11, FontAttributes = FontAttributes.Bold, CharacterSpacing = 1.1, Margin = new Thickness(6, 14, 6, 4) };
        Tokens.Themed(l, Label.TextColorProperty, "MutedLight", "MutedDark");
        body.Add(l);
    }

    readonly Dictionary<string, VerticalStackLayout> _bodies = new();
    readonly List<(string Title, Action<VerticalStackLayout> Build)> _builders = new();

    VerticalStackLayout GetBody(string title, Action<VerticalStackLayout> build)
    {
        if (!_bodies.TryGetValue(title, out var body))
        {
            body = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(12, 4, 12, 14) };
            build(body);
            _bodies[title] = body;
        }
        return body;
    }

    async Task PrebuildAsync()
    {
        foreach (var (title, build) in _builders.ToList())
        {
            await Task.Delay(90);
            try { GetBody(title, build); } catch { }
        }
    }

    void AddSection(string title, string hint, string searchText, Action<VerticalStackLayout> build)
    {
        _builders.Add((title, build));
        var row = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 12, Padding = new Thickness(15, 14)
        };
        var titleLabel = new Label { Text = title, FontSize = 15, FontAttributes = FontAttributes.Bold };
        Tokens.Themed(titleLabel, Label.TextColorProperty, "TextLight", "TextDark");
        var hintLabel = new Label { Text = hint, FontSize = 11, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 2 };
        Tokens.Themed(hintLabel, Label.TextColorProperty, "MutedLight", "MutedDark");
        row.Add(Icons.Tile(SectionGlyph(title), 44, 24), 0, 0);
        row.Add(new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { titleLabel, hintLabel } }, 1, 0);
        row.Add(Icons.Create("chevron-right", 19, null, "MutedLight", "MutedDark"), 2, 0);

        var card = new Border { Padding = 0, Margin = new Thickness(0, 6), Content = row };
        SurfPlayDesign.ApplyCard(card, 21, true, shadow: false);
        var busy = false;
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            if (busy) return;
            busy = true;
            try
            {
                _ = FluentMotion.PressAsync(card, .98);
                await SettingsPopup.ShowAsync(this, title, SectionGlyph(title), () => GetBody(title, build));
            }
            finally { busy = false; }
        };
        card.GestureRecognizers.Add(tap);
        _sections.Add((string.Join(" ", title, hint, searchText).ToLowerInvariant(), card));
        _root.Add(card);
    }

    static string SectionGlyph(string title) => title switch
    {
        "Media & Playback" => "play", "Browser & Search" => "globe", "Downloads" => "download",
        "Privacy & Security" => "shield-check", "Appearance & Theme" => "theme",
        "Advanced Settings" => "sliders", _ => "info"
    };

    void FilterSections()
    {
        var q = (_search.Text ?? "").Trim().ToLowerInvariant();
        foreach (var section in _sections)
            section.View.IsVisible = q.Length == 0 || section.SearchText.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    static void ReapplyBrowserPrivacy() => App.BrowserPage?.ApplyPrivacyToAllTabs();
    protected override bool OnBackButtonPressed()
    {
        return App.HandleBack(this) || base.OnBackButtonPressed();
    }
}
