using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace SurfPlay;

public static class Icons
{
    static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    static string Circle(double cx, double cy, double r)
    {
        const double k = 0.5523;
        var c = r * k;
        return $"M{F(cx - r)} {F(cy)} C{F(cx - r)} {F(cy - c)} {F(cx - c)} {F(cy - r)} {F(cx)} {F(cy - r)} " +
               $"C{F(cx + c)} {F(cy - r)} {F(cx + r)} {F(cy - c)} {F(cx + r)} {F(cy)} " +
               $"C{F(cx + r)} {F(cy + c)} {F(cx + c)} {F(cy + r)} {F(cx)} {F(cy + r)} " +
               $"C{F(cx - c)} {F(cy + r)} {F(cx - r)} {F(cy + c)} {F(cx - r)} {F(cy)} Z";
    }

    static string RRect(double x, double y, double w, double h, double r)
    {
        var k = r * (1 - 0.5523);
        return $"M{F(x + r)} {F(y)} H{F(x + w - r)} C{F(x + w - k)} {F(y)} {F(x + w)} {F(y + k)} {F(x + w)} {F(y + r)} " +
               $"V{F(y + h - r)} C{F(x + w)} {F(y + h - k)} {F(x + w - k)} {F(y + h)} {F(x + w - r)} {F(y + h)} " +
               $"H{F(x + r)} C{F(x + k)} {F(y + h)} {F(x)} {F(y + h - k)} {F(x)} {F(y + h - r)} " +
               $"V{F(y + r)} C{F(x)} {F(y + k)} {F(x + k)} {F(y)} {F(x + r)} {F(y)} Z";
    }

    static string Dot(double x, double y) => $"M{F(x)} {F(y)} L{F(x + 0.01)} {F(y)}";

