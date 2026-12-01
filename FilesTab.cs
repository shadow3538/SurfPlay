using Label = Microsoft.Maui.Controls.Label;
using System.Collections.ObjectModel;
using Android.Content;
using Android.Provider;
using AndroidX.Media3.Common;
using AndroidX.Media3.DataSource;
using AndroidX.Media3.ExoPlayer.Hls;
using AndroidX.Media3.ExoPlayer.Source;

namespace SurfPlay;

public record FileItem(string Name, string Uri, string Mime, long Size, string Path = "")
{
    public DateTime Added { get; init; }
    public string Icon => Mime.StartsWith("video/") ? "🎬" : Mime.StartsWith("audio/") ? "🎧" : Mime.StartsWith("image/") ? "🖼" : "📄";
    public string Sub => MediaProbe.Mb(Size);
}

public class FilesTab : ContentPage
{
    readonly ObservableCollection<FileItem> _items = new();
    readonly Label _empty = new() { Text = "Nothing has been downloaded yet", TextColor = Colors.Gray, HorizontalOptions = LayoutOptions.Center, Margin = new Thickness(0, 40), IsVisible = false };

    public FilesTab(bool modal = false)
    {
        var dl = new Button { Text = "⬇ Download status", HorizontalOptions = LayoutOptions.Start, HeightRequest = 38, Margin = new Thickness(0, 8) };
        dl.Clicked += async (_, _) => { if (modal && Navigation.ModalStack.Count > 0) await Navigation.PopModalAsync(false); await NavigationService.OpenDownloads(); };
        var list = new CollectionView
        {
            ItemsSource = _items, SelectionMode = SelectionMode.Single,
            ItemTemplate = new DataTemplate(() =>
            {
                var ic = new ContentView { VerticalOptions = LayoutOptions.Center, WidthRequest = 34 };
                ic.BindingContextChanged += (_, _) => { if (ic.BindingContext is FileItem fi) ic.Content = Icons.Create(fi.Icon, 26, Tokens.Get("Accent")); };
                var n = new Label { FontAttributes = FontAttributes.Bold, FontSize = 14, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation };
                n.SetBinding(Label.TextProperty, nameof(FileItem.Name));
                var s = new Label { FontSize = 12, TextColor = Colors.Gray };
                s.SetBinding(Label.TextProperty, nameof(FileItem.Sub));
                var g = new Grid { Padding = new Thickness(14, 12), ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) } };
                g.Add(ic, 0, 0);
                g.Add(new VerticalStackLayout { Spacing = 3, Children = { n, s } }, 1, 0);
                var card = new Border { Margin = new Thickness(4, 5), StrokeThickness = 1,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 20 }, Content = g };
                GlassDesign.ApplyGlass(card);
                return card;
            })
        };
        list.SelectionChanged += async (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is not FileItem f) return;
            list.SelectedItem = null;
            await Open(f);
        };
        var root = new Grid { Padding = new Thickness(16, 10, 16, 18), RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        var head = new HorizontalStackLayout { Spacing = 4, Margin = new Thickness(0, 4, 0, 0) };
        if (modal)
        {
            var back = new IconButton("arrow-left", 24);
            back.Clicked += async (_, _) => { if (Navigation.ModalStack.Count > 0) await Navigation.PopModalAsync(); };
            head.Add(back);
        }
        head.Add(new Label { Text = "Your files", FontSize = 26, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center, Margin = modal ? default : new Thickness(4, 0, 0, 0) });
        root.Add(head, 0, 0);
        root.Add(dl, 0, 1);
        root.Add(_empty, 0, 2);
        root.Add(list, 0, 3);
        Content = root;
    }

    protected override void OnAppearing() { base.OnAppearing(); Load(); }

    void Load()
    {
        _items.Clear();
        foreach (var item in LibraryFiles.List()) _items.Add(item);
        _empty.IsVisible = _items.Count == 0;
    }

    async Task Open(FileItem f)
    {
        var k = await Sheet.Pick(this, f.Name, new[] { "▶ Open / Play", "📤 Share", "🗑 Delete" });
        var ctx = Platform.AppContext;
        if (k == 0)
        {
            var shareable = LibraryFiles.ShareableUri(f);
            if (shareable == null)
            {
                await PremiumDialog.InfoAsync(this, "Could not open", "Android could not prepare this file for another app. Check SurfPlay storage access.");
                return;
            }
            var view = new Intent(Intent.ActionView);
            view.SetDataAndType(shareable, string.IsNullOrWhiteSpace(f.Mime) ? "*/*" : f.Mime);
            view.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            var chooser = Intent.CreateChooser(view, "Open with");
            chooser!.AddFlags(ActivityFlags.NewTask | ActivityFlags.GrantReadUriPermission);
            try { ctx.StartActivity(chooser); }
            catch { await PremiumDialog.InfoAsync(this, "Could not open", "No compatible app was found to open this file."); }
        }
        else if (k == 1)
        {
            var it = new Intent(Intent.ActionSend);
            it.SetType(f.Mime);
            var shareUri = LibraryFiles.ShareableUri(f);
            if (shareUri == null) { AppToast.Show("This file cannot be shared right now.", ToastKind.Warning); return; }
            it.PutExtra(Intent.ExtraStream, shareUri);
            it.AddFlags(ActivityFlags.GrantReadUriPermission);
            var ch = Intent.CreateChooser(it, "Share");
            ch!.AddFlags(ActivityFlags.NewTask);
            ctx.StartActivity(ch);
        }
        else if (k == 2)
        {
            if (!await PremiumDialog.ConfirmAsync(this, "Delete this item?", f.Name, "Delete", "No", true)) return;
            LibraryFiles.Delete(f);
            _items.Remove(f);
            _empty.IsVisible = _items.Count == 0;
        }
    }

    protected override bool OnBackButtonPressed() => App.HandleBack(this) || base.OnBackButtonPressed();
}

