using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public static class Sheet
{
    public static async Task Show(Page host, string title, Func<Func<Task>, View> build, View? headerAction = null, string? subtitle = null)
    {
        if (host.Navigation.ModalStack.LastOrDefault() is SheetPage) return;
        var page = new SheetPage(title, subtitle, headerAction, build);
        await host.Navigation.PushModalAsync(page, false);
        await page.Closed;
    }

    public static async Task<int> Pick(Page host, string title, IList<string> items)
    {
        var result = -1;
        await Show(host, title, close =>
        {
            var list = new VerticalStackLayout { Spacing = 2 };
            for (var i = 0; i < items.Count; i++)
            {
                var k = i;
                var b = new Button
                {
                    Text = items[i], BackgroundColor = Colors.Transparent, FontSize = 15, CornerRadius = 12, HeightRequest = 48,
                    HorizontalOptions = LayoutOptions.Fill
                };
                Tokens.Themed(b, Button.TextColorProperty, "TextLight", "TextDark");
                b.Clicked += async (_, _) => { result = k; await close(); };
                list.Add(b);
            }
            return list;
        });
        return result;
    }

    sealed class SheetPage : ContentPage
    {
        readonly Border _panel;
        readonly ScrollView _scroll;
        readonly BoxView _scrim;
        readonly TaskCompletionSource _closed = new();
        bool _closing, _shown;

        public Task Closed => _closed.Task;

        public SheetPage(string title, string? subtitle, View? headerAction, Func<Func<Task>, View> build)
        {
            BackgroundColor = Colors.Transparent;

            _scrim = new BoxView { Color = Color.FromArgb("#66000000"), Opacity = 0 };
            _scrim.GestureRecognizers.Add(Tap(CloseAsync));

            var titleLabel = new Label { Text = title, FontAttributes = FontAttributes.Bold, FontSize = 19, CharacterSpacing = -.2, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation, VerticalOptions = LayoutOptions.Center };
            Tokens.Themed(titleLabel, Label.TextColorProperty, "TextLight", "TextDark");
            var titles = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { titleLabel } };
            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                var sub = new Label { Text = subtitle, FontSize = 12, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation };
                Tokens.Themed(sub, Label.TextColorProperty, "MutedLight", "MutedDark");
                titles.Add(sub);
            }
            var header = new Grid { Padding = new Thickness(18, 2, 12, 8), ColumnSpacing = 10, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            header.Add(titles, 0, 0);
            if (headerAction != null) header.Add(headerAction, 1, 0);

            var handle = new BoxView { WidthRequest = 36, HeightRequest = 4, CornerRadius = 2, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 0, 0, 8), Opacity = 0.35 };
            Tokens.Themed(handle, BoxView.ColorProperty, "MutedLight", "MutedDark");

            _scroll = Fit.Scroll(build(CloseAsync), 420);

            _panel = new Border
            {
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(24, 24, 24, 24) },
                StrokeThickness = 1,
                Margin = new Thickness(18, 16, 18, 24),
                Padding = new Thickness(8, 12, 8, 12),
                MaximumWidthRequest = 380,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.End,
                Content = new VerticalStackLayout { Spacing = 4, Children = { handle, header, _scroll } }
            };
            SurfPlayDesign.ApplyCard(_panel, 25, true);
            _panel.Shadow = new Shadow { Brush = Brush.Black, Opacity = 0.25f, Radius = 24, Offset = new Point(0, -4) };
            _panel.GestureRecognizers.Add(Tap(() => Task.CompletedTask));

            var root = new Grid();
            root.Add(_scrim);
            root.Add(_panel);
            Content = root;
            SizeChanged += (_, _) =>
            {
                if (Height > 0) _scroll.MaximumHeightRequest = Math.Clamp(Height * 0.6, 160, 520);
            };
        }

        static TapGestureRecognizer Tap(Func<Task> act)
        {
            var t = new TapGestureRecognizer();
            t.Tapped += async (_, _) => { try { await act(); } catch { } };
            return t;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (_shown) return;
            _shown = true;
            _panel.TranslationY = 80;
            _panel.Opacity = 0;
            _panel.Scale = 0.975;
            await Task.WhenAll(_scrim.FadeTo(1, 330, Easing.CubicOut), _panel.FadeTo(1, 360, Easing.CubicOut), _panel.TranslateTo(0, 0, 410, Easing.CubicOut), _panel.ScaleTo(1, 410, Easing.CubicOut));
        }

        async Task CloseAsync()
        {
            if (_closing) return;
            _closing = true;
            try { await Task.WhenAll(_scrim.FadeTo(0, 260, Easing.CubicIn), _panel.TranslateTo(0, 72, 290, Easing.CubicIn), _panel.FadeTo(0, 260, Easing.CubicIn), _panel.ScaleTo(0.985, 290, Easing.CubicIn)); } catch { }
            try { if (Navigation.ModalStack.Contains(this)) await Navigation.PopModalAsync(false); } catch { }
            _closed.TrySetResult();
        }

        protected override bool OnBackButtonPressed() { _ = CloseAsync(); return true; }

        protected override void OnDisappearing()
        {
            base.OnDisappearing();
            _closed.TrySetResult();
        }
    }
}