    static readonly Dictionary<string, (string S, string Fill, double W)> Set = new()
    {
        ["shield"] = ("M12 3 L19.5 6 V11.5 C19.5 16 16.5 19.6 12 21 C7.5 19.6 4.5 16 4.5 11.5 V6 Z", "", 1.75),
        ["shield-check"] = ("M12 3 L19.5 6 V11.5 C19.5 16 16.5 19.6 12 21 C7.5 19.6 4.5 16 4.5 11.5 V6 Z M8.6 12 L11 14.4 L15.6 9.6", "", 1.75),
        ["block"] = (Circle(12, 12, 8.5) + " M6 6 L18 18", "", 1.75),
        ["lock"] = (RRect(5, 11, 14, 9.5, 2.8) + " M8 11 V8 C8 5.8 9.8 4 12 4 C14.2 4 16 5.8 16 8 V11 " + Dot(12, 15.7), "", 1.75),
        ["cookie"] = (Circle(12, 12, 8.5) + " " + Dot(9, 10) + " " + Dot(14.5, 9) + " " + Dot(10.5, 15) + " " + Dot(15.5, 14.5), "", 2.2),
        ["list"] = (RRect(5.5, 4.5, 13, 16, 2.6) + " M9 4.5 V3.5 H15 V4.5 M9 10 H15 M9 14 H15", "", 1.75),
        ["clock"] = (Circle(12, 12, 8.5) + " M12 7.5 V12 L15 14", "", 1.75),
        ["trash"] = ("M4.5 7 H19.5 M9.5 7 V4.5 H14.5 V7 M6.5 7 L7.4 19 C7.5 20 8.2 20.5 9 20.5 H15 C15.8 20.5 16.5 20 16.6 19 L17.5 7 M10 11 V16 M14 11 V16", "", 1.75),
        ["sparkle"] = ("M12 3.5 L13.9 9.2 L19.5 11 L13.9 12.8 L12 18.5 L10.1 12.8 L4.5 11 L10.1 9.2 Z M18.5 17 L18.5 21 M16.5 19 H20.5", "", 1.7),
        ["play"] = ("M8.5 5.8 V18.2 C8.5 18.9 9.2 19.3 9.8 18.9 L18.6 12.9 C19.1 12.6 19.1 11.9 18.6 11.6 L9.8 5.1 C9.2 4.7 8.5 5.1 8.5 5.8 Z", "", 1.75),
        ["skip-next"] = ("M6.5 6 L14.5 12 L6.5 18 Z M18 6 V18", "", 1.75),
        ["skip-prev"] = ("M17.5 6 L9.5 12 L17.5 18 Z M6 6 V18", "", 1.75),
        ["pause"] = ("", RRect(6.5, 5, 3.8, 14, 1.4) + " " + RRect(13.7, 5, 3.8, 14, 1.4), 1),
        ["tv"] = (RRect(3, 5, 18, 12, 2.8) + " M8.5 20.5 H15.5 M12 17 V20.5", "", 1.75),
        ["headphones"] = ("M4 15 V12 C4 7.6 7.6 4 12 4 C16.4 4 20 7.6 20 12 V15 M4 14.5 H7 V19 H5.7 C4.8 19 4 18.2 4 17.3 Z M20 14.5 H17 V19 H18.3 C19.2 19 20 18.2 20 17.3 Z", "", 1.75),
        ["phone"] = (RRect(7, 3, 10, 18, 2.8) + " M10.5 18 H13.5", "", 1.75),
        ["signal"] = ("M3 9.5 C8 5 16 5 21 9.5 M6 13 C9.5 10 14.5 10 18 13 M9 16.4 C10.8 14.9 13.2 14.9 15 16.4 " + Dot(12, 20), "", 1.75),
        ["film"] = (RRect(3.5, 4.5, 17, 15, 2.8) + " M8 4.5 V19.5 M16 4.5 V19.5 M3.5 9 H8 M3.5 15 H8 M16 9 H20.5 M16 15 H20.5", "", 1.6),
        ["bolt"] = ("M13 3 L5.5 13.5 H11.5 L10.5 21 L18.5 10 H12.5 Z", "", 1.75),
        ["bell"] = ("M6 16 V11 C6 7.7 8.7 5 12 5 C15.3 5 18 7.7 18 11 V16 L19.5 18 H4.5 Z M10 20.5 C10.4 21.4 11.1 22 12 22 C12.9 22 13.6 21.4 14 20.5", "", 1.75),
        ["search"] = (Circle(11, 11, 6.8) + " M16 16 L20.5 20.5", "", 1.9),
        ["home"] = ("M4 11 L12 4 L20 11 V19 C20 19.6 19.6 20 19 20 H15 V14 H9 V20 H5 C4.4 20 4 19.6 4 19 Z", "", 1.75),
        ["image"] = (RRect(3.5, 4.5, 17, 15, 3) + " M4 17.5 L9.5 12.5 L13 15.5 L16 12.8 L20 16.5 " + Circle(9, 9.3, 1.6), "", 1.75),
        ["refresh"] = ("M19.5 12 C19.5 16.1 16.1 19.5 12 19.5 C7.9 19.5 4.5 16.1 4.5 12 C4.5 7.9 7.9 4.5 12 4.5 C14.4 4.5 16.5 5.6 17.9 7.3 M18.2 3.5 V7.5 H14.2", "", 1.75),
        ["download"] = ("M12 4 V15 M7.5 10.8 L12 15.3 L16.5 10.8 M5 20 H19", "", 1.8),
        ["arrow-up-right"] = ("M7.5 16.5 L16.5 7.5 M9 7.5 H16.5 V15", "", 1.8),
        ["arrow-left"] = ("M19 12 H5 M11 6 L5 12 L11 18", "", 1.8),
        ["arrow-right"] = ("M5 12 H19 M13 6 L19 12 L13 18", "", 1.8),
        ["close"] = ("M6.5 6.5 L17.5 17.5 M17.5 6.5 L6.5 17.5", "", 1.9),
        ["check"] = ("M5 12.5 L10 17.5 L19 7", "", 2),
        ["plus"] = ("M12 5 V19 M5 12 H19", "", 1.9),
        ["more-v"] = (Dot(12, 5.5) + " " + Dot(12, 12) + " " + Dot(12, 18.5), "", 2.8),
        ["more-h"] = (Dot(5.5, 12) + " " + Dot(12, 12) + " " + Dot(18.5, 12), "", 2.8),
        ["chevron-right"] = ("M9.5 6 L15.5 12 L9.5 18", "", 2),
        ["chevron-down"] = ("M6 9.5 L12 15.5 L18 9.5", "", 2),
        ["chevron-up"] = ("M6 14.5 L12 8.5 L18 14.5", "", 2),
        ["bookmark"] = ("M6 4.5 C6 3.7 6.7 3 7.5 3 H16.5 C17.3 3 18 3.7 18 4.5 V21 L12 17.2 L6 21 Z", "", 1.8),
        ["star"] = ("M12 3.8 L14.6 9.2 L20.5 10 L16.2 14.1 L17.3 20 L12 17.2 L6.7 20 L7.8 14.1 L3.5 10 L9.4 9.2 Z", "", 1.7),
        ["star-fill"] = ("M12 3.8 L14.6 9.2 L20.5 10 L16.2 14.1 L17.3 20 L12 17.2 L6.7 20 L7.8 14.1 L3.5 10 L9.4 9.2 Z", "M12 3.8 L14.6 9.2 L20.5 10 L16.2 14.1 L17.3 20 L12 17.2 L6.7 20 L7.8 14.1 L3.5 10 L9.4 9.2 Z", 1.7),
        ["theme"] = (Circle(12, 12, 8.5), "M12 3.5 C16.7 3.5 20.5 7.3 20.5 12 C20.5 16.7 16.7 20.5 12 20.5 Z", 1.75),
        ["info"] = (Circle(12, 12, 8.5) + " M12 11 V16.5 " + Dot(12, 7.8), "", 1.9),
        ["warning"] = ("M12 4 L21 19.5 H3 Z M12 10 V14 " + Dot(12, 16.8), "", 1.8),
        ["folder"] = ("M3.5 7 C3.5 5.9 4.4 5 5.5 5 H9.5 L12 7.5 H18.5 C19.6 7.5 20.5 8.4 20.5 9.5 V17.5 C20.5 18.6 19.6 19.5 18.5 19.5 H5.5 C4.4 19.5 3.5 18.6 3.5 17.5 Z", "", 1.75),
        ["save"] = ("M5 4.5 H16.5 L19.5 7.5 V18.5 C19.5 19.1 19.1 19.5 18.5 19.5 H5.5 C4.9 19.5 4.5 19.1 4.5 18.5 V5 C4.5 4.7 4.7 4.5 5 4.5 Z M8 4.5 V9 H15 V4.5 M8 19.5 V14.5 H16 V19.5", "", 1.6),
        ["package"] = ("M12 3 L20 7.5 V16.5 L12 21 L4 16.5 V7.5 Z M4 7.5 L12 12 L20 7.5 M12 12 V21", "", 1.65),
        ["trend-down"] = ("M3.5 7 L9.5 13 L13 9.5 L20.5 17 M20.5 11.5 V17 H15", "", 1.8),
        ["incognito"] = ("M3 11 H21 M6 11 L7.3 6.6 C7.5 5.9 8.1 5.5 8.8 5.7 L12 6.4 L15.2 5.7 C15.9 5.5 16.5 5.9 16.7 6.6 L18 11 " + Circle(7.5, 15.5, 3) + " " + Circle(16.5, 15.5, 3) + " M10.5 15.2 C11.4 14.6 12.6 14.6 13.5 15.2", "", 1.65),
        ["globe"] = (Circle(12, 12, 8.5) + " M3.5 12 H20.5 M12 3.5 C14.6 6 15.6 9 15.6 12 C15.6 15 14.6 18 12 20.5 C9.4 18 8.4 15 8.4 12 C8.4 9 9.4 6 12 3.5", "", 1.6),
        ["camera"] = ("M4 8.5 H7.6 L9.2 6 H14.8 L16.4 8.5 H20 V18.5 C20 19 19.6 19.5 19 19.5 H5 C4.4 19.5 4 19 4 18.5 Z " + Circle(12, 13.3, 3.4), "", 1.7),
        ["mic"] = (RRect(9, 3.5, 6, 11, 3) + " M5.5 11.5 C5.5 15.4 8.1 18 12 18 C15.9 18 18.5 15.4 18.5 11.5 M12 18 V21", "", 1.75),
        ["tabs"] = (RRect(8, 8, 12, 12, 2.8) + " M16 8 V6.8 C16 5.6 15.1 4.6 14 4.6 H6.8 C5.6 4.6 4.6 5.6 4.6 6.8 V14 C4.6 15.1 5.6 16 6.8 16 H8", "", 1.75),
        ["sliders"] = ("M4 7 H6.8 M11.2 7 H20 M4 17 H12.8 M17.2 17 H20 " + Circle(9, 7, 2.2) + " " + Circle(15, 17, 2.2), "", 1.75),
        ["news"] = (RRect(4, 4, 16, 16, 2.8) + " M8 9 H16 M8 13 H16 M8 17 H12", "", 1.7),
        ["clipboard"] = (RRect(5, 5, 14, 16, 2.4) + " M9 5 V3.8 C9 3.2 9.5 2.8 10 2.8 H14 C14.5 2.8 15 3.2 15 3.8 V5 M9 11 H15 M9 15 H15", "", 1.7),
        ["copy"] = (RRect(9, 9, 11, 11, 2.8) + " M15 9 V6.8 C15 5.6 14.1 4.7 13 4.7 H6.8 C5.6 4.7 4.7 5.6 4.7 6.8 V13 C4.7 14.1 5.6 15 6.8 15 H9", "", 1.7),
        ["fullscreen"] = ("M4 9 V4 H9 M20 9 V4 H15 M4 15 V20 H9 M20 15 V20 H15", "", 1.85),
        ["dot"] = ("", Circle(12, 12, 4.5), 1),
        ["dot-empty"] = (Circle(12, 12, 4.5), "", 1.8),
        ["check-square"] = (RRect(4, 4, 16, 16, 4.2) + " M8.4 12.2 L11 14.8 L15.8 9.6", "", 1.8),
        ["square"] = (RRect(4, 4, 16, 16, 4.2), "", 1.8),
        ["backspace"] = ("M9 5.5 H19 C20.1 5.5 21 6.4 21 7.5 V16.5 C21 17.6 20.1 18.5 19 18.5 H9 L3 12 Z M12.5 9.5 L17 14.5 M17 9.5 L12.5 14.5", "", 1.7),
        ["edit"] = ("M4.5 19.5 L5.3 15.6 L15.8 5.1 C16.5 4.4 17.6 4.4 18.3 5.1 L18.9 5.7 C19.6 6.4 19.6 7.5 18.9 8.2 L8.4 18.7 Z M14 7 L17 10", "", 1.7),
        ["undo"] = ("M9 8 H15 C17.8 8 20 10.2 20 13 C20 15.8 17.8 18 15 18 H8 M9.2 4.5 L5.7 8 L9.2 11.5", "", 1.8),
        ["fullscreen-exit"] = ("M9 4 V9 H4 M15 4 V9 H20 M9 20 V15 H4 M15 20 V15 H20", "", 1.85),
        ["scan"] = ("M4 8.5 V6 C4 4.9 4.9 4 6 4 H8.5 M15.5 4 H18 C19.1 4 20 4.9 20 6 V8.5 M20 15.5 V18 C20 19.1 19.1 20 18 20 H15.5 M8.5 20 H6 C4.9 20 4 19.1 4 18 V15.5 M7.5 12 H16.5", "", 1.8),
        ["user"] = (Circle(12, 8, 3.8) + " M4.5 20.5 C4.5 16.4 7.9 13.8 12 13.8 C16.1 13.8 19.5 16.4 19.5 20.5", "", 1.8),
        ["code"] = ("M8 8 L3.5 12 L8 16 M16 8 L20.5 12 L16 16 M13.8 5 L10.2 19", "", 1.9),
        ["tabs-box"] = (RRect(4.5, 4.5, 15, 15, 5), "", 1.9),
    };

