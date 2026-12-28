using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using SlideShow.Core;

namespace SlideShow;

/// <summary>List row. The thumbnail loads when the row first becomes visible.</summary>
public sealed class Row(MediaItem item) : INotifyPropertyChanged
{
    ImageSource? _thumbnail;
    bool _requested;

    public MediaItem Item { get; } = item;
    public string Path => Item.Path;
    public string Name => Item.Name;
    public string Badge => Item.Kind == MediaKind.Video ? "동영상" : "사진";
    public string Detail => $"{Item.Modified:yyyy-MM-dd HH:mm}  ·  {System.IO.Path.GetDirectoryName(Item.Path)}";

    public ImageSource? Thumbnail
    {
        get
        {
            if (!_requested) { _requested = true; Load(); }
            return _thumbnail;
        }
    }

    async void Load()
    {
        _thumbnail = await Thumbnails.LoadAsync(Item);
        PropertyChanged?.Invoke(this, new(nameof(Thumbnail)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed record MusicRow(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

public partial class MainWindow : Window
{
    readonly ObservableCollection<Row> _rows = [];
    readonly ObservableCollection<MusicRow> _music = [];
    readonly string _settingsFile, _lastListFile;
    readonly AppSettings _settings;
    readonly Task _restored;
    SlideshowWindow? _show;
    Point _dragStart;
    Row? _dragRow;

    public MainWindow(string dataFolder)
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        _settingsFile = Path.Combine(dataFolder, "settings.json");
        _lastListFile = Path.Combine(dataFolder, "last" + Storage.PlaylistExtension);
        _settings = Storage.LoadSettings(_settingsFile);

        List.ItemsSource = _rows;
        Music.ItemsSource = _music;
        _rows.CollectionChanged += (_, _) => UpdateState();
        List.SelectionChanged += (_, _) => UpdateState();
        FillMonitors();
        ToControls();
        UpdateState();

        PreviewDragOver += OnDragOver;
        Drop += OnDrop;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.F5) { e.Handled = true; Play(0); } };
        _restored = File.Exists(_lastListFile) ? LoadListAsync(_lastListFile, quiet: true) : Task.CompletedTask;
    }

    public async void OpenFromCommandLine(List<string> paths, bool play)
    {
        await _restored;
        if (paths.Count > 0)
        {
            _rows.Clear();
            var list = paths.FirstOrDefault(p => p.EndsWith(Storage.PlaylistExtension, StringComparison.OrdinalIgnoreCase));
            if (list is not null) await LoadListAsync(list, quiet: false);
            else await AddAsync(paths);
        }
        Log.Write($"ready items={_rows.Count}");
        if (play) Play(0);
    }

    // ---- State ---------------------------------------------------------------------

    void FillMonitors()
    {
        var selected = (Monitors.SelectedItem as MonitorInfo)?.Device ?? _settings.Monitor;
        var all = Native.Monitors();
        Monitors.ItemsSource = all;
        Monitors.SelectedItem = all.FirstOrDefault(m => m.Device == selected) ?? all.FirstOrDefault();
    }

    void OnMonitorsOpened(object? sender, EventArgs e) => FillMonitors();

    void ToControls()
    {
        Seconds.Value = _settings.ImageSeconds;
        Transition.SelectedIndex = (int)_settings.Transition;
        Repeat.IsChecked = _settings.Repeat;
        Shuffle.IsChecked = _settings.Shuffle;
        VideoVolume.Value = _settings.VideoVolume;
        MusicVolume.Value = _settings.MusicVolume;
        Mute.IsChecked = _settings.Muted;
    }

    void FromControls()
    {
        _settings.ImageSeconds = (int)Seconds.Value;
        _settings.Transition = (TransitionKind)Math.Max(0, Transition.SelectedIndex);
        _settings.Repeat = Repeat.IsChecked == true;
        _settings.Shuffle = Shuffle.IsChecked == true;
        _settings.VideoVolume = (int)VideoVolume.Value;
        _settings.MusicVolume = (int)MusicVolume.Value;
        _settings.Muted = Mute.IsChecked == true;
        _settings.Monitor = (Monitors.SelectedItem as MonitorInfo)?.Device;
    }

    void SaveState()
    {
        FromControls();
        try
        {
            Storage.SaveSettings(_settingsFile, _settings);
            Storage.SavePlaylist(_lastListFile, CurrentList());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("save-failed " + e.Message); }
    }

    Playlist CurrentList() => new() { Items = _rows.Select(r => r.Path).ToList(), Music = _music.Select(m => m.Path).ToList() };

    void UpdateState()
    {
        var any = _rows.Count > 0;
        var selected = List.SelectedItems.Count > 0;
        EmptyHint.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        PlayAll.IsEnabled = SaveList.IsEnabled = ClearAll.IsEnabled = SortName.IsEnabled = SortDate.IsEnabled = any;
        PlayFrom.IsEnabled = MoveUp.IsEnabled = MoveDown.IsEnabled = Remove.IsEnabled = selected;
        var videos = _rows.Count(r => r.Item.Kind == MediaKind.Video);
        Status.Text = any ? $"사진 {_rows.Count - videos}개, 동영상 {videos}개" : "";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        SaveState();
    }

    // ---- Adding --------------------------------------------------------------------

    async Task AddAsync(IEnumerable<string> paths)
    {
        var input = paths.ToList();
        Status.Text = "파일을 찾는 중…";
        Mouse.OverrideCursor = Cursors.AppStarting;
        List<MediaItem> found;
        try { found = await Task.Run(() => MediaFiles.Collect(input)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Warn("폴더를 읽을 수 없습니다.\n" + e.Message);
            found = [];
        }
        finally { Mouse.OverrideCursor = null; }

        var known = _rows.Select(r => r.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = found.Where(i => known.Add(i.Path)).Select(i => new Row(i)).ToList();
        Append(fresh);
        if (found.Count == 0) Status.Text = "추가할 수 있는 사진이나 동영상이 없습니다.";
        else if (fresh.Count < found.Count) Status.Text += $"  ·  이미 있는 파일 {found.Count - fresh.Count}개는 제외했습니다.";
    }

    /// <summary>Adds many rows without one UI refresh per row.</summary>
    void Append(IReadOnlyCollection<Row> rows)
    {
        List.ItemsSource = null;
        foreach (var row in rows) _rows.Add(row);
        List.ItemsSource = _rows;
        UpdateState();
    }

    void AddMusicFiles(IEnumerable<string> paths)
    {
        foreach (var p in paths.Select(Path.GetFullPath))
            if (MediaFiles.IsMusic(p) && _music.All(m => !m.Path.Equals(p, StringComparison.OrdinalIgnoreCase)))
                _music.Add(new MusicRow(p));
    }

    async void OnAddFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Filter = string.Join("|",
                MediaFiles.DialogFilter("사진과 동영상", MediaFiles.ImageExtensions.Concat(MediaFiles.VideoExtensions)),
                MediaFiles.DialogFilter("사진", MediaFiles.ImageExtensions),
                MediaFiles.DialogFilter("동영상", MediaFiles.VideoExtensions)),
        };
        if (dialog.ShowDialog(this) == true) await AddAsync(dialog.FileNames);
    }

    async void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Multiselect = true };
        if (dialog.ShowDialog(this) == true) await AddAsync(dialog.FolderNames);
    }

