using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public sealed class PrivacyDashboardPage : ContentPage
{
    static bool Dark => ThemePalette.IsDark;

    public PrivacyDashboardPage(string host, bool secure, bool blocker, long requests, long blocked, long trackers, long ads,
        Func<Task> toggleSiteBlocker, Action resetCounters, Action<string, bool> updateGlobalSetting, string origin = "", Func<Task>? addSiteException = null)
    {
        var ink = Dark ? Color.FromArgb("#F3F2FA") : Color.FromArgb("#20283A");
        var muted = Dark ? Color.FromArgb("#A5A5B9") : Color.FromArgb("#778197");
        var surface = Dark ? Color.FromArgb("#222333") : Colors.White;
        BackgroundColor = Dark ? Color.FromArgb("#12131D") : Color.FromArgb("#F4F6FC");

        var close = new IconButton("close", 18, 42, ink, background: surface);
        close.Clicked += async (_, _) => { try { await Navigation.PopModalAsync(false); } catch { } };
        var header = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, Padding = new Thickness(20, 16, 16, 8) };
        header.Add(new VerticalStackLayout { Spacing = 2, Children = { new Label { Text = "Privacy Dashboard", FontSize = 23, FontAttributes = FontAttributes.Bold, TextColor = ink }, new Label { Text = "Your protection on this site", FontSize = 12, TextColor = muted } } }, 0, 0);
        header.Add(close, 1, 0);

        var site = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 20 }, BackgroundColor = surface, Padding = 16, Margin = new Thickness(16, 8) };
        site.Content = new VerticalStackLayout { Spacing = 8, Children =
        {
            new Label { Text = "Current website", FontSize = 11, TextColor = muted },
            new Label { Text = string.IsNullOrWhiteSpace(host) ? "No website is open" : host, FontSize = 17, FontAttributes = FontAttributes.Bold, TextColor = ink },
            new Label { Text = string.IsNullOrWhiteSpace(host) ? "" : (secure ? "HTTPS connection · encrypted in transit" : "HTTP connection · not encrypted in transit"), FontSize = 12, TextColor = secure ? Color.FromArgb("#16A36A") : Color.FromArgb("#D58A2A") }
        }};

        var stats = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 7, Margin = new Thickness(16, 0) };
        AddStat(stats, 0, "🚫", ads.ToString(), "Ads", ink, muted, surface);
        AddStat(stats, 1, "🛡", trackers.ToString(), "Trackers", ink, muted, surface);
        AddStat(stats, 2, "↗", requests.ToString(), "Requests", ink, muted, surface);
        AddStat(stats, 3, "✓", blocked.ToString(), "Blocked", ink, muted, surface);

        var protection = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 18 }, BackgroundColor = surface, Padding = 15, Margin = new Thickness(16, 12, 16, 0) };
        var shield = new Label { Text = blocker ? "On" : "Off", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = blocker ? Color.FromArgb("#159B68") : Color.FromArgb("#D58A2A") };
        var toggle = new Button { Text = string.IsNullOrWhiteSpace(host) ? "Open site" : (blocker ? "Disable blocker on this site" : "Enable blocker on this site"), HeightRequest = 48, CornerRadius = 14, BackgroundColor = Color.FromArgb("#6478F5"), TextColor = Colors.White, FontAttributes = FontAttributes.Bold };
        toggle.IsEnabled = !string.IsNullOrWhiteSpace(host);
        toggle.Clicked += async (_, _) => await toggleSiteBlocker();
        protection.Content = new VerticalStackLayout { Spacing = 10, Children =
        {
            BuildProtectionHeader(ink, shield),
            new Label { Text = "Counters show observed subresource requests and blocked matches for this tab. Some ads or trackers may not be detected.", FontSize = 11, TextColor = muted },
            toggle,
            new Button { Text = "Allow a domain on this site", HeightRequest = 42, CornerRadius = 13, BackgroundColor = Dark ? Color.FromArgb("#34364C") : Color.FromArgb("#EEF0FF"), TextColor = ink, FontSize = 12 }
        }};
        if (protection.Content is VerticalStackLayout protectionStack && protectionStack.Children.LastOrDefault() is Button allowDomain)
        {
            allowDomain.IsEnabled = !string.IsNullOrWhiteSpace(host) && addSiteException != null;
            allowDomain.Clicked += async (_, _) => { if (addSiteException != null) await addSiteException(); };
            var allowed = AdBlock.GetSiteRequestAllows(host);
            protectionStack.Children.Insert(protectionStack.Children.Count - 1, new Label { Text = allowed.Length == 0 ? "No site-specific domain exceptions" : "Allowed here: " + string.Join(", ", allowed), FontSize = 10, TextColor = muted });
        }

        var global = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 18 }, BackgroundColor = surface, Padding = 15, Margin = new Thickness(16, 12, 16, 0) };
        var globalRows = new VerticalStackLayout { Spacing = 12 };
        globalRows.Add(new Label { Text = "Browser-wide protections", FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = ink });
        globalRows.Add(SettingRow("HTTPS-only mode", "Upgrade typed HTTP addresses to HTTPS", PrivacyPolicy.HttpsOnlyKey, true));
        globalRows.Add(SettingRow("Safe Browsing", "Use Android WebView's supported Safe Browsing checks", PrivacyPolicy.SafeBrowsingKey, true));
        globalRows.Add(SettingRow("Third-party cookies", "Allow cross-site cookies when a site needs them", PrivacyPolicy.ThirdPartyCookiesKey, false));
        globalRows.Add(new Label { Text = "Fingerprinting resistance", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = ink, Margin = new Thickness(0, 6, 0, 0) });
        globalRows.Add(new Label { Text = PrivacyPolicy.FingerprintingStatus, FontSize = 11, TextColor = muted });
        globalRows.Add(new Label { Text = "Private tabs require AndroidX WebKit multi-profile support. If isolated profiles are unavailable, SurfPlay blocks opening a private tab instead of silently sharing cookies.", FontSize = 11, TextColor = muted });
        global.Content = globalRows;

        var permissions = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 18 }, BackgroundColor = surface, Padding = 15, Margin = new Thickness(16, 12, 16, 0) };
        var permissionRows = new VerticalStackLayout { Spacing = 10 };
        permissionRows.Add(new Label { Text = "Site permissions", FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = ink });
        permissionRows.Add(new Label { Text = "Choose what this website may request. Android will still ask for app-level permission before access is granted. Location and unsupported resources remain blocked.", FontSize = 12, TextColor = muted });
        AddPermissionRow("Camera", "camera");
        AddPermissionRow("Microphone", "microphone");
        var clearSite = new Button { Text = "Reset this site's permissions", HeightRequest = 42, CornerRadius = 13, BackgroundColor = Colors.Transparent, TextColor = Color.FromArgb("#6478F5") };
        clearSite.Clicked += async (_, _) =>
        {
            SitePermissionManager.ClearSite(origin);
            RefreshPermissionLabels();
            await PremiumDialog.InfoAsync(this, "Site permissions", "Saved camera and microphone choices for this site have been reset to Ask every time.");
        };
        permissionRows.Add(clearSite);
        permissions.Content = permissionRows;

        void AddPermissionRow(string title, string key)
        {
            var state = new Label { FontSize = 11, TextColor = muted, VerticalOptions = LayoutOptions.Center };
            var manage = new Button { Text = "Change", HeightRequest = 36, CornerRadius = 11, Padding = new Thickness(12, 0), BackgroundColor = Dark ? Color.FromArgb("#34364C") : Color.FromArgb("#EEF0FF"), TextColor = ink, FontSize = 12 };
            var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };
            row.Add(new Label { Text = title, FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = ink, VerticalOptions = LayoutOptions.Center }, 0, 0);
            row.Add(state, 1, 0); row.Add(manage, 2, 0);
            permissionRows.Add(row);
            void Update() => state.Text = SitePermissionManager.GetDecision(origin, key) switch { "allow" => "Allowed", "deny" => "Blocked", _ => "Ask" };
            Update();
            manage.Clicked += async (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(origin)) return;
                var choice = await DisplayActionSheet($"{title} permission for {host}", "Cancel", null, "Ask every time", "Allow", "Block");
                var decision = choice switch { "Allow" => "allow", "Block" => "deny", "Ask every time" => "ask", _ => null };
                if (decision != null) SitePermissionManager.SetDecision(origin, key, decision);
                Update();
            };
        }
        void RefreshPermissionLabels()
        {
            foreach (var child in permissionRows.Children.OfType<Grid>())
            {
                if (child.Children.Count < 2 || child.Children[0] is not Label label || child.Children[1] is not Label state) continue;
                var key = label.Text == "Camera" ? "camera" : "microphone";
                state.Text = SitePermissionManager.GetDecision(origin, key) switch { "allow" => "Allowed", "deny" => "Blocked", _ => "Ask" };
            }
        }

        View SettingRow(string title, string description, string key, bool defaultValue)
        {
            var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 10 };
            var copy = new VerticalStackLayout { Spacing = 2, Children =
            {
                new Label { Text = title, FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = ink },
                new Label { Text = description, FontSize = 10, TextColor = muted }
            }};
            var control = new Switch { IsToggled = Preferences.Get(key, defaultValue), VerticalOptions = LayoutOptions.Center };
            control.Toggled += (_, e) => updateGlobalSetting(key, e.Value);
            row.Add(copy, 0, 0); row.Add(control, 1, 0);
            return row;
        }

        var reset = new Button { Text = "Reset counter", HeightRequest = 44, BackgroundColor = Colors.Transparent, TextColor = muted };
        reset.Clicked += async (_, _) => { resetCounters(); await PremiumDialog.InfoAsync(this, "Privacy", "The block counter for this session has been reset."); };
        var note = new Label { Text = "HTTPS encrypts data, but it does not by itself prove that a site is safe or legitimate.", FontSize = 11, TextColor = muted, Margin = new Thickness(20, 4, 20, 16) };
        var filterInfo = new Label { Text = $"Filter engine: {AdBlock.HostRuleCount:N0} network/host rules · {AdBlock.CosmeticRuleCount:N0} cosmetic rules · {AdBlock.UnsupportedRuleCount:N0} unsupported rules skipped", FontSize = 10, TextColor = muted, Margin = new Thickness(20, 0, 20, 12) };
        var root = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }, RowSpacing = 0 };
        root.Add(header, 0, 0);
        root.Add(new ScrollView { Content = new VerticalStackLayout { Spacing = 0, Children = { site, stats, protection, filterInfo, global, permissions, reset, note } } }, 0, 1);
        Content = root;
    }

    static Grid BuildProtectionHeader(Color ink, Label shield)
    {
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        grid.Add(new Label { Text = "Ad and tracker blocker", FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = ink }, 0, 0);
        grid.Add(shield, 1, 0);
        return grid;
    }

    static void AddStat(Grid grid, int col, string icon, string value, string label, Color ink, Color muted, Color surface)
    {
        var card = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 16 }, BackgroundColor = surface, Padding = new Thickness(7, 12) };
        card.Content = new VerticalStackLayout { Spacing = 3, HorizontalOptions = LayoutOptions.Center, Children =
        {
            Icons.Create(icon, 20, Tokens.Get("Accent")),
            new Label { Text = value, FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = ink, HorizontalOptions = LayoutOptions.Center },
            new Label { Text = label, FontSize = 10, TextColor = muted, HorizontalOptions = LayoutOptions.Center }
        }};
        grid.Add(card, col, 0);
    }
}