    static readonly Dictionary<string, string> Glyphs = new()
    {
        ["✕"] = "close", ["✖"] = "close", ["⬇"] = "download", ["↓"] = "download", ["←"] = "arrow-left", ["→"] = "arrow-right",
        ["⌕"] = "search", ["🕶"] = "incognito", ["🕘"] = "clock", ["◷"] = "clock", ["🎧"] = "headphones", ["♫"] = "headphones",
        ["▶"] = "play", ["▷"] = "play", ["🚫"] = "block", ["⊘"] = "block", ["⏭"] = "skip-next", ["⏮"] = "skip-prev",
        ["↺"] = "refresh", ["↻"] = "refresh", ["⟳"] = "refresh", ["🛡"] = "shield", ["◇"] = "shield", ["⚙"] = "sliders",
        ["›"] = "chevron-right", ["⌄"] = "chevron-down", ["⌃"] = "chevron-up", ["↗"] = "arrow-up-right", ["🗑"] = "trash",
        ["⋮"] = "more-v", ["⋯"] = "more-h", ["🔒"] = "lock", ["🔐"] = "lock", ["🍪"] = "cookie", ["📋"] = "list", ["≡"] = "list",
        ["⌂"] = "home", ["🏠"] = "home", ["🧹"] = "sparkle", ["✧"] = "sparkle", ["◈"] = "sparkle", ["🤖"] = "sparkle",
        ["▣"] = "tv", ["📺"] = "tv", ["＋"] = "plus", ["➕"] = "plus", ["+"] = "plus", ["🎬"] = "film", ["🎞"] = "film", ["▤"] = "film",
        ["📱"] = "phone", ["▯"] = "phone", ["📶"] = "signal", ["⌁"] = "signal", ["🔋"] = "bolt", ["⚡"] = "bolt", ["🔔"] = "bell", ["♧"] = "bell",
        ["▢"] = "tabs", ["□"] = "tabs", ["⧉"] = "tabs", ["✎"] = "edit", ["📁"] = "folder", ["▱"] = "folder", ["💾"] = "save",
        ["📦"] = "package", ["📉"] = "trend-down", ["↘"] = "trend-down", ["🖼"] = "image", ["▧"] = "image",
        ["🎨"] = "theme", ["🌈"] = "theme", ["◐"] = "theme", ["◉"] = "theme", ["ⓘ"] = "info", ["i"] = "info", ["☆"] = "star", ["★"] = "star-fill",
        ["⎘"] = "copy", ["✓"] = "check", ["⌫"] = "backspace", ["⏸"] = "pause", ["📰"] = "news", ["🗞"] = "news", ["⚠"] = "warning",
        ["📷"] = "camera", ["🎤"] = "mic", ["☑"] = "check-square", ["☐"] = "square", ["●"] = "dot", ["○"] = "dot-empty",
        ["📄"] = "news", ["◎"] = "camera", ["♪"] = "headphones", ["⛶"] = "fullscreen", ["⤢"] = "fullscreen", ["↶"] = "undo", ["🌐"] = "globe", ["⌂ "] = "home", ["◧"] = "tv"
    };

