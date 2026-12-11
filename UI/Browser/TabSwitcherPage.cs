using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public sealed record TabInfo(int Index, string Title, string Host, byte[]? Icon, bool Incognito, bool Current, bool Playing, bool Blank, byte[]? Preview = null, string? GroupId = null);

public sealed class TabSwitcherPage : ContentPage
{
    static readonly Color Violet = Color.FromArgb("#8B5CF6");

    readonly Func<List<TabInfo>> _snapshot;
    readonly Func<int, Task> _select, _close;
    readonly Func<bool, Task> _add, _closeAll;
    readonly Func<Task>? _restore, _clearData, _openSettings;
    bool _selecting;
    readonly HashSet<int> _selected = new();
    readonly Func<int>? _closedCount;
    bool _private;
    int _columns = 2;
    List<TabInfo> _all = new();

    readonly Grid _cards = new() { ColumnSpacing = 16, RowSpacing = 16, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
    readonly Border _normalChip = new(), _privateChip = new();
    readonly Label _normalCount = new(), _privateCount = new();
    readonly IconView _privateGlyph = new("incognito", 22, null, "TextLight", "TextDark");
    readonly Entry _search = new() { Placeholder = "Search your tabs", FontSize = 15, BackgroundColor = Colors.Transparent, VerticalOptions = LayoutOptions.Center };
    readonly Border _info = new();
    readonly Label _infoText = new() { FontSize = 12 };
    readonly VerticalStackLayout _empty = new() { Spacing = 6, Margin = new Thickness(0, 60), IsVisible = false };
    readonly Label _emptyTitle = new() { FontSize = 16, FontAttributes = FontAttributes.Bold, HorizontalOptions = LayoutOptions.Center };
    readonly Label _emptySub = new() { FontSize = 12, HorizontalTextAlignment = TextAlignment.Center, HorizontalOptions = LayoutOptions.Center };
    readonly Button _addBtn = new() { Text = "+", WidthRequest = 92, HeightRequest = 48, CornerRadius = 16, FontSize = 26, Padding = new Thickness(0), HorizontalOptions = LayoutOptions.Center };
    readonly Grid _menuBtn = new() { HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Padding = new Thickness(14, 6) };
    readonly IconView _menuIcon = new("more-v", 26, null, "TextLight", "TextDark");
    readonly Label _menuLabel = new() { Text = "Cancel", FontSize = 15, FontAttributes = FontAttributes.Bold, IsVisible = false, VerticalOptions = LayoutOptions.Center };
    readonly Border _searchBox = new();
    readonly Button _closeAllBtn = new()
    {
        Text = "Close all", FontSize = 13, FontAttributes = FontAttributes.Bold, HeightRequest = 38, CornerRadius = 19,
        Padding = new Thickness(14, 0), BackgroundColor = Colors.Transparent, BorderWidth = 1,
        HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(0, 10, 14, 6)
    };
    readonly Border _pill = new();

    static bool Dark => ThemePalette.IsDark;
    static Color Text => Tokens.Get(Dark ? "TextDark" : "TextLight");
    static Color Muted => Tokens.Get(Dark ? "MutedDark" : "MutedLight");

    public TabSwitcherPage(Func<List<TabInfo>> snapshot, Func<int, Task> select, Func<int, Task> close,
        Func<bool, Task> add, Func<bool, Task> closeAll, bool startOnPrivate,
        Func<Task>? restore = null, Func<int>? closedCount = null, Func<Task>? clearData = null, Func<Task>? openSettings = null)
    {
        SurfPlayDesign.ApplyPage(this);
        SizeChanged += (_, _) =>
        {
            var next = Width >= 720 ? 3 : 2;
            if (next == _columns) return;
            _columns = next;
            _cards.ColumnDefinitions.Clear();
            for (var c = 0; c < _columns; c++) _cards.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            Refresh();
        };
        _clearData = clearData; _openSettings = openSettings;
        _snapshot = snapshot; _select = select; _close = close; _add = add; _closeAll = closeAll;
        _restore = restore; _closedCount = closedCount;
        _private = startOnPrivate;

        foreach (var (chip, priv) in new[] { (_normalChip, false), (_privateChip, true) })
        {
            chip.StrokeShape = new RoundRectangle { CornerRadius = 22 };
            chip.Stroke = Colors.Transparent;
            chip.WidthRequest = 54; chip.HeightRequest = 40;
            var p = priv;
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => { _private = p; Refresh(); };
            chip.GestureRecognizers.Add(tap);
        }
        _normalChip.Content = CountBox(_normalCount);
        _privateChip.Content = new Grid { Children = { _privateGlyph, new Border { StrokeShape = new RoundRectangle { CornerRadius = 8 }, Stroke = Colors.Transparent, BackgroundColor = Color.FromArgb("#99000000"), Padding = new Thickness(5, 0), HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.End, Margin = new Thickness(0, 0, 6, 4), Content = _privateCount } } };
        _privateCount.FontSize = 10; _privateCount.TextColor = Colors.White; _privateCount.FontAttributes = FontAttributes.Bold;
        var seg = new HorizontalStackLayout { Spacing = 4, Padding = new Thickness(6), Children = { _normalChip, _privateChip } };
        _pill.StrokeShape = new RoundRectangle { CornerRadius = 30 };
        _pill.StrokeThickness = 1;
        _pill.Stroke = new SolidColorBrush(Tokens.Get(Dark ? "BorderDark" : "BorderLight"));
        _pill.BackgroundColor = Tokens.Get(Dark ? "SurfaceDark" : "SurfaceLight");
        _pill.Shadow = new Shadow { Brush = new SolidColorBrush(Color.FromArgb(Dark ? "#44000000" : "#160D3150")), Offset = new Point(0, 3), Radius = 10, Opacity = .16f };
        _pill.HorizontalOptions = LayoutOptions.Center;
        _pill.Margin = new Thickness(0, 10, 0, 6);
        _pill.Content = seg;

        _infoText.TextColor = Dark ? Color.FromArgb("#D9CCFF") : Color.FromArgb("#4B2E83");
        _info.StrokeShape = new RoundRectangle { CornerRadius = 14 };
        _info.Stroke = Colors.Transparent;
        _info.Padding = new Thickness(12, 10);
        _info.Margin = new Thickness(0, 0, 0, 12);
        _info.BackgroundColor = Dark ? Color.FromArgb("#2A1F45") : Color.FromArgb("#EFE7FF");
        _info.Content = _infoText;

        _searchBox.StrokeShape = new RoundRectangle { CornerRadius = 22 };
        _searchBox.StrokeThickness = 1;
        _searchBox.Stroke = new SolidColorBrush(Tokens.Get(Dark ? "BorderDark" : "BorderLight"));
        _searchBox.BackgroundColor = Tokens.Get(Dark ? "ElevatedDark" : "ElevatedLight");
        _searchBox.HeightRequest = 44;
        _searchBox.Margin = new Thickness(14, 6, 14, 8);
        _searchBox.Padding = new Thickness(14, 0);
        _searchBox.Content = _search;
        _search.TextChanged += (_, _) => Refresh();

        _emptySub.TextColor = Muted;
        _empty.Add(new ContentView { Opacity = 0.5, HorizontalOptions = LayoutOptions.Center, Content = Icons.Create("tabs", 46, null, "MutedLight", "MutedDark") });
        _empty.Add(_emptyTitle);
        _empty.Add(_emptySub);

        var scroll = new ScrollView
        {
            Content = new VerticalStackLayout { Padding = new Thickness(12, 2, 12, 20), Children = { _info, _cards, _empty } }
        };

        _addBtn.Clicked += async (_, _) =>
        {
            try { await Navigation.PopModalAsync(false); } catch { }
            await _add(_private);
        };
        var menuTap = new TapGestureRecognizer();
        menuTap.Tapped += async (_, _) => { if (_selecting) EndSelect(); else await ShowMenuAsync(); };
        _menuBtn.Add(_menuIcon);
        _menuBtn.Add(_menuLabel);
        _menuBtn.GestureRecognizers.Add(menuTap);
        var bottom = new Grid { Padding = new Thickness(16, 8, 10, 18), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
        bottom.Add(_addBtn, 1, 0);
        bottom.Add(_menuBtn, 2, 0);

        var root = new Grid { RowSpacing = 0, RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) } };
        _closeAllBtn.Clicked += async (_, _) =>
        {
            if (!_selecting) { await ConfirmCloseAllAsync(); return; }
            foreach (var i in _selected.OrderByDescending(x => x)) await _close(i);
            EndSelect(false);
            Reload();
        };
        SemanticProperties.SetDescription(_closeAllBtn, "Close all tabs");
        var topRow = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
        topRow.Add(_pill, 1, 0);
        topRow.Add(_closeAllBtn, 2, 0);
        root.Add(topRow, 0, 0);
        root.Add(_searchBox, 0, 1);
        root.Add(scroll, 0, 2);
        root.Add(bottom, 0, 3);
        Content = root;
        Reload();
    }

