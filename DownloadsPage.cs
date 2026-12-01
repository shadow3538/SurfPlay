using System.Collections.ObjectModel;
using System.ComponentModel;
using Android.Content;
using Android.Provider;
using AndroidX.Media3.Common;
using Label = Microsoft.Maui.Controls.Label;

namespace SurfPlay;

public class DlFile : INotifyPropertyChanged
{
    public string Name { get; init; } = "";
    public string Link { get; init; } = "";
    public string Info { get; init; } = "";
    public bool IsAudio { get; init; }
    public string Path { get; init; } = "";
    public string Icon => IsAudio ? "🎧" : "🎬";
    ImageSource? _thumb;
    public ImageSource? Thumb
    {
        get => _thumb;
        set { _thumb = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumb))); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NoThumb))); }
    }
    public bool NoThumb => _thumb == null;
    public event PropertyChangedEventHandler? PropertyChanged;
}

public class DownloadsPage : ContentPage
{
    readonly ObservableCollection<DlFile> _items = new();
    readonly List<DlFile> _allFiles = new();
    readonly SearchBar _search = new() { Placeholder = "Search downloaded files", Margin = new Thickness(12, 2, 12, 4) };
    readonly CollectionView _files = new() { SelectionMode = SelectionMode.Single };
    readonly VerticalStackLayout _jobsBox = new() { Spacing = 2, IsVisible = false, Padding = new Thickness(12, 0) };
    readonly HorizontalStackLayout _jobFilters = new() { Spacing = 6, Padding = new Thickness(0, 2) };
    string _jobFilter = "All";
    string _fileKind = "All";
    readonly Label _empty = new() { Text = "Nothing has been downloaded yet", HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, TextColor = Colors.Gray, IsVisible = false };
    readonly PlayerSurface _surface = new() { HeightRequest = 220, IsVisible = false };
    IDispatcherTimer? _t;
    string _sig = "";
    int _doneCount = -1;
    int _ver;
    CancellationTokenSource? _thumbLoadCts;
    static readonly SemaphoreSlim ThumbGate = new(2, 2);