    public static string? Resolve(string? nameOrGlyph)
    {
        if (string.IsNullOrEmpty(nameOrGlyph)) return null;
        if (Set.ContainsKey(nameOrGlyph)) return nameOrGlyph;
        var g = nameOrGlyph.Trim();
        g = g.TrimEnd('\uFE0F', '\uFE0E');
        return Glyphs.TryGetValue(g, out var n) ? n : null;
    }

    public static View Create(string nameOrGlyph, double size = 22, Color? tint = null, string? lightKey = null, string? darkKey = null)
    {
        var name = Resolve(nameOrGlyph);
        if (name == null)
        {
            var l = new Label { Text = nameOrGlyph, FontSize = size * 0.85, HorizontalTextAlignment = TextAlignment.Center, VerticalOptions = LayoutOptions.Center, TextColor = tint ?? Tokens.Get("Accent") };
            return l;
        }
        return new IconView(name, size, tint, lightKey, darkKey);
    }

    public static Border Tile(string nameOrGlyph, double box = 36, double icon = 20, Color? tint = null)
    {
        var accent = tint ?? Tokens.Get("Accent");
        var tile = new Border
        {
            WidthRequest = box, HeightRequest = box, Padding = 0, StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = box * 0.34 },
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
            Content = new Grid { Children = { Create(nameOrGlyph, icon, accent) }, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
        };
        if (tint == null) Tokens.Themed(tile, Border.BackgroundColorProperty, "AccentTintLight", "AccentTintDark");
        else tile.BackgroundColor = tint.WithAlpha(.14f);
        return tile;
    }