public class VideoPage : ContentPage
{
    readonly PlayerSurface _s = new();
    readonly List<(string uri, string title)> _items;
    readonly int _start;
    readonly bool _web;
    readonly string _ref;
    bool _started;

    VideoPage(List<(string uri, string title)> items, int start, bool web, string referer)
    {
        _items = items; _start = start; _web = web; _ref = referer;
        BackgroundColor = Colors.Black;
        var close = new Button { Text = "⌄ Close", BackgroundColor = Color.FromArgb("#99000000"), HeightRequest = 34, Padding = new Thickness(12, 0), FontSize = 12, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start, Margin = new Thickness(8) };
        close.Clicked += async (_, _) => { try { await App.Tabs!.Navigation.PopModalAsync(); } catch { } };
        Content = new Grid { Children = { _s, close } };
        Application.Current!.ModalPopped += OnPopped;
    }

    public static Task OpenLocal(List<(string uri, string title)> items, int start) =>
        App.Tabs!.Navigation.PushModalAsync(new VideoPage(items, start, false, ""));

    void OnPopped(object? s, ModalPoppedEventArgs e)
    {
        if (e.Modal != this) return;
        Application.Current!.ModalPopped -= OnPopped;
        var p = PlaybackService.Player;
        p?.Stop();
        p?.ClearMediaItems();
        if (_s.Native != null) _s.Native.Player = null;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_started) return;
        _started = true;
        var ctx = Platform.AppContext;
        if (PlaybackService.Player == null)
        {
            ctx.StartService(new Intent(ctx, typeof(PlaybackService)));
            for (int i = 0; i < 60 && PlaybackService.Player == null; i++) await Task.Delay(50);
        }
        var p = PlaybackService.Player;
        if (p == null) return;
        if (_web)
        {
            var (u, t) = _items[0];
            var props = new Dictionary<string, string>();
            if (_ref.Length > 0) props["Referer"] = _ref;
            var dsf = new DefaultHttpDataSource.Factory().SetUserAgent("Mozilla/5.0 (Linux; Android 11) AppleWebKit/537.36 Chrome/120 Mobile Safari/537.36")!.SetDefaultRequestProperties(props)!;
            var item = new MediaItem.Builder().SetUri(u)!.SetMediaMetadata(new MediaMetadata.Builder().SetTitle(t)!.Build())!.Build();
            if (u.Split('?')[0].ToLowerInvariant().EndsWith(".m3u8")) p.SetMediaSource(new HlsMediaSource.Factory(dsf).CreateMediaSource(item));
            else p.SetMediaSource(new ProgressiveMediaSource.Factory(dsf).CreateMediaSource(item));
        }
        else
        {
            var list = new List<MediaItem>();
            foreach (var (u, t) in _items)
                list.Add(new MediaItem.Builder().SetUri(u)!.SetMediaMetadata(new MediaMetadata.Builder().SetTitle(t)!.Build())!.Build() ?? throw new InvalidOperationException("Media item could not be created."));
            p.SetMediaItems(list, _start, 0);
        }
        p.Prepare();
        p.PlayWhenReady = true;
        await Task.Delay(120);
        if (_s.Native != null) { _s.Native.Player = null; _s.Native.Player = p; }
    }

    protected override bool OnBackButtonPressed() => App.HandleBack(this) || base.OnBackButtonPressed();
}
