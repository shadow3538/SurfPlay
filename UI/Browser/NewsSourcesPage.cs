using Microsoft.Maui.Controls.Shapes;

namespace SurfPlay;

public sealed class NewsSourcesPage : ContentPage
{
    static bool Dark => ThemePalette.IsDark;
    static Color Text => Tokens.Get(Dark ? "TextDark" : "TextLight");
    static Color Muted => Tokens.Get(Dark ? "MutedDark" : "MutedLight");
    static Color Line => Tokens.Get(Dark ? "BorderDark" : "BorderLight");
    static Color Card => Tokens.Get(Dark ? "SurfaceDark" : "SurfaceLight");

    readonly VerticalStackLayout _list = new() { Spacing = 6 };
    bool _changed;

    public NewsSourcesPage()
    {
        BackgroundColor = Tokens.Get(Dark ? "PageDark" : "PageLight");
        var title = new Label { Text = "News sources", FontSize = 26, FontAttributes = FontAttributes.Bold, TextColor = Text, VerticalOptions = LayoutOptions.Center };
        var close = new Button { Text = "Done", FontSize = 14, FontAttributes = FontAttributes.Bold, HeightRequest = 40, CornerRadius = 20, Padding = new Thickness(16, 0), BackgroundColor = Tokens.Get("Accent"), TextColor = Tokens.On(Tokens.Get("Accent")) };
        close.Clicked += async (_, _) => { try { await Navigation.PopModalAsync(false); } catch { } };
        var head = new Grid { Padding = new Thickness(18, 36, 18, 8), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        head.Add(title, 0, 0);
        head.Add(close, 1, 0);
        var root = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        root.Add(head, 0, 0);
        root.Add(new ScrollView { Content = new VerticalStackLayout { Padding = new Thickness(16, 4, 16, 40), Spacing = 6, Children = { _list } } }, 0, 1);
        Content = root;
        Disappearing += (_, _) => { if (_changed) App.BrowserPage?.ReloadArticles(); };
        Build();
    }

    void Build()
    {
        _list.Children.Clear();

        var master = Surface();
        var sw = new Switch { IsToggled = ArticleFeed.Enabled, VerticalOptions = LayoutOptions.Center };
        sw.Toggled += (_, e) => { ArticleFeed.Enabled = e.Value; _changed = true; };
        var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 10 };
        grid.Add(new VerticalStackLayout
        {
            Spacing = 2, VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = "Show top stories on start screen", FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Text },
                new Label { Text = "Off = no news is requested or shown.", FontSize = 12, TextColor = Muted }
            }
        }, 0, 0);
        grid.Add(sw, 1, 0);
        master.Content = grid;
        _list.Children.Add(master);

        var add = Surface();
        add.Content = new HorizontalStackLayout
        {
            Spacing = 12,
            Children =
            {
                Icons.Create("plus", 22, Tokens.Get("Accent")),
                new VerticalStackLayout
                {
                    Spacing = 2, VerticalOptions = LayoutOptions.Center,
                    Children =
                    {
                        new Label { Text = "Add a news website", FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Text },
                        new Label { Text = "Type its address, e.g. prothomalo.com", FontSize = 12, TextColor = Muted }
                    }
                }
            }
        };
        var addTap = new TapGestureRecognizer();
        addTap.Tapped += async (_, _) => await AddAsync();
        add.GestureRecognizers.Add(addTap);
        _list.Children.Add(add);

        foreach (var category in ArticleFeed.Categories().OrderBy(c => c == ArticleFeed.MySources ? 0 : 1))
        {
            _list.Children.Add(new Label { Text = category.ToUpperInvariant(), FontSize = 11, FontAttributes = FontAttributes.Bold, CharacterSpacing = 1.3, TextColor = Muted, Margin = new Thickness(6, 14, 6, 2) });
            var box = Surface();
            var rows = new VerticalStackLayout { Spacing = 0 };
            var sources = ArticleFeed.AllSources().Where(s => s.Category == category).ToList();
            for (var i = 0; i < sources.Count; i++)
            {
                if (i > 0) rows.Children.Add(new BoxView { HeightRequest = 1, Color = Line });
                rows.Children.Add(SourceRow(sources[i]));
            }
            box.Padding = new Thickness(14, 2);
            box.Content = rows;
            _list.Children.Add(box);
        }
    }

    View SourceRow(NewsSource source)
    {
        var sw = new Switch { IsToggled = ArticleFeed.IsSelected(source.Url), VerticalOptions = LayoutOptions.Center };
        sw.Toggled += (_, e) => { ArticleFeed.SetSelected(source.Url, e.Value); _changed = true; };
        var custom = source.Category == ArticleFeed.MySources;
        var grid = new Grid { Padding = new Thickness(0, 10), ColumnSpacing = 8, ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto) } };
        grid.Add(new VerticalStackLayout
        {
            Spacing = 1, VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = source.Name, FontSize = 15, TextColor = Text },
                new Label { Text = Uri.TryCreate(source.Url, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : source.Url, FontSize = 11, TextColor = Muted }
            }
        }, 0, 0);
        if (custom)
        {
            var remove = new ContentView { Padding = new Thickness(10), VerticalOptions = LayoutOptions.Center, Content = Icons.Create("close", 16, Muted) };
            SemanticProperties.SetDescription(remove, "Remove " + source.Name);
            var tap = new TapGestureRecognizer();
            tap.Tapped += async (_, _) =>
            {
                if (!await PremiumDialog.ConfirmAsync(this, "Remove source?", source.Name + " will be removed from your list.", "Remove", "Cancel", true)) return;
                ArticleFeed.RemoveCustom(source.Url);
                _changed = true;
                Build();
            };
            remove.GestureRecognizers.Add(tap);
            grid.Add(remove, 1, 0);
        }
        grid.Add(sw, 2, 0);
        return grid;
    }

    static Border Surface() => new()
    {
        StrokeShape = new RoundRectangle { CornerRadius = 18 }, StrokeThickness = 1, Stroke = Line,
        BackgroundColor = Card, Padding = new Thickness(16, 14)
    };

    async Task AddAsync()
    {
        var text = await PremiumDialog.PromptAsync(this, "Add a news website", "Type a website or feed address. SurfPlay finds the news feed for you.",
            "Add", "Cancel", "prothomalo.com", 200, Keyboard.Url);
        if (string.IsNullOrWhiteSpace(text)) return;
        AppToast.Show("Looking for the news feed…", ToastKind.Info);
        var (source, error) = await ArticleFeed.AddCustomAsync(text);
        if (source == null) { await PremiumDialog.InfoAsync(this, "Could not add it", error); return; }
        _changed = true;
        AppToast.Show(source.Name + " added", ToastKind.Success);
        Build();
    }
}