    public static Border Chip(string icon, string text, Action tap)
    {
        var label = new Label { Text = text, FontSize = 12, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
        Tokens.Themed(label, Label.TextColorProperty, "TextLight", "TextDark");
        var chip = new Border
        {
            HeightRequest = 46, StrokeThickness = 1, StrokeShape = new RoundRectangle { CornerRadius = 16 }, Padding = new Thickness(6, 0),
            Content = new HorizontalStackLayout { Spacing = 7, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, Children = { Create(icon, 18, Tokens.Get("Accent")), label } }
        };
        Tokens.Themed(chip, Border.BackgroundColorProperty, "ElevatedLight", "ElevatedDark");
        Tokens.ThemedBrush(chip, Border.StrokeProperty, "BorderLight", "BorderDark");
        var t = new TapGestureRecognizer();
        t.Tapped += async (_, _) => { _ = FluentMotion.PressAsync(chip, .96); try { tap(); } catch { } await Task.CompletedTask; };
        chip.GestureRecognizers.Add(t);
        return chip;
    }

    public static (Border Pill, Func<bool, Task> SetOpen) ExpandIndicator()
    {
        var icon = new IconView("chevron-down", 17, null, "MutedLight", "MutedDark");
        var pill = new Border
        {
            WidthRequest = 32, HeightRequest = 32, Padding = 0, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 16 },
            VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center,
            Content = new Grid { Children = { icon }, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center }
        };
        Tokens.Themed(pill, Border.BackgroundColorProperty, "ElevatedLight", "ElevatedDark");
        async Task SetOpen(bool open)
        {
            if (open) { pill.BackgroundColor = Tokens.Get(SurfPlayDesign.Dark ? "AccentTintDark" : "AccentTintLight"); icon.Tint = Tokens.Get("Accent"); }
            else { Tokens.Themed(pill, Border.BackgroundColorProperty, "ElevatedLight", "ElevatedDark"); icon.Tint = null; }
            icon.Invalidate();
            await icon.RotateTo(open ? 180 : 0, 240, Easing.CubicOut);
        }
        return (pill, SetOpen);
    }

