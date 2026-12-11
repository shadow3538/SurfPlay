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
    readonly ScrollView _jobsScroll = new() { Orientation = ScrollOrientation.Vertical, IsVisible = false, VerticalScrollBarVisibility = ScrollBarVisibility.Always };
    readonly HorizontalStackLayout _jobFilters = new() { Spacing = 6, Padding = new Thickness(0, 2) };
    string _jobFilter = "All";
    string _fileKind = "All";
    readonly Label _empty = new() { Text = "Nothing has been downloaded yet", HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, TextColor = Colors.Gray, IsVisible = false };
    readonly PlayerSurface _surface = new() { HeightRequest = 220, IsVisible = false };
    IDispatcherTimer? _t;
    string _sig = "";
    int _doneCount = -1;
    int _visibleJobs = 25;
    bool _refreshQueued;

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

        _jobsScroll.Content = _jobsBox;
        var display = DeviceDisplay.MainDisplayInfo;
        var screenHeight = display.Density > 0 ? display.Height / display.Density : 800;
        _jobsScroll.HeightRequest = Math.Clamp(screenHeight * 0.40, 210, 390);

        var root = new Grid { RowSpacing = 0, RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star) } };
        root.Add(head, 0, 0);
        root.Add(_surface, 0, 1);
        root.Add(_jobsScroll, 0, 2);
        root.Add(list, 0, 3);
        root.Padding = new Thickness(4, 6);
        Content = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _sig = ""; _doneCount = -1;
        _privateContext = App.BrowserPage?.IsCurrentTabIncognito == true;
        _privateSessionId = _privateContext ? IncognitoProfile.CurrentSessionId : "";
        DownloadRepository.Changed += OnDownloadChanged;
        Refresh();
        _t?.Stop();
        _t = Dispatcher.CreateTimer();
        _t.Interval = TimeSpan.FromSeconds(1);
        _t.Tick += (_, _) =>
        {
            bool active;
            lock (DlJob.All) active = DlJob.All.Any(j => (_privateContext ? j.IsPrivate && j.PrivateSessionId == _privateSessionId : !j.IsPrivate) && (j.IsActive || j.State == DlState.Paused));
            if (active) Refresh();
            else _t?.Stop();
        };
        _t.Start();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _t?.Stop();
        DownloadRepository.Changed -= OnDownloadChanged;
    }

    void OnDownloadChanged()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _refreshQueued = false;
            if (IsVisible)
            {
                Refresh();
                bool active;
                lock (DlJob.All) active = DlJob.All.Any(j => (_privateContext ? j.IsPrivate && j.PrivateSessionId == _privateSessionId : !j.IsPrivate) && (j.IsActive || j.State == DlState.Paused));
                if (active) _t?.Start();
            }
        });
    }

    void OnClosed(object? s, ModalPoppedEventArgs e)
    {
        if (e.Modal != this) return;
        Application.Current!.ModalPopped -= OnClosed;
        DownloadRepository.Changed -= OnDownloadChanged;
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
    bool _privateContext;
    string _privateSessionId = "";

    void BuildJobFilters()
    {
        _jobFilters.Clear();
        foreach (var filter in new[] { "All", "Active", "Queue", "Completed", "Failed" })
        {
            var button = new Button
            {
                Text = filter, FontSize = 11, Padding = new Thickness(12, 5), CornerRadius = 16,
                BackgroundColor = _jobFilter == filter ? SurfPlayDesign.Accent : SurfPlayDesign.Elevated,
                TextColor = _jobFilter == filter ? Tokens.On(SurfPlayDesign.Accent) : SurfPlayDesign.Text, HeightRequest = 34,
                FontAttributes = FontAttributes.Bold
            };
            button.Clicked += (_, _) => { _jobFilter = filter; _visibleJobs = 25; _sig = ""; Refresh(); };
            _jobFilters.Add(button);
        }
    }

    static bool InActiveTab(DlJob j) => j.IsActive || j.State == DlState.Paused;

    void Refresh()
    {
        DownloadRepository.LoadOnce();
        List<DlJob> all; lock (DlJob.All) all = DlJob.All.Where(j => _privateContext
            ? j.IsPrivate && j.PrivateSessionId == _privateSessionId
            : !j.IsPrivate).ToList();
        IEnumerable<DlJob> filtered = _jobFilter switch
        {
            "Active" => all.Where(j => InActiveTab(j) && j.State != DlState.Queued),
            "Queue" => all.Where(j => j.State == DlState.Queued),
            "Completed" => all.Where(j => j.State == DlState.Completed),
            "Failed" => all.Where(j => j.State == DlState.Failed || j.State == DlState.Cancelled),
            _ => all
        };
        var recent = filtered.OrderByDescending(j => j.CreatedAt).ToList();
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
        _jobsScroll.IsVisible = all.Count > 0;
        if (all.Count == 0) return;

        var activeCount = all.Count(j => InActiveTab(j) && j.State != DlState.Queued);
        var queueCount = all.Count(j => j.State == DlState.Queued);
        var doneCount = all.Count(j => j.State == DlState.Completed);
        var failedCount = all.Count(j => j.State == DlState.Failed || j.State == DlState.Cancelled);

        var heading = new Grid { Margin = new Thickness(0, 8, 0, 3), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        heading.Add(new Label { Text = "DOWNLOAD ACTIVITY", FontSize = 10, CharacterSpacing = 1.25, FontAttributes = FontAttributes.Bold, TextColor = SurfPlayDesign.Muted, VerticalOptions = LayoutOptions.Center }, 0, 0);
        if (all.Any(j => DlState.IsFinished(j.State)))
        {
            var clear = new Button { Text = "Clear history", FontSize = 11, Padding = new Thickness(10, 0), HeightRequest = 30, CornerRadius = 14, BackgroundColor = SurfPlayDesign.Elevated, TextColor = SurfPlayDesign.Muted };
            clear.Clicked += async (_, _) => await ClearFinished();
            heading.Add(clear, 1, 0);
        }
        _jobsBox.Add(heading);

        var summary = new Grid { ColumnSpacing = 7, Margin = new Thickness(0, 2, 0, 8), ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) } };
        AddSummary(summary, 0, "Active", activeCount, Color.FromArgb("#3988E8"));
        AddSummary(summary, 1, "Queued", queueCount, Color.FromArgb("#B58A36"));
        AddSummary(summary, 2, "Done", doneCount, Color.FromArgb("#269B72"));
        AddSummary(summary, 3, "Failed", failedCount, Color.FromArgb("#D65B61"));
        _jobsBox.Add(summary);

        BuildJobFilters();
        _jobsBox.Add(_jobFilters);
        if (recent.Count == 0)
        {
            var empty = new VerticalStackLayout { Spacing = 3, Padding = new Thickness(8, 12), HorizontalOptions = LayoutOptions.Center };
            empty.Add(new Label { Text = _jobFilter == "Completed" ? "No completed downloads yet" : _jobFilter == "Failed" ? "No failed downloads" : _jobFilter == "Queue" ? "Your queue is empty" : "No active downloads", FontSize = 13, FontAttributes = FontAttributes.Bold, TextColor = SurfPlayDesign.Text, HorizontalTextAlignment = TextAlignment.Center });
            empty.Add(new Label { Text = "Your download activity will appear here", FontSize = 11, TextColor = SurfPlayDesign.Muted, HorizontalTextAlignment = TextAlignment.Center });
            _jobsBox.Add(empty);
            return;
        }
        foreach (var j in recent.Take(_visibleJobs)) _jobsBox.Add(BuildCard(j));
        if (recent.Count > _visibleJobs)
        {
            var more = new Button
            {
                Text = $"Load older downloads · {recent.Count - _visibleJobs} remaining",
                FontSize = 12, HeightRequest = 38, CornerRadius = 18,
                BackgroundColor = SurfPlayDesign.Elevated, TextColor = SurfPlayDesign.Text,
                Margin = new Thickness(0, 6, 0, 10)
            };
            more.Clicked += (_, _) => { _visibleJobs += 25; _sig = ""; Refresh(); };
            _jobsBox.Add(more);
        }
    }

    void AddSummary(Grid grid, int column, string caption, int count, Color accent)
    {
        var value = new Label { Text = count.ToString(), FontSize = 18, FontAttributes = FontAttributes.Bold, TextColor = accent };
        var label = new Label { Text = caption, FontSize = 10, TextColor = SurfPlayDesign.Muted };
        var content = new VerticalStackLayout { Spacing = 1, HorizontalOptions = LayoutOptions.Center, Children = { value, label } };
        var card = new Border { Padding = new Thickness(5, 7), Stroke = Color.FromArgb("#247F8794"), StrokeThickness = 1, BackgroundColor = SurfPlayDesign.Elevated, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 13 }, Content = content };
        grid.Add(card, column, 0);
    }

    View BuildCard(DlJob j)
    {
        var muted = SurfPlayDesign.Muted;
        var title = new Label { Text = j.Title, FontSize = 13, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1, VerticalOptions = LayoutOptions.Center };
        var detail = new Label { Text = j.DetailLine, FontSize = 11, TextColor = muted, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 2 };
        var speed = new Label { Text = j.SpeedLine, FontSize = 11, TextColor = muted, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1, IsVisible = j.SpeedLine.Length > 0 };
        var statusColor = j.State switch
        {
            DlState.Completed => Color.FromArgb("#269B72"),
            DlState.Failed or DlState.Cancelled => Color.FromArgb("#D65B61"),
            DlState.Queued => Color.FromArgb("#B58A36"),
            DlState.Paused => Color.FromArgb("#B58A36"),
            _ => Color.FromArgb("#3988E8")
        };
        var statusText = j.State == DlState.Cancelled ? "Cancelled" : j.State;
        var status = new Label { Text = statusText, FontSize = 9, FontAttributes = FontAttributes.Bold, TextColor = statusColor, VerticalOptions = LayoutOptions.Center };
        var badge = new Border { Padding = new Thickness(8, 3), Stroke = statusColor.WithAlpha(0.32f), StrokeThickness = 1, BackgroundColor = statusColor.WithAlpha(0.10f), StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 }, Content = status, VerticalOptions = LayoutOptions.Center };
        var bar = new ProgressBar { Progress = Math.Clamp(j.Pct / 100.0, 0, 1), HeightRequest = 5, ProgressColor = statusColor, BackgroundColor = Color.FromArgb("#252D3A"), IsVisible = j.State != DlState.Completed && j.State != DlState.Failed && j.State != DlState.Cancelled };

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

        var top = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };
        top.Add(title, 0, 0); top.Add(badge, 1, 0);
        var details = new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center, Children = { top, detail, speed, bar } };
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };
        row.Add(details, 0, 0); row.Add(buttons, 1, 0);
        _cards[j.WorkId] = new CardRefs { Detail = detail, Speed = speed, Bar = bar };
        var card = new Border { Padding = new Thickness(12, 10), Margin = new Thickness(0, 4), Content = row };
        SurfPlayDesign.ApplyCard(card, 16, false);
        return card;
    }

    (string Glyph, System.Action Action)? PrimaryAction(DlJob job)
    {
        if (job.State == DlState.Downloading && job.CanPause)
            return ("pause", () => DownloadService.RequestPause(job.WorkId));

        if (job.State == DlState.Paused)
            return ("play", () => DownloadService.Restart(job));

        if (job.State == DlState.Failed || job.State == DlState.Cancelled)
            return ("refresh", () => DownloadService.Restart(job));

        if (job.State == DlState.Queued)
            return ("close", () => DownloadService.RequestCancel(job.WorkId));

        return null;
    }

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
        List<DlFile> found;
        try
        {
            found = await Task.Run(() => LibraryFiles.List().Select(f => new DlFile
            {
                Name = f.Name, Link = f.Uri, Path = f.Path,
                IsAudio = f.Mime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase),
                Info = System.IO.Path.GetExtension(f.Name).TrimStart('.').ToUpperInvariant() + $" · {f.Size / 1048576.0:0.#} MB"
            }).ToList());
        }
        catch { found = new List<DlFile>(); }
        if (!IsVisible) return;
        _allFiles.Clear();
        _allFiles.AddRange(found);
        ApplyFileFilter();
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
