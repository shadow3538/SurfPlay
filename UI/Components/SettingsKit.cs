using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public static class SettingsKit
{
    static bool Dark => ThemePalette.IsDark;

    public static View Tile(string glyph, Color? tint = null) => Icons.Tile(glyph, 36, 20, tint);

    static void SetIconColor(View v, Color c)
    {
        if (v is IconView iv) { iv.Tint = c; iv.Invalidate(); }
        else if (v is Label l) l.TextColor = c;
    }

    public static VerticalStackLayout Group(VerticalStackLayout root, string title, string? hint = null)
    {
        root.Add(new SectionHeader(title) { Margin = new Thickness(6, 14, 6, 2) });
        if (hint != null)
        {
            var h = new Label { Text = hint, FontSize = 11, Margin = new Thickness(6, 0, 6, 4) };
            Tokens.Themed(h, Label.TextColorProperty, "MutedLight", "MutedDark");
            root.Add(h);
        }
        var body = new VerticalStackLayout { Spacing = 0 };
        var card = new Border { StrokeShape = new RoundRectangle { CornerRadius = 18 }, StrokeThickness = 1, Content = body, Margin = new Thickness(0, 4, 0, 0), Padding = 2 };
        SurfPlayDesign.ApplyCard(card, 18, false);
        root.Add(card);
        return body;
    }

    static void Divider(VerticalStackLayout body)
    {
        var d = new BoxView { HeightRequest = 1, Margin = new Thickness(64, 0, 14, 0) };
        Tokens.Themed(d, BoxView.ColorProperty, "BorderLight", "BorderDark");
        body.Add(d);
    }

    static Grid RowShell(string glyph, string title, string? subtitle, Color? tint, out Label sub)
    {
        var g = new Grid { Padding = new Thickness(14, 12), MinimumHeightRequest = 60, ColumnSpacing = 13, ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        g.Add(Tile(glyph, tint), 0, 0);
        var t = new Label { Text = title, FontSize = 14, FontAttributes = FontAttributes.Bold };
        Tokens.Themed(t, Label.TextColorProperty, "TextLight", "TextDark");
        sub = new Label { Text = subtitle ?? "", FontSize = 11, LineHeight = 1.12, IsVisible = !string.IsNullOrEmpty(subtitle) };
        Tokens.Themed(sub, Label.TextColorProperty, "MutedLight", "MutedDark");
        g.Add(new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { t, sub } }, 1, 0);
        return g;
    }

    public static void Row(VerticalStackLayout body, string glyph, string title, string? subtitle, Func<string>? value, Func<Task> action, Color? tint = null)
    {
        var initial = value?.Invoke() ?? "";
        var longValue = initial.Length > 16;
        var g = RowShell(glyph, title, longValue ? (string.IsNullOrEmpty(subtitle) ? initial : subtitle + "\n" + initial) : subtitle, tint, out var subLabel);
        var val = new Label { Text = longValue ? "" : initial, FontSize = 12, VerticalOptions = LayoutOptions.Center, MaximumWidthRequest = 120, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
        Tokens.Themed(val, Label.TextColorProperty, "MutedLight", "MutedDark");
        var chev = Icons.Create("chevron-right", 18, null, "MutedLight", "MutedDark");
        g.Add(new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { val, chev } }, 2, 0);
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            _ = FluentMotion.PressAsync(g, .985);
            try { await action(); } catch { }
            if (value == null) return;
            var now = value();
            if (!longValue) val.Text = now;
            else { subLabel.Text = string.IsNullOrEmpty(subtitle) ? now : subtitle + "\n" + now; subLabel.IsVisible = true; }
        };
        g.GestureRecognizers.Add(tap);
        body.Add(g);
        Divider(body);
    }

    public static void Toggle(VerticalStackLayout body, string glyph, string title, string? subtitle, string key, bool def, Action<bool>? changed = null, Color? tint = null)
    {
        var g = RowShell(glyph, title, subtitle, tint, out _);
        var sw = new Switch { IsToggled = Preferences.Get(key, def), VerticalOptions = LayoutOptions.Center, OnColor = Tokens.Get("Accent"), ThumbColor = Colors.White };
        sw.Toggled += (_, e) => { Preferences.Set(key, e.Value); changed?.Invoke(e.Value); };
        g.Add(sw, 2, 0);
        body.Add(g);
        Divider(body);
    }

    public static void Info(VerticalStackLayout body, string glyph, string title, string value)
    {
        if (value.Length > 16)
        {
            var wide = RowShell(glyph, title, value, null, out _);
            body.Add(wide);
            Divider(body);
            return;
        }
        var g = RowShell(glyph, title, null, null, out _);
        var v = new Label { Text = value, FontSize = 12, VerticalOptions = LayoutOptions.Center };
        Tokens.Themed(v, Label.TextColorProperty, "MutedLight", "MutedDark");
        g.Add(v, 2, 0);
        body.Add(g);
        Divider(body);
    }

    public static void Segment(VerticalStackLayout body, string glyph, string title, string[] names, Func<int> get, Action<int> set)
    {
        var g = RowShell(glyph, title, null, null, out _);
        var wrap = new VerticalStackLayout { Spacing = 0 };
        wrap.Add(g);
        var row = new Grid { Margin = new Thickness(14, 0, 14, 12), ColumnSpacing = 8 };
        var chips = new Border[names.Length];
        void Paint()
        {
            for (var i = 0; i < chips.Length; i++)
            {
                var l = (Label)chips[i].Content!;
                if (i == get()) { var bg = Tokens.Get("Accent"); chips[i].BackgroundColor = bg; l.TextColor = Tokens.On(bg); }
                else { Tokens.Themed(chips[i], Border.BackgroundColorProperty, "ElevatedLight", "ElevatedDark"); Tokens.Themed(l, Label.TextColorProperty, "TextLight", "TextDark"); }
            }
        }
        for (var i = 0; i < names.Length; i++)
        {
            var k = i;
            row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            chips[i] = new Border { StrokeShape = new RoundRectangle { CornerRadius = 12 }, Stroke = Colors.Transparent, HeightRequest = 38, Content = new Label { Text = names[i], FontSize = 13, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center } };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => { set(k); Paint(); };
            chips[i].GestureRecognizers.Add(tap);
            row.Add(chips[i], i, 0);
        }
        Paint();
        wrap.Add(row);
        body.Add(wrap);
        Divider(body);
    }

    public static View QuickTiles(params (string glyph, string label, string key, bool def, Action<bool>? changed)[] items)
    {
        var grid = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 4, 0, 0) };
        for (var i = 0; i < items.Length; i++)
        {
            var (glyph, label, key, def, changed) = items[i];
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var g = Icons.Create(glyph, 26, Color.FromArgb("#EAF5FF")); g.HorizontalOptions = LayoutOptions.Center;
            var l = new Label { Text = label, FontSize = 12, HorizontalOptions = LayoutOptions.Center, HorizontalTextAlignment = TextAlignment.Center, FontAttributes = FontAttributes.Bold };
            var st = new Label { FontSize = 10, HorizontalOptions = LayoutOptions.Center };
            var box = new Border { StrokeShape = new RoundRectangle { CornerRadius = 18 }, Stroke = Colors.Transparent, Padding = new Thickness(6, 14), Content = new VerticalStackLayout { Spacing = 3, Children = { g, l, st } } };
            void Paint()
            {
                var on = Preferences.Get(key, def);
                st.Text = on ? "On" : "Off";
                if (on) { var bg = Tokens.Get("Accent"); box.Background = SurfPlayDesign.AccentGradient(); l.TextColor = st.TextColor = Tokens.On(bg); SetIconColor(g, Tokens.On(bg)); }
                else { Tokens.Themed(box, Border.BackgroundColorProperty, "ElevatedLight", "ElevatedDark"); Tokens.Themed(l, Label.TextColorProperty, "TextLight", "TextDark"); Tokens.Themed(st, Label.TextColorProperty, "MutedLight", "MutedDark"); SetIconColor(g, Tokens.Get("Accent")); }
            }
            Paint();
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => { var v = !Preferences.Get(key, def); Preferences.Set(key, v); changed?.Invoke(v); Paint(); };
            box.GestureRecognizers.Add(tap);
            grid.Add(box, i, 0);
        }
        return grid;
    }
}