    internal static PathF? Build(string d)
    {
        if (string.IsNullOrWhiteSpace(d)) return null;
        lock (Cache)
        {
            if (Cache.TryGetValue(d, out var p)) return p;
            try { p = ParsePath(d); } catch { p = null; }
            Cache[d] = p;
            return p;
        }
    }
    static readonly Dictionary<string, PathF?> Cache = new();

    static PathF ParsePath(string d)
    {
        var path = new PathF();
        var t = Regex.Matches(d, @"[MLHVCZ]|-?\d*\.?\d+").Select(m => m.Value).ToArray();
        var i = 0; var cmd = ' '; float x = 0, y = 0;
        float N() => float.Parse(t[i++], CultureInfo.InvariantCulture);
        while (i < t.Length)
        {
            if (char.IsLetter(t[i][0])) { cmd = t[i][0]; i++; if (cmd == 'Z') { path.Close(); continue; } }
            switch (cmd)
            {
                case 'M': x = N(); y = N(); path.MoveTo(x, y); cmd = 'L'; break;
                case 'L': x = N(); y = N(); path.LineTo(x, y); break;
                case 'H': x = N(); path.LineTo(x, y); break;
                case 'V': y = N(); path.LineTo(x, y); break;
                case 'C':
                    var x1 = N(); var y1 = N(); var x2 = N(); var y2 = N(); x = N(); y = N();
                    path.CurveTo(x1, y1, x2, y2, x, y); break;
                default: i++; break;
            }
        }
        return path;
    }
    internal static (string S, string Fill, double W) Spec(string name) => Set[name];

