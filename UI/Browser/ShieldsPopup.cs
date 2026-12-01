using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public sealed class SiteContext
{
    public string Host = "", Origin = "", Url = "";
    public bool Secure;
    public Func<bool> ShieldUp = () => true;
    public Action<bool> SetShield = _ => { };
    public Func<long> Blocked = () => 0;
    public Func<Task> ShredAsync = () => Task.CompletedTask;
    public Action PickElement = () => { };
    public Func<Task> AllowDomainAsync = () => Task.CompletedTask;
    public Func<Task> GlobalSettingsAsync = () => Task.CompletedTask;
    public Action Reload = () => { };
}

public sealed class ShieldsPopup : ContentPage
{
    static bool Dark => ThemePalette.IsDark;
    static Color Surface => Tokens.Get(Dark ? "SurfaceDark" : "SurfaceLight");
    static Color Text => Tokens.Get(Dark ? "TextDark" : "TextLight");
    static Color Muted => Tokens.Get(Dark ? "MutedDark" : "MutedLight");
    static Color Line => Tokens.Get(Dark ? "BorderDark" : "BorderLight");
    static Color Inner => Color.FromArgb(Dark ? "#222C42" : "#F1F5FC");

    readonly SiteContext _c;
    readonly VerticalStackLayout _body = new() { Spacing = 10 };
    bool _advanced, _reload, _closing;

