using System.Collections.ObjectModel;
using Label = Microsoft.Maui.Controls.Label;

namespace SurfPlay;

public class BrowserHistoryPage : ContentPage
{
    readonly ObservableCollection<FeedItem> _items = new();
    readonly List<FeedItem> _allItems = new();
    readonly SearchBar _search = new() { Placeholder = "Search history", Margin = new Thickness(12, 0, 12, 8) };
    readonly Label _empty = new() { Text = "No browsing history", HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, TextColor = Colors.Gray, IsVisible = false };

    public BrowserHistoryPage()
    {
        SurfPlayDesign.ApplyPage(this);
        SurfPlayDesign.StyleSearch(_search);
        var back = new IconButton("arrow-left", 24);
        back.Clicked += async (_, _) => { if (Navigation.ModalStack.Count > 0) await Navigation.PopModalAsync(); };
        var clear = new Button { Text = "Clear all", BackgroundColor = Color.FromArgb("#E5484D"), TextColor = Colors.White, FontSize = 12, FontAttributes = FontAttributes.Bold, CornerRadius = 15, HeightRequest = 36, Padding = new Thickness(13, 0), VerticalOptions = LayoutOptions.Center };
        clear.Clicked += OnClearAll;
        var head = new Grid { Padding = new Thickness(14, 12, 14, 8), ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        head.Add(back, 0, 0);
        head.Add(SurfPlayDesign.Heading("History", 27), 1, 0);
        head.Add(clear, 2, 0);

        var list = new CollectionView { ItemsSource = _items, SelectionMode = SelectionMode.Single };
        _search.TextChanged += (_, _) => ApplyFilter();
        list.ItemTemplate = new DataTemplate(() =>
        {
            var t = new Label { MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation, FontAttributes = FontAttributes.Bold, FontSize = 15 };
            t.SetBinding(Label.TextProperty, nameof(FeedItem.Title));
            var u = new Label { MaxLines = 1, LineBreakMode = LineBreakMode.MiddleTruncation, FontSize = 12 };
            Tokens.Themed(u, Label.TextColorProperty, "Accent", "Accent");
            u.SetBinding(Label.TextProperty, nameof(FeedItem.Id));
            var tm = new Label { FontSize = 11, TextColor = Colors.Gray };
            tm.SetBinding(Label.TextProperty, new Binding(nameof(FeedItem.PublishedLocal), stringFormat: "{0:dd MMM, hh:mm tt}"));
            var col = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
            col.Add(t); col.Add(u); col.Add(tm);
            var del = new IconButton("close", 16, 40, null, "MutedLight", "MutedDark") { VerticalOptions = LayoutOptions.Center };
            del.Clicked += (s, _) => { if (((View)s!).BindingContext is FeedItem f) { Store.Remove("bhist", f.Id); _allItems.RemoveAll(x => x.Id == f.Id); _items.Remove(f); _empty.IsVisible = _items.Count == 0; } };
            var g = new Grid { Padding = new Thickness(13, 10), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
            g.Add(col, 0, 0); g.Add(del, 1, 0);
            var card = new Border { Margin = new Thickness(8, 4), Padding = 0, Content = g };
            SurfPlayDesign.ApplyCard(card, 18, true);
            return card;
        });
        list.SelectionChanged += async (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is not FeedItem f) return;
            list.SelectedItem = null;
            if (Navigation.ModalStack.Count > 0) await Navigation.PopModalAsync();
            if (App.BrowserPage != null) App.BrowserPage.Navigate(f.Id);
        };

        var body = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) }, RowSpacing = 10, Padding = new Thickness(12, 8, 12, 14) };
        body.Add(head, 0, 0);
        var searchCard = new Border { Padding = new Thickness(10, 0), Margin = new Thickness(6, 0, 6, 2), Content = _search };
        SurfPlayDesign.ApplyCard(searchCard, 18, false);
        body.Add(searchCard, 0, 1);
        body.Add(list, 0, 2);
        body.Add(_empty, 0, 2);
        Content = body;
        Reload();
    }

    void Reload()
    {
        _allItems.Clear();
        _allItems.AddRange(Store.Load("bhist").OrderByDescending(x => x.Published));
        ApplyFilter();
    }

    void ApplyFilter()
    {
        var q = _search.Text?.Trim() ?? "";
        _items.Clear();
        foreach (var f in _allItems.Where(x => q.Length == 0 || x.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                     x.Id.Contains(q, StringComparison.OrdinalIgnoreCase) || x.Channel.Contains(q, StringComparison.OrdinalIgnoreCase)))
            _items.Add(f);
        _empty.Text = _allItems.Count == 0 ? "No browsing history" : "No matches found";
        _empty.IsVisible = _items.Count == 0;
    }

    async void OnClearAll(object? s, EventArgs e)
    {
        if (_items.Count == 0) return;
        if (!await PremiumDialog.ConfirmAsync(this, "Clear history", "All browser history will be deleted. Continue?", "Yes, delete", "No", true)) return;
        Store.Save("bhist", new());
        _allItems.Clear();
        App.BrowserPage?.ClearWebHistory();
        Reload();
    }

    protected override bool OnBackButtonPressed()
    {
        if (Navigation.ModalStack.Count > 0) { _ = Navigation.PopModalAsync(); return true; }
        return base.OnBackButtonPressed();
    }
}