    void OnAddMusic(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = MediaFiles.DialogFilter("음악", MediaFiles.MusicExtensions) };
        if (dialog.ShowDialog(this) == true) AddMusicFiles(dialog.FileNames);
    }

    void OnRemoveMusic(object sender, RoutedEventArgs e)
    {
        var chosen = Music.SelectedItems.Cast<MusicRow>().ToList();
        foreach (var m in chosen) _music.Remove(m);
    }

    // ---- Lists on disk -------------------------------------------------------------

    static readonly string ListFilter = $"슬라이드쇼 목록|*{Storage.PlaylistExtension}";

    async void OnOpenList(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = ListFilter };
        if (dialog.ShowDialog(this) == true) await LoadListAsync(dialog.FileName, quiet: false);
    }

    void OnSaveList(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = ListFilter, DefaultExt = Storage.PlaylistExtension, FileName = "내 슬라이드쇼" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            Storage.SavePlaylist(dialog.FileName, CurrentList());
            Status.Text = $"저장했습니다: {dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Warn("저장할 수 없습니다.\n" + ex.Message); }
    }

    async Task LoadListAsync(string file, bool quiet)
    {
        try
        {
            var (list, items) = await Task.Run(() =>
            {
                var l = Storage.LoadPlaylist(file);
                return (l, l.Items.Where(File.Exists).Select(MediaFiles.TryCreate).OfType<MediaItem>().ToList());
            });
            _rows.Clear();
            _music.Clear();
            Append(items.Select(i => new Row(i)).ToList());
            AddMusicFiles(list.Music.Where(File.Exists));
            var missing = list.Items.Count - items.Count;
            if (missing > 0) Status.Text += $"  ·  찾을 수 없는 파일 {missing}개는 제외했습니다.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            Log.Write("list-failed " + e.Message);
            if (!quiet) Warn("목록을 열 수 없습니다.\n" + e.Message);
        }
    }

    // ---- Editing -------------------------------------------------------------------

    List<Row> Selected() => List.SelectedItems.Cast<Row>().OrderBy(_rows.IndexOf).ToList();

    void OnMoveUp(object sender, RoutedEventArgs e)
    {
        var floor = 0;
        foreach (var row in Selected())
        {
            var i = _rows.IndexOf(row);
            if (i > floor) _rows.Move(i, i - 1); else floor = i + 1;
        }
        Reveal(first: true);
    }

    void OnMoveDown(object sender, RoutedEventArgs e)
    {
        var ceiling = _rows.Count - 1;
        foreach (var row in Selected().AsEnumerable().Reverse())
        {
            var i = _rows.IndexOf(row);
            if (i < ceiling) _rows.Move(i, i + 1); else ceiling = i - 1;
        }
        Reveal(first: false);
    }

    void Reveal(bool first)
    {
        var s = Selected();
        if (s.Count > 0) List.ScrollIntoView(first ? s[0] : s[^1]);
    }

    void OnRemove(object sender, RoutedEventArgs e)
    {
        var gone = Selected().ToHashSet();
        if (gone.Count == 0) return;
        var at = _rows.IndexOf(gone.First());
        Replace(_rows.Where(r => !gone.Contains(r)).ToList());
        if (_rows.Count > 0) List.SelectedIndex = Math.Clamp(at, 0, _rows.Count - 1);
    }

    void OnClear(object sender, RoutedEventArgs e) => Replace([]);

    void OnSortName(object sender, RoutedEventArgs e) => Replace(_rows.OrderBy(r => r.Name, NaturalComparer.Instance).ToList());
    void OnSortDate(object sender, RoutedEventArgs e) =>
        Replace(_rows.OrderBy(r => r.Item.Modified).ThenBy(r => r.Name, NaturalComparer.Instance).ToList());

    void Replace(List<Row> rows)
    {
        List.ItemsSource = null;
        _rows.Clear();
        Append(rows);
    }

    void OnListKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete) OnRemove(sender, e);
        else if (e.Key == Key.Enter) OnPlayFrom(sender, e);
    }

    // ---- Drag and drop -------------------------------------------------------------

    static Row? RowAt(object source)
    {
        var d = source as DependencyObject;
        while (d is not null and not ListBoxItem) d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return (d as ListBoxItem)?.DataContext as Row;
    }

    void OnListMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(null);
        _dragRow = RowAt(e.OriginalSource);
    }

    void OnListMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragRow is null || e.LeftButton != MouseButtonState.Pressed) return;
        var d = e.GetPosition(null) - _dragStart;
        if (Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance * 2) return;
        var row = _dragRow;
        _dragRow = null;
        DragDrop.DoDragDrop(List, row, DragDropEffects.Move);
    }

    void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy
            : e.Data.GetDataPresent(typeof(Row)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(typeof(Row)) is Row row)
        {
            var from = _rows.IndexOf(row);
            var to = RowAt(e.OriginalSource) is { } target ? _rows.IndexOf(target) : _rows.Count - 1;
            if (from >= 0 && to >= 0 && from != to) _rows.Move(from, to);
            List.SelectedItem = row;
        }
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            var list = files.FirstOrDefault(f => f.EndsWith(Storage.PlaylistExtension, StringComparison.OrdinalIgnoreCase));
            if (list is not null) { await LoadListAsync(list, quiet: false); return; }
            var music = files.Where(MediaFiles.IsMusic).ToList();
            AddMusicFiles(music);
            if (music.Count < files.Length) await AddAsync(files.Except(music));
        }
    }

    // ---- Playing -------------------------------------------------------------------

    void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e.OriginalSource) is { } row) Play(_rows.IndexOf(row));
    }

    void OnPlayAll(object sender, RoutedEventArgs e) => Play(0);
    void OnPlayFrom(object sender, RoutedEventArgs e) => Play(Math.Max(0, List.SelectedIndex));

    void Play(int start)
    {
        if (_show is not null || _rows.Count == 0) return;
        SaveState();
        FillMonitors();
        if (Monitors.SelectedItem is not MonitorInfo monitor) return;
        if (_settings.Shuffle && start == 0) start = Random.Shared.Next(_rows.Count);

        Thumbnails.Suspended = true;
        try
        {
            _show = new SlideshowWindow(_rows.Select(r => r.Item).ToList(), start,
                _music.Select(m => m.Path).Where(File.Exists).ToList(), _settings, monitor);
        }
        catch
        {
            Thumbnails.Suspended = false;
            throw;
        }
        _show.Closed += (_, _) =>
        {
            var skipped = _show!.Skipped;
            _show = null;
            Thumbnails.Suspended = false;
            ToControls();           // volume may have been changed during the show
            Show();
            Activate();
            UpdateState();
            if (skipped.Count > 0)
                Status.Text = $"열 수 없어 건너뛴 파일 {skipped.Count}개: {string.Join(", ", skipped.Take(5))}{(skipped.Count > 5 ? " …" : "")}";
        };
        _show.Show();
        Hide();
    }

    void Warn(string text) => MessageBox.Show(this, text, "SlideShow", MessageBoxButton.OK, MessageBoxImage.Warning);
}