    public ShieldsPopup(SiteContext context)
    {
        _c = context;
        BackgroundColor = Colors.Transparent;
        var root = new Grid { BackgroundColor = Color.FromArgb("#66090B14") };
        var outside = new TapGestureRecognizer();
        outside.Tapped += async (_, _) => await CloseAsync();
        root.GestureRecognizers.Add(outside);

        var display = DeviceDisplay.MainDisplayInfo;
        var card = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 26 }, Stroke = Line, StrokeThickness = 1, BackgroundColor = Surface,
            VerticalOptions = LayoutOptions.Start, Margin = new Thickness(12, 64, 12, 0), Padding = new Thickness(12),
            Shadow = new Shadow { Brush = Brush.Black, Opacity = .24f, Radius = 22, Offset = new Point(0, 8) },
            Content = Fit.Scroll(_body, display.Height / display.Density * 0.80)
        };
        card.GestureRecognizers.Add(new TapGestureRecognizer());
        root.Add(card);
        Content = root;
        Build();
    }

    protected override bool OnBackButtonPressed()
    {
        _ = CloseAsync();
        return true;
    }

    async Task CloseAsync()
    {
        if (_closing) return;
        _closing = true;
        try { await Navigation.PopModalAsync(false); } catch { }
        if (_reload) { _reload = false; _c.Reload(); }
    }

    void Build()
    {
        _body.Children.Clear();
        _body.Children.Add(HeaderCard());
        _body.Children.Add(StatsCard());
        _body.Children.Add(AdvancedCard());
        _body.Children.Add(new Label
        {
            Text = "If this site appears broken, try turning Shields down.\nNote: this may reduce SurfPlay's privacy protection.",
            FontSize = 12, TextColor = Muted, HorizontalTextAlignment = TextAlignment.Center, Margin = new Thickness(8, 8, 8, 6)
        });
    }

    View HeaderCard()
    {
        var host = _c.Host;
        var letter = new Label { Text = host.Length > 0 ? host[..1].ToUpperInvariant() : "?", FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = Tokens.Get("Accent"), HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        var icon = new Image { WidthRequest = 28, HeightRequest = 28, IsVisible = false, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        var logo = new Border { WidthRequest = 46, HeightRequest = 46, StrokeShape = new Ellipse(), StrokeThickness = 0, BackgroundColor = Inner, VerticalOptions = LayoutOptions.Center, Content = new Grid { Children = { letter, icon } } };
        Favicons.Load(_c.Url, src => MainThread.BeginInvokeOnMainThread(() => { icon.Source = src; icon.IsVisible = true; letter.IsVisible = false; }));
        var up = _c.ShieldUp();
        var toggle = new Switch { IsToggled = up, VerticalOptions = LayoutOptions.Center, OnColor = Tokens.Get("Accent") };
        SemanticProperties.SetDescription(toggle, "Shields for this site");
        toggle.Toggled += (_, e) => { _c.SetShield(e.Value); Build(); };
        var grid = new Grid { Padding = new Thickness(14, 12), ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        grid.Add(logo, 0, 0);
        grid.Add(new VerticalStackLayout
        {
            Spacing = 2, VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = host.Length > 0 ? host : "No website", FontSize = 19, FontAttributes = FontAttributes.Bold, TextColor = Text, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 },
                new Label { Text = up ? "Shields up for this site" : "Shields down for this site", FontSize = 14, TextColor = up ? Tokens.Get("Accent") : Muted }
            }
        }, 1, 0);
        grid.Add(toggle, 2, 0);
        return Panel(grid);
    }

    View StatsCard()
    {
        var n = _c.Blocked();
        var grid = new Grid { Padding = new Thickness(14, 14), ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
        grid.Add(new Label { Text = n.ToString("N0"), FontSize = 28, FontAttributes = FontAttributes.Bold, TextColor = Text, VerticalOptions = LayoutOptions.Center }, 0, 0);
        grid.Add(new Label { Text = "Trackers, ads and more blocked.", FontSize = 15, TextColor = Muted, VerticalOptions = LayoutOptions.Center }, 1, 0);
        return Panel(grid);
    }

    View AdvancedCard()
    {
        var rows = new VerticalStackLayout { Spacing = 0 };
        var head = new Grid { Padding = new Thickness(16, 16), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        head.Add(new Label { Text = "Advanced controls", FontSize = 17, FontAttributes = FontAttributes.Bold, TextColor = Tokens.Get("Accent") }, 0, 0);
        head.Add(Icons.Create(_advanced ? "chevron-up" : "chevron-down", 20, Text), 1, 0);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => { _advanced = !_advanced; Build(); };
        head.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(head, "Advanced controls");
        rows.Children.Add(head);
        if (_advanced)
        {
            var rule = SiteRules.Get(_c.Host);
            rows.Children.Add(Row("Upgrade connections to HTTPS", Chevron(), HttpsAsync));
            rows.Children.Add(Row("Block scripts", Toggle(rule.NoScripts, v => { SiteRules.Edit(_c.Host, r => r.NoScripts = v); _reload = true; }), null));
            rows.Children.Add(Row("Shred site's data", Chevron(), ShredAsync));
            rows.Children.Add(Row("Block trackers & ads", Chevron(), TrackersAsync));
            rows.Children.Add(Row("Block cookies", Chevron(), () => SitePopups.CookieChoicesAsync(this, _c, () => { _reload = true; Build(); })));
            rows.Children.Add(Row("Reduce fingerprinting signals", Toggle(rule.Fingerprint, v => { SiteRules.Edit(_c.Host, r => r.Fingerprint = v); _reload = true; }), null));
            rows.Children.Add(Row("Block element", Glyph("↗"), ElementAsync));
            rows.Children.Add(Row("Shields global settings", Glyph("↗"), async () => { await CloseAsync(); await _c.GlobalSettingsAsync(); }, accent: true));
        }
        return Panel(rows);
    }

    Task Choose(string title, string subtitle, params (string Label, bool On, Func<Task> Do)[] options)
    {
        var items = options.Select(o => new PopupItem(o.On ? "●" : "○", o.Label, o.Do)).ToList();
        return PopupMenu.ShowAsync(this, items, new PopupHeader(title, subtitle));
    }

    Task HttpsAsync()
    {
        var on = PrivacyPolicy.HttpsOnly;
        return Choose("Upgrade connections to HTTPS", "Applies to all websites",
            ("Always: change typed http:// addresses to https://", on, () => { Preferences.Set(PrivacyPolicy.HttpsOnlyKey, true); Build(); return Task.CompletedTask; }),
            ("Standard: open the address as typed", !on, () => { Preferences.Set(PrivacyPolicy.HttpsOnlyKey, false); Build(); return Task.CompletedTask; }));
    }

    Task ShredAsync() =>
        Choose("Shred site's data", $"Deletes cookies and stored data of {_c.Host}. You will be signed out of this site.",
            ("Delete this site's data and reload", false, async () => { await _c.ShredAsync(); await CloseAsync(); }),
            ("Cancel", true, () => Task.CompletedTask));

    Task TrackersAsync()
    {
        var up = _c.ShieldUp();
        return Choose("Block trackers & ads", "For " + _c.Host,
            ("Standard: block known ads and trackers", up, () => { _c.SetShield(true); Build(); return Task.CompletedTask; }),
            ("Allow ads and trackers on this site", !up, () => { _c.SetShield(false); Build(); return Task.CompletedTask; }),
            ("Allow one domain on this site…", false, async () => { await _c.AllowDomainAsync(); }));
    }

    Task ElementAsync()
    {
        var hidden = SiteRules.Get(_c.Host).Hidden.Count;
        var list = new List<(string, bool, Func<Task>)>
        {
            ("Choose an item to hide", false, async () => { await CloseAsync(); _c.PickElement(); })
        };
        if (hidden > 0)
            list.Add(($"Show all hidden items ({hidden})", false, () => { SiteRules.Edit(_c.Host, r => r.Hidden.Clear()); _reload = true; Build(); return Task.CompletedTask; }));
        return Choose("Block element", "Hide a part of this page, such as a banner. Saved for this site.", list.ToArray());
    }

    static Border Panel(View content) => new()
    {
        StrokeShape = new RoundRectangle { CornerRadius = 20 }, StrokeThickness = 0, BackgroundColor = Inner, Padding = 0, Content = content
    };

    static View Chevron() => Icons.Create("chevron-right", 18, Muted);
    static View Glyph(string g) => Icons.Create(g, 20, Muted);

    static Switch Toggle(bool on, Action<bool> changed)
    {
        var sw = new Switch { IsToggled = on, VerticalOptions = LayoutOptions.Center, OnColor = Tokens.Get("Accent") };
        sw.Toggled += (_, e) => changed(e.Value);
        return sw;
    }

    View Row(string title, View right, Func<Task>? tap, bool accent = false)
    {
        var grid = new Grid { Padding = new Thickness(16, 14), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 10 };
        grid.Add(new Label { Text = title, FontSize = 16, TextColor = accent ? Tokens.Get("Accent") : Text, VerticalOptions = LayoutOptions.Center }, 0, 0);
        grid.Add(right, 1, 0);
        SemanticProperties.SetDescription(grid, title);
        if (tap != null)
        {
            var gesture = new TapGestureRecognizer();
            gesture.Tapped += async (_, _) => await tap();
            grid.GestureRecognizers.Add(gesture);
        }
        return new VerticalStackLayout { Spacing = 0, Children = { new BoxView { HeightRequest = 1, Color = Line }, grid } };
    }
}

public static class SitePopups
{
    public static Task ShowSiteInfoAsync(Page host, SiteContext c)
    {
        var items = new List<PopupItem>
        {
            new(c.Secure ? "🔒" : "⚠", c.Secure ? "Connection is secure" : "Connection is not secure", () => Task.CompletedTask),
            new("🍪", "Cookies and site data", () => CookieChoicesAsync(host, c, c.Reload)),
            new("📷", "Site permissions", () => PermissionsAsync(host, c)),
            new("🕘", LastVisit(c.Host), () => Task.CompletedTask),
        };
        return PopupMenu.ShowAsync(host, items, new PopupHeader(c.Host, c.Url));
    }

    public static Task CookieChoicesAsync(Page host, SiteContext c, Action changed)
    {
        var mode = SiteRules.CookieMode(c.Host);
        Func<string, Func<Task>> set = m => () => { SiteRules.Edit(c.Host, r => r.Cookies = m); changed(); return Task.CompletedTask; };
        var items = new List<PopupItem>
        {
            new(mode == "all" ? "●" : "○", "Allow all cookies", set("all")),
            new(mode == "third" ? "●" : "○", "Block third-party cookies", set("third")),
            new(mode == "none" ? "●" : "○", "Block all cookies", set("none")),
        };
        return PopupMenu.ShowAsync(host, items, new PopupHeader("Cookies and site data", "For " + c.Host + ". The page reloads to apply it."));
    }

    static Task PermissionsAsync(Page host, SiteContext c)
    {
        string State(string key) => SitePermissionManager.GetDecision(c.Origin, key) switch { "allow" => "Allowed", "deny" => "Blocked", _ => "Ask" };
        Func<string, string, Func<Task>> pick = (label, key) => () =>
        {
            var items = new List<PopupItem>();
            foreach (var (name, value) in new[] { ("Ask every time", "ask"), ("Allow", "allow"), ("Block", "deny") })
            {
                var v = value;
                items.Add(new PopupItem(SitePermissionManager.GetDecision(c.Origin, key) == v || (v == "ask" && State(key) == "Ask") ? "●" : "○", name,
                    () => { SitePermissionManager.SetDecision(c.Origin, key, v); return Task.CompletedTask; }));
            }
            return PopupMenu.ShowAsync(host, items, new PopupHeader(label, "For " + c.Host));
        };
        var list = new List<PopupItem>
        {
            new("📷", "Camera: " + State("camera"), pick("Camera", "camera")),
            new("🎤", "Microphone: " + State("microphone"), pick("Microphone", "microphone")),
            new("↺", "Reset this site's permissions", () => { SitePermissionManager.ClearSite(c.Origin); AppToast.Show("Permissions reset to Ask", ToastKind.Info); return Task.CompletedTask; }, true, true),
        };
        return PopupMenu.ShowAsync(host, list, new PopupHeader("Site permissions", c.Host));
    }

    static string LastVisit(string host)
    {
        try
        {
            var latest = Store.Load("bhist")
                .Where(x => Uri.TryCreate(x.Id, UriKind.Absolute, out var u) && u.Host.Equals(host, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Published).DefaultIfEmpty().Max();
            if (latest == default) return "Last visited today";
            var days = (DateTime.UtcNow.Date - latest.ToUniversalTime().Date).Days;
            return days <= 0 ? "Last visited today" : days == 1 ? "Last visited yesterday" : $"Last visited {latest.ToLocalTime():d MMM yyyy}";
        }
        catch { return "Last visited today"; }
    }
}