    static View CountBox(Label count)
    {
        count.FontSize = 14; count.FontAttributes = FontAttributes.Bold;
        count.HorizontalOptions = LayoutOptions.Center; count.VerticalOptions = LayoutOptions.Center;
        return new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 8 }, StrokeThickness = 2.2,
            WidthRequest = 28, HeightRequest = 28, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
            Content = count
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (Content is VisualElement view) await FluentMotion.RevealAsync(view, 440);
    }

    void Reload()
    {
        try { _all = _snapshot(); } catch { _all = new List<TabInfo>(); }
        Refresh();
    }

    async Task ShowMenuAsync()
    {
        var hasTabs = _all.Any(t => t.Incognito == _private);
        var closed = _closedCount?.Invoke() ?? 0;
        async Task Leave(Func<Task> next) { try { await Navigation.PopModalAsync(false); } catch { } await next(); }
        var items = new List<PopupItem>
        {
            new("＋", "New tab", () => Leave(() => _add(false))),
            new("🕶", "New Private tab", () => Leave(() => _add(true))),
            new("✕", _private ? "Close all private tabs" : "Close all tabs", ConfirmCloseAllAsync, hasTabs),
            new("☑", "Select tabs", () => { BeginSelect(); return Task.CompletedTask; }, hasTabs),
        };
        if (_restore != null && closed > 0) items.Add(new PopupItem("↺", $"Restore closed tab ({closed})", () => Leave(_restore)));
        if (_clearData != null) items.Add(new PopupItem("⌫", "Delete browsing data", () => Leave(_clearData), true, true));
        if (_openSettings != null) items.Add(new PopupItem("⚙", "Settings", () => Leave(_openSettings)));
        await PopupMenu.ShowAsync(this, items, null, bottomRight: true);
    }

    void BeginSelect()
    {
        _selecting = true;
        _selected.Clear();
        Refresh();
    }

    void EndSelect(bool refresh = true)
    {
        _selecting = false;
        _selected.Clear();
        if (refresh) Refresh();
    }

    async Task ConfirmCloseAllAsync()
    {
        var what = _private ? "Private browsing" : "Regular";
        if (!await PremiumDialog.ConfirmAsync(this, "Close all tabs?", $"All {what} tabs will be closed.", "Close", "No", true)) return;
        await _closeAll(_private);
        Reload();
    }

    void Paint(Border chip, bool on, Color accent)
    {
        chip.BackgroundColor = on ? (Dark ? Color.FromArgb("#33FFFFFF") : Colors.White) : Colors.Transparent;
        if (chip.Content is Border box) box.Stroke = new SolidColorBrush(on ? accent : Muted);
        if (chip == _normalChip) _normalCount.TextColor = on ? accent : Muted;
    }

    void Refresh()
    {
        var all = _all;
        var normalCount = all.Count(t => !t.Incognito);
        var privateCount = all.Count - normalCount;
        var accent = _private ? Violet : Tokens.Get("Accent");

        _normalCount.Text = normalCount.ToString();
        _privateCount.Text = privateCount.ToString();
        Paint(_normalChip, !_private, accent);
        Paint(_privateChip, _private, accent);
        _privateGlyph.Opacity = _private ? 1 : 0.6;

        var tint = Tokens.Get(Dark ? "AccentTintDark" : "AccentTintLight");
        _pill.BackgroundColor = _private ? (Dark ? Color.FromArgb("#2A1F45") : Color.FromArgb("#E6DBFF")) : tint;
        _searchBox.BackgroundColor = _private ? (Dark ? Color.FromArgb("#2A1F45") : Color.FromArgb("#EBE3FF")) : tint;
        _search.TextColor = Text;
        _search.PlaceholderColor = Muted;
        BackgroundColor = _private
            ? (Dark ? Color.FromArgb("#150F22") : Color.FromArgb("#F6F2FF"))
            : (Dark ? Tokens.Get("PageDark") : Tokens.Get("PageLight"));
        _menuLabel.TextColor = Text; _menuIcon.Tint = Text; _menuIcon.Invalidate();

        _info.IsVisible = _private;
        _infoText.Text = IncognitoProfile.Supported
            ? "History and cache are not saved. Cookies and logins use a separate profile that is never reused; its data is deleted at the latest when the app next starts."
            : "Private browsing is unavailable on this WebView. SurfPlay will block opening a private tab rather than risk sharing cookies with regular tabs.";

        var query = (_search.Text ?? string.Empty).Trim();
        var shown = all.Where(t => t.Incognito == _private)
            .Where(t => query.Length == 0 || t.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || t.Host.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();
        _cards.Children.Clear();
        _cards.RowDefinitions.Clear();
        for (var i = 0; i < shown.Count; i++)
        {
            if (i % _columns == 0) _cards.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            _cards.Add(Card(shown[i], accent), i % _columns, i / _columns);
        }

        _closeAllBtn.IsVisible = all.Any(t => t.Incognito == _private);
        _closeAllBtn.Text = _selecting ? $"Close ({_selected.Count})" : "Close all";
        _closeAllBtn.IsEnabled = !_selecting || _selected.Count > 0;
        _menuLabel.IsVisible = _selecting;
        _menuIcon.IsVisible = !_selecting;
        _addBtn.IsVisible = !_selecting;
        _closeAllBtn.TextColor = Text;
        _closeAllBtn.BorderColor = Muted;
        _empty.IsVisible = shown.Count == 0;
        _emptyTitle.TextColor = Text;
        _emptyTitle.Text = query.Length > 0 ? "No matches found" : (_private ? "You'll find your private tabs here" : "You'll find your tabs here");
        _emptySub.Text = query.Length > 0 ? "Try another title or web address." : "Open tabs to see them here. Tap + to start a new one.";
        _addBtn.BackgroundColor = accent;
        _addBtn.TextColor = Tokens.On(accent);
    }

    static double Hue(string s)
    {
        var h = 17;
        foreach (var ch in s) h = unchecked(h * 31 + ch);
        return (Math.Abs(h) % 360) / 360d;
    }

    View Card(TabInfo t, Color accent)
    {
        var hue = Hue(string.IsNullOrEmpty(t.Host) ? "surfplay" : t.Host);
        var c1 = t.Incognito ? Color.FromArgb("#5B3A9E") : Color.FromHsla(hue, 0.55, 0.46);
        var c2 = t.Incognito ? Color.FromArgb("#2A1A4A") : Color.FromHsla((hue + 0.08) % 1d, 0.60, 0.30);

        var cardBg = t.Current ? accent
            : (t.Incognito ? (Dark ? Color.FromArgb("#241A38") : Color.FromArgb("#EBE3FF")) : Tokens.Get(Dark ? "ElevatedDark" : "ElevatedLight"));
        var fg = t.Current
            ? (Tokens.On(accent))
            : Text;

        var fav = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 12 }, Stroke = Colors.Transparent, BackgroundColor = Colors.White,
            WidthRequest = 20, HeightRequest = 20, VerticalOptions = LayoutOptions.Center
        };
        if (t.Icon is { Length: > 0 } icon)
            fav.Content = new Image { Source = ImageSource.FromStream(() => new MemoryStream(icon)), WidthRequest = 14, HeightRequest = 14, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        else
            fav.Content = t.Blank ? Icons.Create("plus", 14, Color.FromArgb("#24283A")) : new Label { Text = (string.IsNullOrEmpty(t.Host) ? "•" : t.Host.Substring(0, 1).ToUpperInvariant()), FontSize = 11, FontAttributes = FontAttributes.Bold, TextColor = Color.FromArgb("#24283A"), HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };

        var title = new Label { Text = (t.GroupId != null ? "◧ " : "") + t.Title, FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = fg, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation, VerticalOptions = LayoutOptions.Center };
        var closeBtn = new Grid { WidthRequest = 30, HeightRequest = 30, VerticalOptions = LayoutOptions.Center };
        closeBtn.Add(Icons.Create(_selecting ? (_selected.Contains(t.Index) ? "check-square" : "square") : "close", _selecting ? 20 : 15, fg));
        var index = t.Index;
        var closeTap = new TapGestureRecognizer();
        closeTap.Tapped += async (_, _) =>
        {
            if (_selecting) { if (!_selected.Remove(index)) _selected.Add(index); Refresh(); return; }
            await _close(index); Reload();
        };
        closeBtn.GestureRecognizers.Add(closeTap);

        var header = new Grid { Padding = new Thickness(8, 4, 2, 4), ColumnSpacing = 6, ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        header.Add(fav, 0, 0);
        header.Add(title, 1, 0);
        header.Add(closeBtn, 2, 0);

        var shot = new Grid
        {
            HeightRequest = 196
        };

        if (!t.Blank) shot.Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(c1, 0f), new GradientStop(c2, 1f) }, new Point(0, 0), new Point(1, 1));
        if (t.Preview is { Length: > 0 } preview)
        {
            shot.Add(new Image { Source = ImageSource.FromStream(() => new MemoryStream(preview)), Aspect = Aspect.AspectFill });
        }
        else
        {
            var big = t.Blank ? "＋" : (string.IsNullOrEmpty(t.Host) ? "•" : t.Host.Substring(0, 1).ToUpperInvariant());
            shot.Add(new Label { Text = big, FontSize = 30, FontAttributes = FontAttributes.Bold, TextColor = t.Blank ? fg : Colors.White, Opacity = 0.92, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center });
            if (t.Blank)
                shot.Add(new Label { Text = "New tab", FontSize = 12, TextColor = fg, Opacity = 0.7, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.End, Margin = new Thickness(0, 0, 0, 14) });
        }
        if (t.Playing)
        {
            shot.Add(new Border
            {
                StrokeShape = new RoundRectangle { CornerRadius = 10 }, Stroke = Colors.Transparent, BackgroundColor = Color.FromArgb("#99000000"), Padding = new Thickness(8, 3),
                HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.End, Margin = new Thickness(8),
                Content = new Label { Text = "▶ Playing", FontSize = 10, FontAttributes = FontAttributes.Bold, TextColor = Colors.White }
            });
        }
        var frame = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 16 }, Stroke = Colors.Transparent,
            Margin = new Thickness(5, 0, 5, 5), Content = shot
        };

        var body = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) } };
        body.Add(header, 0, 0);
        body.Add(frame, 0, 1);

        var card = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 22 },
            StrokeThickness = t.Current ? 2 : 1,
            Stroke = new SolidColorBrush(t.Current ? accent : Tokens.Get(Dark ? "BorderDark" : "BorderLight")),
            BackgroundColor = cardBg,
            Padding = new Thickness(2),
            Content = body
        };
        card.Shadow = new Shadow { Brush = new SolidColorBrush(Color.FromArgb(Dark ? "#55000000" : "#180D3150")), Offset = new Point(0, 5), Radius = 14, Opacity = .2f };

        var open = new TapGestureRecognizer();
        open.Tapped += async (_, _) =>
        {
            if (_selecting) { if (!_selected.Remove(index)) _selected.Add(index); Refresh(); return; }
            await card.ScaleTo(0.97, 120, Easing.CubicOut);
            try { await Navigation.PopModalAsync(false); } catch { }
            await _select(index);
        };
        card.GestureRecognizers.Add(open);

        var swiping = false;
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += async (_, e) =>
        {
            switch (e.StatusType)
            {
                case GestureStatus.Running:
                    if (swiping || Math.Abs(e.TotalX) > Math.Abs(e.TotalY) * 1.5)
                    {
                        swiping = true;
                        card.TranslationX = e.TotalX;
                        card.Opacity = Math.Max(0.35, 1 - Math.Abs(e.TotalX) / 260);
                    }
                    break;
                case GestureStatus.Completed:
                case GestureStatus.Canceled:
                    var shouldClose = swiping && Math.Abs(card.TranslationX) > 110;
                    swiping = false;
                    if (shouldClose) { await card.FadeTo(0, 120); await _close(index); Reload(); }
                    else await Task.WhenAll(card.TranslateTo(0, 0, 140, Easing.CubicOut), card.FadeTo(1, 140));
                    break;
            }
        };
        card.GestureRecognizers.Add(pan);
        return card;
    }
}