    public DownloadsPage(bool hosted = false)
    {
        SurfPlayDesign.ApplyPage(this);
        SurfPlayDesign.StyleSearch(_search);
        var back = new IconButton("arrow-left", 24);
        back.Clicked += async (_, _) => { if (Navigation.ModalStack.Count > 0) await Navigation.PopModalAsync(); };
        var head = new HorizontalStackLayout { Padding = new Thickness(6, 4), Spacing = 4 };
        if (!hosted) head.Add(back);
        else head.Padding = new Thickness(16, 10, 6, 4);
        head.Add(SurfPlayDesign.Heading("Downloads", 27));

        _files.ItemsSource = _items;
        _files.ItemTemplate = new DataTemplate(() =>
        {
            var img = new Image { Aspect = Aspect.AspectFill, WidthRequest = 128, HeightRequest = 72 };
            img.SetBinding(Image.SourceProperty, nameof(DlFile.Thumb));
            var ic = new ContentView { HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
            ic.BindingContextChanged += (_, _) => { if (ic.BindingContext is DlFile df) ic.Content = Icons.Create(df.Icon, 28, Tokens.Get("Accent")); };
            ic.SetBinding(IsVisibleProperty, nameof(DlFile.NoThumb));
            var thumb = new Grid { WidthRequest = 128, HeightRequest = 72, BackgroundColor = Color.FromArgb("#22808080") };
            thumb.Add(img);
            thumb.Add(ic);
            var t = new Label { MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation, FontAttributes = FontAttributes.Bold, FontSize = 14 };
            t.SetBinding(Label.TextProperty, nameof(DlFile.Name));
            var sub = new Label { FontSize = 12 };
            Tokens.Themed(sub, Label.TextColorProperty, "Accent", "Accent");
            sub.SetBinding(Label.TextProperty, nameof(DlFile.Info));
            var col = new VerticalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 3 };
            col.Add(t);
            col.Add(sub);
            var del = new IconButton("trash", 19, 40, Color.FromArgb("#E5484D")) { VerticalOptions = LayoutOptions.Center };
            del.Clicked += OnDelete;
            var g = new Grid
            {
                Padding = new Thickness(12, 6), ColumnSpacing = 10,
                ColumnDefinitions = { new ColumnDefinition(new GridLength(128)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
            };
            g.Add(thumb, 0, 0);
            g.Add(col, 1, 0);
            g.Add(del, 2, 0);
            var card = new Border { Margin = new Thickness(2, 5), Padding = 3, Content = g };
            SurfPlayDesign.ApplyCard(card, 19, true);
            return card;
        });
        _files.SelectionChanged += OnPick;
        if (!hosted) Application.Current!.ModalPopped += OnClosed;

        var list = new Grid { RowSpacing = 12, Padding = new Thickness(16, 8, 16, 22), RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        _search.TextChanged += (_, _) => ApplyFileFilter();
        var searchCard = new Border { Padding = new Thickness(10, 0), Margin = new Thickness(0, 2, 0, 4), Content = _search };
        SurfPlayDesign.ApplyCard(searchCard, 18, false);
        list.Add(searchCard, 0, 0);
        var kindChips = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.End };
        void BuildKindChips()
        {
            kindChips.Clear();
            foreach (var kind in new[] { "All", "Video", "Audio" })
            {
                var chip = new Button { Text = kind, FontSize = 11, Padding = new Thickness(12, 0), CornerRadius = 15, HeightRequest = 30,
                    FontAttributes = FontAttributes.Bold, TextColor = _fileKind == kind ? Tokens.On(SurfPlayDesign.Accent) : SurfPlayDesign.Text,
                    BackgroundColor = _fileKind == kind ? SurfPlayDesign.Accent : SurfPlayDesign.Elevated };
                chip.Clicked += (_, _) => { _fileKind = kind; BuildKindChips(); ApplyFileFilter(); };
                kindChips.Add(chip);
            }
        }
        BuildKindChips();
        var filesHeading = new Grid { Margin = new Thickness(2, 4), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        filesHeading.Add(new Label { Text = "YOUR LIBRARY", FontSize = 10, CharacterSpacing = 1.25, FontAttributes = FontAttributes.Bold, TextColor = SurfPlayDesign.Muted, VerticalOptions = LayoutOptions.Center }, 0, 0);
        filesHeading.Add(kindChips, 1, 0);
        list.Add(filesHeading, 0, 1);
        list.Add(_files, 0, 2);
        list.Add(_empty, 0, 2);

        var root = new Grid { RowSpacing = 0, RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        root.Add(head, 0, 0);
        root.Add(_surface, 0, 1);
        root.Add(_jobsBox, 0, 2);
        root.Add(list, 0, 3);
        root.Padding = new Thickness(4, 6);
        Content = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _sig = ""; _doneCount = -1;
        Refresh();
        _t?.Stop();
        _t = Dispatcher.CreateTimer();
        _t.Interval = TimeSpan.FromSeconds(2);
        _t.Tick += (_, _) =>
        {
            bool active;
            lock (DlJob.All) active = DlJob.All.Any(j => j.IsActive || j.State == DlState.Paused);
            if (active) Refresh();
            else _t?.Stop();
        };
        _t.Start();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _t?.Stop();
        _thumbLoadCts?.Cancel();
        Interlocked.Increment(ref _ver);
    }

    void OnClosed(object? s, ModalPoppedEventArgs e)
    {
        if (e.Modal != this) return;
        Application.Current!.ModalPopped -= OnClosed;
        _t?.Stop();
        if (!_surface.IsVisible) return;
        var p = PlaybackService.Player;
        var id = p?.CurrentMediaItem?.MediaId ?? "";
        if (p != null && id.Length == 0) { p.Stop(); p.ClearMediaItems(); }
        if (_surface.Native != null) _surface.Native.Player = null;
    }
    protected override bool OnBackButtonPressed() => App.HandleBack() || base.OnBackButtonPressed();

    sealed class CardRefs
    {
        public required Label Detail { get; init; }
        public required Label Speed { get; init; }
        public required ProgressBar Bar { get; init; }
    }

    readonly Dictionary<string, CardRefs> _cards = new();

    void BuildJobFilters()
    {
        _jobFilters.Clear();
        foreach (var filter in new[] { "All", "Active", "Completed", "Failed" })
        {
            var button = new Button
            {
                Text = filter, FontSize = 11, Padding = new Thickness(12, 5), CornerRadius = 16,
                BackgroundColor = _jobFilter == filter ? SurfPlayDesign.Accent : SurfPlayDesign.Elevated,
                TextColor = _jobFilter == filter ? Tokens.On(SurfPlayDesign.Accent) : SurfPlayDesign.Text, HeightRequest = 34,
                FontAttributes = FontAttributes.Bold
            };
            button.Clicked += (_, _) => { _jobFilter = filter; _sig = ""; Refresh(); };
            _jobFilters.Add(button);
        }
    }

    static bool InActiveTab(DlJob j) => j.IsActive || j.State == DlState.Paused;

    void Refresh()
    {
        DownloadRepository.LoadOnce();
        List<DlJob> all; lock (DlJob.All) all = DlJob.All.ToList();
        IEnumerable<DlJob> filtered = _jobFilter switch
        {
            "Active" => all.Where(InActiveTab),
            "Completed" => all.Where(j => j.State == DlState.Completed),
            "Failed" => all.Where(j => j.State == DlState.Failed || j.State == DlState.Cancelled),
            _ => all
        };
        var recent = filtered.OrderByDescending(j => j.CreatedAt).Take(12).ToList();
        var done = all.Count(j => j.State == DlState.Completed);
        if (done != _doneCount) { _doneCount = done; _ = LoadFiles(); }

        var sig = _jobFilter + "|" + all.Count + "|" + string.Join("|", recent.Select(j => j.WorkId + ":" + j.State + ":" + j.CanPause));
        if (sig != _sig)
        {
            _sig = sig;
            RebuildJobs(all, recent);
        }
        foreach (var j in recent)
        {
            if (!_cards.TryGetValue(j.WorkId, out var card)) continue;
            card.Detail.Text = j.DetailLine;
            var speed = j.SpeedLine;
            card.Speed.Text = speed;
            card.Speed.IsVisible = speed.Length > 0;
            card.Bar.Progress = Math.Clamp(j.Pct / 100.0, 0, 1);
        }
    }

    void RebuildJobs(List<DlJob> all, List<DlJob> recent)
    {
        _cards.Clear();
        _jobsBox.Clear();
        _jobsBox.IsVisible = all.Count > 0;
        if (all.Count == 0) return;

        var clear = new Button { Text = "Clear finished", FontSize = 11, Padding = new Thickness(12, 0), HeightRequest = 32, CornerRadius = 15, BackgroundColor = SurfPlayDesign.Elevated, TextColor = SurfPlayDesign.Muted, HorizontalOptions = LayoutOptions.End };
        clear.Clicked += async (_, _) => await ClearFinished();
        var heading = new Grid { Margin = new Thickness(0, 8, 0, 2), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        heading.Add(new Label { Text = $"DOWNLOAD ACTIVITY  ·  {all.Count}", FontSize = 10, CharacterSpacing = 1.1, FontAttributes = FontAttributes.Bold, TextColor = SurfPlayDesign.Muted, VerticalOptions = LayoutOptions.Center }, 0, 0);
        if (all.Any(j => DlState.IsFinished(j.State))) heading.Add(clear, 1, 0);
        _jobsBox.Add(heading);
        BuildJobFilters();
        _jobsBox.Add(_jobFilters);
        if (recent.Count == 0)
        {
            _jobsBox.Add(new Label { Text = "No downloads in this category", FontSize = 12, TextColor = Colors.Gray, Margin = new Thickness(2, 6) });
            return;
        }
        foreach (var j in recent) _jobsBox.Add(BuildCard(j));
    }

    View BuildCard(DlJob j)
    {
        var muted = Color.FromArgb("#7D8494");
        var title = new Label { Text = j.Title, FontSize = 13, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
        var detail = new Label { Text = j.DetailLine, FontSize = 11, TextColor = muted, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 2 };
        var speed = new Label { Text = j.SpeedLine, FontSize = 11, TextColor = muted, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1, IsVisible = j.SpeedLine.Length > 0 };
        var bar = new ProgressBar { Progress = Math.Clamp(j.Pct / 100.0, 0, 1), HeightRequest = 5, ProgressColor = Color.FromArgb("#648BFF"), BackgroundColor = Color.FromArgb("#252D3A"), IsVisible = j.State != DlState.Completed && j.State != DlState.Failed && j.State != DlState.Cancelled };

        var more = new IconButton("more-v", 22, 38) { VerticalOptions = LayoutOptions.Center };
        more.Clicked += async (_, _) => await JobMenu(j);

        var buttons = new HorizontalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center };
        var primary = PrimaryAction(j);
        if (primary != null)
        {
            var (glyph, action) = primary.Value;
            var quick = new IconButton(glyph, 20, 38, Tokens.Get("Accent"));
            quick.Clicked += (_, _) => { action(); _sig = ""; };
            buttons.Add(quick);
        }
        buttons.Add(more);

        var details = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { title, detail, speed, bar } };
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };
        row.Add(details, 0, 0);
        row.Add(buttons, 1, 0);
        _cards[j.WorkId] = new CardRefs { Detail = detail, Speed = speed, Bar = bar };
        var card = new Border { Padding = new Thickness(12, 10), Margin = new Thickness(0, 4), Content = row };
        SurfPlayDesign.ApplyCard(card, 16, false);
        return card;
    }

    static (string Glyph, Action Do)? PrimaryAction(DlJob j) => j.State switch
    {
        DlState.Downloading when j.CanPause => ("⏸", () => DownloadService.RequestPause(j.WorkId)),
        DlState.Paused => ("▶", () => DownloadService.Restart(j)),
        DlState.Failed or DlState.Cancelled => ("↻", () => DownloadService.Restart(j)),
        _ => null
    };

    async Task ClearFinished()
    {
        if (!await PremiumDialog.ConfirmAsync(this, "Clear finished", "Remove completed, failed and cancelled entries from the list? Downloaded files stay on your device.", "Clear", "Cancel", true)) return;
        DownloadRepository.ClearFinished();
        _sig = "";
        Refresh();
    }

    async Task JobMenu(DlJob j)
    {
        var actions = new List<string>();
        if (j.State == DlState.Downloading && j.CanPause) actions.Add("Pause");
        if (j.State == DlState.Paused) actions.Add("Resume");
        if (j.IsActive || j.State == DlState.Paused) actions.Add("Cancel download");
        if (j.State == DlState.Failed || j.State == DlState.Cancelled) actions.Add("Retry download");
        if (!j.IsActive) actions.Add("Remove from history");
        if (j.State == DlState.Downloading && !j.CanPause && j.Url == null) actions.Add("Why can't I pause?");
        if (actions.Count == 0) return;

        var chosen = await Sheet.Pick(this, j.Title, actions);
        var act = chosen >= 0 ? actions[chosen] : null;
        switch (act)
        {
            case "Pause": DownloadService.RequestPause(j.WorkId); break;
            case "Resume":
            case "Retry download": DownloadService.Restart(j); break;
            case "Cancel download": DownloadService.RequestCancel(j.WorkId); break;
            case "Remove from history":
                lock (DlJob.All) DlJob.All.Remove(j);
                DownloadService.DiscardPartialData(j);
                DownloadRepository.Save();
                break;
            case "Why can't I pause?":
                await PremiumDialog.InfoAsync(this, "Pause is not available", "YouTube downloads cannot be continued from a partial file, so they can only be cancelled and restarted.");
                break;
            default: return;
        }
        _sig = "";
        Refresh();
    }

    async Task LoadFiles()
    {
        _thumbLoadCts?.Cancel();
        _thumbLoadCts?.Dispose();
        var cts = _thumbLoadCts = new CancellationTokenSource();
        var token = cts.Token;
        var my = Interlocked.Increment(ref _ver);
        var found = new List<DlFile>();
        try
        {
            found = await Task.Run(() => LibraryFiles.List().Select(f => new DlFile
            {
                Name = f.Name, Link = f.Uri, Path = f.Path,
                IsAudio = f.Mime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase),
                Info = System.IO.Path.GetExtension(f.Name).TrimStart('.').ToUpperInvariant() + $" · {f.Size / 1048576.0:0.#} MB"
            }).ToList(), token);
        }
        catch (OperationCanceledException) { return; }
        catch { }
        if (token.IsCancellationRequested || my != _ver) return;
        _allFiles.Clear();
        _allFiles.AddRange(found);
        ApplyFileFilter();

        var videos = found.Where(x => !x.IsAudio && x.Name.Length > 0 && SurfPlayStorage.IsVideoName(x.Name)).ToList();
        var work = videos.Select(async f =>
        {
            try
            {
                await ThumbGate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    var bytes = await Task.Run(() => Thumb(f, token), token).ConfigureAwait(false);
                    if (bytes != null && !token.IsCancellationRequested && my == Volatile.Read(ref _ver))
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            if (!token.IsCancellationRequested && my == Volatile.Read(ref _ver))
                                f.Thumb = ImageSource.FromStream(() => new MemoryStream(bytes));
                        });
                }
                finally { ThumbGate.Release(); }
            }
            catch (OperationCanceledException) { }
            catch { }
        });
        await Task.WhenAll(work);
    }

    void ApplyFileFilter()
    {
        var q = (_search.Text ?? "").Trim();
        var byKind = _fileKind switch { "Video" => _allFiles.Where(f => !f.IsAudio), "Audio" => _allFiles.Where(f => f.IsAudio), _ => _allFiles.AsEnumerable() };
        var filtered = string.IsNullOrEmpty(q) ? byKind.ToList() : byKind.Where(f => f.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        _items.Clear();
        foreach (var f in filtered) _items.Add(f);
        _empty.Text = _allFiles.Count == 0 ? "Nothing has been downloaded yet" : $"No {(_fileKind == "All" ? "files" : _fileKind.ToLowerInvariant() + " files")} found";
        _empty.IsVisible = _items.Count == 0;
    }

    static byte[]? Thumb(DlFile file, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var size = new Android.Util.Size(192, 108);
            Android.Graphics.Bitmap? bmp;
            if (file.Path.Length > 0)
                bmp = Android.Media.ThumbnailUtils.CreateVideoThumbnail(new Java.IO.File(file.Path), size, null);
            else
                bmp = Platform.AppContext.ContentResolver!.LoadThumbnail(Android.Net.Uri.Parse(file.Link)!, size, null);
            if (bmp == null) return null;
            using (bmp)
            using (var ms = new MemoryStream())
            {
                bmp.Compress(Android.Graphics.Bitmap.CompressFormat.Jpeg!, 72, ms);
                return ms.ToArray();
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
    }

    async void OnDelete(object? s, EventArgs e)
    {
        if (((View)s!).BindingContext is not DlFile f) return;
        if (!await PremiumDialog.ConfirmAsync(this, "Delete downloaded file", f.Name + "\nDelete this file from your device?", "Delete", "Cancel", true)) return;
        LibraryFiles.Delete(new FileItem(f.Name, f.Link, "", 0, f.Path));
        _allFiles.Remove(f);
        _items.Remove(f);
        _empty.IsVisible = _items.Count == 0;
    }

    async void OnPick(object? s, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not DlFile it) return;
        _files.SelectedItem = null;
        try
        {
            var item = new FileItem(it.Name, it.Link, SurfPlayStorage.MimeFor(it.Name), 0, it.Path);
            var uri = LibraryFiles.ShareableUri(item);
            if (uri == null)
            {
                AppToast.Show("Android could not prepare this file for another app. Check storage permission.", ToastKind.Error);
                return;
            }
            var mime = SurfPlayStorage.MimeFor(it.Name);
            var view = new Intent(Intent.ActionView);
            view.SetDataAndType(uri, string.IsNullOrWhiteSpace(mime) ? "*/*" : mime);
            view.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            var chooser = Intent.CreateChooser(view, "Open with");
            chooser?.AddFlags(ActivityFlags.NewTask | ActivityFlags.GrantReadUriPermission);
            Platform.AppContext.StartActivity(chooser);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Open downloaded file: " + ex);
            AppToast.Show("No compatible app could open this file.", ToastKind.Warning);
        }
    }
}
