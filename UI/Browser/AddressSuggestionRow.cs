namespace SurfPlay;

public sealed class AddressSuggestionRow : Grid
{
    static readonly Color TitleLight = Color.FromArgb("#141A2A"), TitleDark = Color.FromArgb("#F2F5FF");
    static readonly Color UrlLight = Color.FromArgb("#4B5870"), UrlDark = Color.FromArgb("#B4BED3");
    static readonly Color MatchLight = Color.FromArgb("#1B5BD8"), MatchDark = Color.FromArgb("#8FB4FF");
    static readonly Color BadgeLight = Color.FromArgb("#5B6B88"), BadgeDark = Color.FromArgb("#9FB0D0");
    static readonly Color PressLight = Color.FromArgb("#EAF0FC"), PressDark = Color.FromArgb("#26314A");

    readonly ContentView _glyph = new() { VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center };
    readonly Label _title = new() { FontSize = 14, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation };
    readonly Label _url = new() { FontSize = 11, MaxLines = 1, LineBreakMode = LineBreakMode.TailTruncation };
    readonly Label _badge = new() { FontSize = 9, FontAttributes = FontAttributes.Bold, CharacterSpacing = 0.8, VerticalOptions = LayoutOptions.Center };
    string _target = "";

    public AddressSuggestionRow(Action<string> open)
    {
        Padding = new Thickness(10, 8);
        ColumnSpacing = 10;
        MinimumHeightRequest = 48;
        ColumnDefinitions.Add(new ColumnDefinition(new GridLength(26)));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        var text = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { _title, _url } };
        this.Add(_glyph, 0, 0);
        this.Add(text, 1, 0);
        this.Add(_badge, 2, 0);

        _title.SetAppThemeColor(Label.TextColorProperty, TitleLight, TitleDark);
        _url.SetAppThemeColor(Label.TextColorProperty, UrlLight, UrlDark);
        _badge.SetAppThemeColor(Label.TextColorProperty, BadgeLight, BadgeDark);
        SemanticProperties.SetHint(this, "Opens this suggestion");

        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            BackgroundColor = ThemePalette.IsDark ? PressDark : PressLight;
            open(_target);
            await Task.Delay(120);
            BackgroundColor = Colors.Transparent;
        };
        GestureRecognizers.Add(tap);
        IsVisible = false;
    }

    public void Bind(AddressSuggestion s, string[] tokens)
    {
        _target = s.Url;
        var dark = ThemePalette.IsDark;
        var normalTitle = dark ? TitleDark : TitleLight;
        var normalUrl = dark ? UrlDark : UrlLight;
        var match = dark ? MatchDark : MatchLight;

        _glyph.Content = Icons.Create(s.Kind switch { SuggestionKind.Search => "search", SuggestionKind.Go => "arrow-up-right", SuggestionKind.Bookmark => "star-fill", SuggestionKind.RecentSearch => "clock", SuggestionKind.Paste => "clipboard", SuggestionKind.CopyLink => "copy", SuggestionKind.ShareLink => "arrow-up-right", _ => "clock" }, 19, match);
        _badge.Text = s.Kind switch { SuggestionKind.Bookmark => "BOOKMARK", SuggestionKind.History => "HISTORY", SuggestionKind.RecentSearch => "RECENT SEARCH", _ => "" };
        _badge.IsVisible = _badge.Text.Length > 0;

        var highlight = s.Kind is SuggestionKind.Bookmark or SuggestionKind.History or SuggestionKind.RecentSearch ? tokens : Array.Empty<string>();
        _title.FormattedText = Highlight(s.Title, highlight, normalTitle, match);
        _url.FormattedText = Highlight(s.Display, highlight, normalUrl, match);
        _url.IsVisible = !string.IsNullOrEmpty(s.Display);
        SemanticProperties.SetDescription(this, s.Title + ". " + s.Display);
        BackgroundColor = Colors.Transparent;
        IsVisible = true;
    }

    static FormattedString Highlight(string text, string[] tokens, Color normal, Color match)
    {
        var fs = new FormattedString();
        var pos = 0;
        foreach (var (start, length) in AddressSuggester.MatchRanges(text, tokens))
        {
            if (start > pos) fs.Spans.Add(new Span { Text = text[pos..start], TextColor = normal });
            fs.Spans.Add(new Span { Text = text.Substring(start, length), TextColor = match, FontAttributes = FontAttributes.Bold });
            pos = start + length;
        }
        if (pos < text.Length || fs.Spans.Count == 0) fs.Spans.Add(new Span { Text = text[pos..], TextColor = normal });
        return fs;
    }
}