    static readonly List<WeakReference<IconView>> Live = new();
    static bool _hooked;
    internal static void Track(IconView v)
    {
        lock (Live)
        {
            if (Live.Count > 600) Live.RemoveAll(w => !w.TryGetTarget(out _));
            Live.Add(new WeakReference<IconView>(v));
        }
        if (!_hooked && Application.Current != null)
        {
            _hooked = true;
            Application.Current.RequestedThemeChanged += (_, _) => RefreshAll();
        }
    }
    public static void RefreshAll()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            lock (Live)
            {
                for (var i = Live.Count - 1; i >= 0; i--)
                {
                    if (!Live[i].TryGetTarget(out var v)) { Live.RemoveAt(i); continue; }
                    try { v.Invalidate(); } catch { }
                }
            }
        });
    }
}

public sealed class IconView : GraphicsView, IDrawable
{
    string _name;
    readonly string? _lightKey, _darkKey;

    public void SetName(string name) { _name = name; Invalidate(); }

    public Color? Tint { get; set; }

    public IconView(string name, double size = 22, Color? tint = null, string? lightKey = null, string? darkKey = null)
    {
        _name = name; Tint = tint; _lightKey = lightKey; _darkKey = darkKey;
        WidthRequest = size; HeightRequest = size;
        HorizontalOptions = LayoutOptions.Center; VerticalOptions = LayoutOptions.Center;
        InputTransparent = true;
        Drawable = this;
        Icons.Track(this);
    }

    Color Resolve()
    {
        if (Tint != null) return Tint;
        if (_lightKey != null && _darkKey != null) return Tokens.Get(SurfPlayDesign.Dark ? _darkKey : _lightKey);
        return Tokens.Get("Accent");
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        try
        {
            var (s, fill, w) = Icons.Spec(_name);
            var color = Resolve();
            var k = Math.Min(dirtyRect.Width, dirtyRect.Height) / 24f;
            canvas.SaveState();
            canvas.Scale(k, k);
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeLineJoin = LineJoin.Round;
            canvas.StrokeSize = (float)w;
            canvas.StrokeColor = color;
            canvas.FillColor = color;
            var fp = Icons.Build(fill);
            if (fp != null) canvas.FillPath(fp);
            var sp = Icons.Build(s);
            if (sp != null) canvas.DrawPath(sp);
            canvas.RestoreState();
        }
        catch { }
    }
}

public sealed class IconButton : Border
{
    readonly IconView _icon;
    public event EventHandler? Clicked;

    public IconButton(string icon, double size = 22, double box = 44, Color? tint = null, string? lightKey = "TextLight", string? darkKey = "TextDark", Color? background = null)
    {
        WidthRequest = box; HeightRequest = box; Padding = 0; StrokeThickness = 0;
        StrokeShape = new RoundRectangle { CornerRadius = box / 2 };
        BackgroundColor = background ?? Colors.Transparent;
        HorizontalOptions = LayoutOptions.Center; VerticalOptions = LayoutOptions.Center;
        _icon = new IconView(Icons.Resolve(icon) ?? "dot", size, tint, lightKey, darkKey);
        Content = new Grid { Children = { _icon }, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => { _ = FluentMotion.PressAsync(this, .88); Clicked?.Invoke(this, EventArgs.Empty); };
        GestureRecognizers.Add(tap);
    }

    public void SetIcon(string icon) => _icon.SetName(Icons.Resolve(icon) ?? "dot");
}
