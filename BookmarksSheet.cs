using Microsoft.Maui.Controls.Shapes;
using Label = Microsoft.Maui.Controls.Label;

namespace SurfPlay;

public static class BookmarksSheet
{
    public static Task Show(Page host, Func<(string Url, string Title)?> current, Action<string> open)
    {
        var rows = new VerticalStackLayout { Spacing = 0 };
        var empty = new Label
        {
            Text = "No bookmarks yet\nSave useful pages and they will appear here.",
            HorizontalTextAlignment = TextAlignment.Center, FontSize = 13, Margin = new Thickness(20, 28), IsVisible = false
        };
        Tokens.Themed(empty, Label.TextColorProperty, "MutedLight", "MutedDark");
        var clear = new Button { Text = "Clear all bookmarks", BackgroundColor = Colors.Transparent, TextColor = Color.FromArgb("#E5484D"), FontSize = 12, HeightRequest = 40 };

        var add = new Button { Text = "＋ Add this page", FontSize = 12, HeightRequest = 38, Padding = new Thickness(14, 0), CornerRadius = 18, VerticalOptions = LayoutOptions.Center };
        SurfPlayDesign.StyleButton(add, primary: true, compact: true);

        Func<Task>? close = null;

        void Reload()
        {
            rows.Clear();
            var items = Store.Load("bm");
            foreach (var f in items) rows.Add(Row(f));
            empty.IsVisible = items.Count == 0;
            clear.IsVisible = items.Count > 0;
        }

        View Row(FeedItem f)
        {
            var host = Uri.TryCreate(f.Id, UriKind.Absolute, out var u) ? u.Host : "";
            var name = string.IsNullOrWhiteSpace(f.Title) ? (host.Length > 0 ? host : f.Id) : f.Title;
            if (string.IsNullOrWhiteSpace(name)) name = "Saved page";

            var letter = new Label { Text = name.Trim().Substring(0, 1).ToUpperInvariant(), FontSize = 16, FontAttributes = FontAttributes.Bold, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
            var icon = new Image { WidthRequest = 24, HeightRequest = 24, Aspect = Aspect.AspectFit, IsVisible = false, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
            var badge = new Border
            {
                StrokeShape = new RoundRectangle { CornerRadius = 12 }, StrokeThickness = 0, WidthRequest = 40, HeightRequest = 40,
                BackgroundColor = Tokens.Get("Accent"), VerticalOptions = LayoutOptions.Center,
                Content = new Grid { Children = { letter, icon } }
            };
            Tokens.Themed(badge, Border.BackgroundColorProperty, "Accent", "Accent");
            Favicons.Load(f.Id, src =>
            {
                icon.Source = src; icon.IsVisible = true; letter.IsVisible = false;
                badge.BackgroundColor = Colors.White;
                badge.Stroke = Color.FromArgb("#1F000000"); badge.StrokeThickness = 1;
            });

            var title = new Label { Text = name, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation, FontAttributes = FontAttributes.Bold, FontSize = 15 };
            Tokens.Themed(title, Label.TextColorProperty, "TextLight", "TextDark");
            var url = new Label { Text = f.Id, MaxLines = 1, LineBreakMode = LineBreakMode.MiddleTruncation, FontSize = 12 };
            Tokens.Themed(url, Label.TextColorProperty, "MutedLight", "MutedDark");

            var del = new IconButton("close", 16, 44, null, "MutedLight", "MutedDark") { VerticalOptions = LayoutOptions.Center };
            SemanticProperties.SetDescription(del, "Delete bookmark " + name);

            var g = new Grid { Padding = new Thickness(12, 8, 6, 8), ColumnSpacing = 13, MinimumHeightRequest = 60, ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            g.Add(badge, 0, 0);
            g.Add(new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { title, url } }, 1, 0);
            g.Add(del, 2, 0);
            SemanticProperties.SetDescription(g, "Open " + name);

            TapGestureRecognizer OpenTap()
            {
                var t = new TapGestureRecognizer();
                t.Tapped += async (_, _) => { if (close != null) await close(); open(f.Id); };
                return t;
            }
            badge.GestureRecognizers.Add(OpenTap());
            ((VerticalStackLayout)g.Children[1]).GestureRecognizers.Add(OpenTap());

            del.Clicked += (_, _) => { Store.Remove("bm", f.Id); Reload(); };
            var card = new Border { Content = g, Padding = 0, Margin = new Thickness(8, 4) };
            SurfPlayDesign.ApplyCard(card, 17, false);
            return card;
        }

        add.Clicked += (_, _) =>
        {
            var page = current();
            if (page == null) { AppToast.Show("Open a website first, then add it.", ToastKind.Warning); return; }
            if (Store.Load("bm").Any(x => string.Equals(x.Id, page.Value.Url, StringComparison.OrdinalIgnoreCase))) { AppToast.Show("Already in your bookmarks.", ToastKind.Info); return; }
            var h = Uri.TryCreate(page.Value.Url, UriKind.Absolute, out var u) ? u.Host : "";
            Store.Add("bm", new FeedItem(page.Value.Url, string.IsNullOrWhiteSpace(page.Value.Title) ? h : page.Value.Title, h, "", default), 500);
            Reload();
            AppToast.Show("Bookmark added.", ToastKind.Success);
        };

        clear.Clicked += async (_, _) =>
        {
            if (!await PremiumDialog.ConfirmAsync(host, "Clear bookmarks", "All bookmarks will be deleted. Continue?", "Delete", "Cancel", true)) return;
            Store.Save("bm", new List<FeedItem>());
            Reload();
        };

        return Sheet.Show(host, "Bookmarks", c =>
        {
            close = c;
            Reload();
            return new VerticalStackLayout { Children = { rows, empty, clear } };
        }, headerAction: add);
    }
}
