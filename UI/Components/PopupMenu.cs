using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public sealed record PopupItem(string Icon, string Text, Func<Task> Action, bool Enabled = true, bool DividerBefore = false);
public sealed record PopupHeader(string Title, string Subtitle, string? ImageUrl = null);

public static class PopupMenu
{
    static bool Dark => ThemePalette.IsDark;
    static Color Surface => Tokens.Get(Dark ? "SurfaceDark" : "SurfaceLight");
    static Color Text => Tokens.Get(Dark ? "TextDark" : "TextLight");
    static Color Muted => Tokens.Get(Dark ? "MutedDark" : "MutedLight");
    static Color BorderCol => Tokens.Get(Dark ? "BorderDark" : "BorderLight");

    public static async Task ShowAsync(Page host, IReadOnlyList<PopupItem> items, PopupHeader? header = null, bool bottomRight = false)
    {
        if (items.Count == 0) return;
        var nav = host.Navigation;
        var page = new ContentPage { BackgroundColor = Colors.Transparent };
        var root = new Grid { BackgroundColor = Color.FromArgb("#66090B14"), Opacity = 0 };
        var stack = new VerticalStackLayout { Spacing = 0 };
        Func<Task>? chosen = null;
        var closing = false;

        async Task CloseAsync()
        {
            if (closing) return;
            closing = true;
            try
            {
                await root.FadeTo(0, 120, Easing.CubicIn);
                if (nav.ModalStack.Contains(page)) await nav.PopModalAsync(false);
            }
            catch { }
            if (chosen != null) { try { await chosen(); } catch { } }
        }

        if (header != null) { stack.Add(HeaderView(header)); stack.Add(Divider()); }
        foreach (var item in items)
        {
            if (item.DividerBefore) stack.Add(Divider());
            var it = item;
            stack.Add(RowView(it, async () => { chosen = it.Action; await CloseAsync(); }));
        }

        var display = DeviceDisplay.MainDisplayInfo;
        var maxHeight = display.Height / display.Density * 0.72;
        var width = Math.Min(display.Width / display.Density - 56, 380);
        var card = new Border
        {
            StrokeShape = new RoundRectangle { CornerRadius = 26 }, Stroke = BorderCol, StrokeThickness = 1,
            BackgroundColor = Surface, Padding = new Thickness(0, 8),
            Shadow = new Shadow { Brush = Brush.Black, Opacity = .30f, Radius = 28, Offset = new Point(0, 10) },
            Content = Fit.Scroll(stack, maxHeight)
        };
        if (bottomRight)
        {
            card.HorizontalOptions = LayoutOptions.End; card.VerticalOptions = LayoutOptions.End;
            card.Margin = new Thickness(0, 0, 14, 84); card.WidthRequest = Math.Min(width, 270);
        }
        else
        {
            card.HorizontalOptions = LayoutOptions.Center; card.VerticalOptions = LayoutOptions.Center;
            card.Margin = new Thickness(28); card.WidthRequest = width;
        }
        card.GestureRecognizers.Add(new TapGestureRecognizer());
        var outside = new TapGestureRecognizer();
        outside.Tapped += async (_, _) => await CloseAsync();
        root.GestureRecognizers.Add(outside);
        root.Add(card);
        page.Content = root;
        await nav.PushModalAsync(page, false);
        await root.FadeTo(1, 140, Easing.CubicOut);
    }

    static View Divider() => new BoxView { HeightRequest = 1, Color = BorderCol, Margin = new Thickness(0, 6) };

    static View HeaderView(PopupHeader h)
    {
        var grid = new Grid { Padding = new Thickness(18, 12, 18, 6), ColumnSpacing = 14, ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
        var hasImage = !string.IsNullOrEmpty(h.ImageUrl) && Uri.TryCreate(h.ImageUrl, UriKind.Absolute, out _);
        if (hasImage)
            grid.Add(new Border
            {
                StrokeShape = new RoundRectangle { CornerRadius = 8 }, Stroke = Colors.Transparent, WidthRequest = 84, HeightRequest = 58,
                BackgroundColor = Color.FromArgb("#22808080"), VerticalOptions = LayoutOptions.Center,
                Content = new Image { Source = ImageSource.FromUri(new Uri(h.ImageUrl!)), Aspect = Aspect.AspectFill }
            }, 0, 0);
        else grid.ColumnDefinitions[0].Width = new GridLength(0);
        grid.Add(new VerticalStackLayout
        {
            Spacing = 3, VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = h.Title, FontSize = 14, FontAttributes = FontAttributes.Bold, TextColor = Text, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation },
                new Label { Text = h.Subtitle, FontSize = 12, TextColor = Muted, MaxLines = 1, LineBreakMode = LineBreakMode.MiddleTruncation }
            }
        }, 1, 0);
        return grid;
    }

    static View RowView(PopupItem item, Func<Task> choose)
    {
        var row = new Grid
        {
            Padding = new Thickness(20, 13), ColumnSpacing = 14, Opacity = item.Enabled ? 1 : 0.4,
            ColumnDefinitions = { new ColumnDefinition(new GridLength(30)), new ColumnDefinition(GridLength.Star) }
        };
        row.Add(Icons.Create(item.Icon, 21, Text), 0, 0);
        row.Add(new Label { Text = item.Text, FontSize = 16, TextColor = Text, VerticalOptions = LayoutOptions.Center }, 1, 0);
        SemanticProperties.SetDescription(row, item.Text);
        if (item.Enabled)
        {
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) => await choose();
            row.GestureRecognizers.Add(tap);
        }
        return row;
    }
}
