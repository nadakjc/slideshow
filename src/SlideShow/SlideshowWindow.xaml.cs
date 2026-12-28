using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SlideShow.Core;

namespace SlideShow;

public partial class SlideshowWindow : Window
{
    static readonly TimeSpan TransitionTime = TimeSpan.FromMilliseconds(800);
    static readonly TimeSpan BlackTime = TimeSpan.FromMilliseconds(400);
    static readonly TimeSpan ControlsVisible = TimeSpan.FromSeconds(2.5);
    static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(15);

    /// <summary>One picture on screen. Two exist so that pictures can overlap during a transition.</summary>
    sealed class Layer
    {
        public readonly Image View = new() { Stretch = Stretch.Uniform, Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
        public readonly ScaleTransform Scale = new();
        public readonly TranslateTransform Move = new();
        public List<BitmapSource>? Bitmaps;
        public DecodedImage? Source;

        public Layer()
        {
            View.RenderTransform = new TransformGroup { Children = { Scale, Move } };
            RenderOptions.SetBitmapScalingMode(View, BitmapScalingMode.HighQuality);
        }

        public void Clear()
        {
            View.Source = null;
            View.Opacity = 0;
            Bitmaps = null;
            Source = null;
        }
    }

    sealed record Picture(DecodedImage Source, List<BitmapSource> Bitmaps);

    readonly List<MediaItem> _items;
    readonly AppSettings _settings;
    readonly MonitorInfo _monitor;
    readonly PlaybackSequence _sequence;
    readonly VideoPlayer _video;
    readonly MusicPlayer? _music;
    readonly VideoHost _host = new() { Visibility = Visibility.Hidden };
    readonly SlideClock _slide = new(TimeProvider.System), _transition = new(TimeProvider.System), _idle = new(TimeProvider.System);
    readonly DispatcherTimer _timer;
    readonly ControlBar _bar = new();
    readonly Dictionary<int, Task<Picture>> _cache = [];

    Layer _front = new(), _back = new();
    int _generation, _direction = 1;
    bool _paused, _closing, _busy, _videoShown, _inTransition, _rendering, _videoStarted, _cursorVisible;
    TimeSpan _lastVideoTime;
    readonly SlideClock _progress = new(TimeProvider.System);
    Native.Point _cursor;

    /// <summary>Files that could not be shown, for the summary afterwards.</summary>
    public IReadOnlyList<string> Skipped => _sequence.Failed.Select(i => _items[i].Name).ToList();

    internal SlideshowWindow(List<MediaItem> items, int start, IReadOnlyList<string> music, AppSettings settings, MonitorInfo monitor)
    {
        InitializeComponent();
        _items = items;
        _settings = settings;
        _monitor = monitor;
        _sequence = new PlaybackSequence(items.Count, start, settings.Shuffle, settings.Repeat);

        Stage.Children.Add(_front.View);
        Stage.Children.Add(_back.View);
        Stage.Children.Add(_host);

        _video = new VideoPlayer(Dispatcher);
        _video.Started += () =>
        {
            _videoStarted = true;
            Log.Write("video-playing");
            if (_paused) _video.SetPaused(true);   // paused while the file was still opening
        };
        _video.Ended += () => Advance(1);
        _video.Failed += SkipCurrent;
        if (music.Count > 0) _music = new MusicPlayer(music, 0);
        ApplyVolumes();

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Normal, (_, _) => Tick(), Dispatcher);
        SourceInitialized += (_, _) =>
        {
            Cover();
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(OnMessage);
        };
        // Moving to a monitor with another DPI makes WPF rescale the window, so cover it again afterwards.
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Cover);
        Loaded += OnLoaded;
        PreviewKeyDown += OnKey;
        MouseLeftButtonUp += (_, _) => TogglePause();
        MouseWheel += (_, e) => Navigate(e.Delta > 0 ? -1 : 1);

        _bar.PrevButton.Click += (_, _) => Navigate(-1);
        _bar.NextButton.Click += (_, _) => Navigate(1);
        _bar.PauseButton.Click += (_, _) => TogglePause();
        _bar.MuteButton.Click += (_, _) => ToggleMute();
        _bar.ExitButton.Click += (_, _) => Close();
        _bar.VolumeSlider.Value = settings.VideoVolume;
        _bar.VolumeSlider.ValueChanged += (_, e) => SetVolume((int)e.NewValue);
    }

    void Cover() => Native.SetWindowPos(new WindowInteropHelper(this).Handle, 0,
        _monitor.Left, _monitor.Top, _monitor.Width, _monitor.Height, Native.NoZOrder | Native.FrameChanged);

    /// <summary>WPF ignores cursor requests coming from the video surface, so they are answered here.</summary>
    nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int setCursor = 0x20;
        if (message != setCursor) return 0;
        Native.ShowArrow(_cursorVisible);
        handled = true;
        return 1;
    }

    void SetCursorVisible(bool visible)
    {
        _cursorVisible = visible;
        Cursor = visible ? Cursors.Arrow : Cursors.None;
        Native.ShowArrow(visible);
    }

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Log.Write($"show-start items={_items.Count} monitor={_monitor.Width}x{_monitor.Height}");
        Native.KeepDisplayOn(true);
        Native.GetCursorPos(out _cursor);
        SetCursorVisible(false);
        _bar.Owner = this;
        Activate();
        Focus();
        await ShowCurrentAsync();
    }

    // ---- Slide flow ----------------------------------------------------------------

    void Navigate(int direction)
    {
        if (_paused) TogglePause();
        Advance(direction);
    }

    async void Advance(int direction)
    {
        if (_closing) return;
        if (!(direction > 0 ? _sequence.MoveNext() : _sequence.MovePrevious()))
        {
            if (direction > 0 || _sequence.AllFailed) { Log.Write("show-end"); Close(); }
            return;
        }
        _direction = direction;
        await ShowCurrentAsync();
    }

    void SkipCurrent()
    {
        Log.Write($"skip {_items[_sequence.Current].Name}");
        _sequence.MarkFailed(_sequence.Current);
        // Going back over a bad first item without repeat has nowhere to go; carry on forwards then.
        if (_direction < 0 && _sequence.MovePrevious()) { _ = ShowCurrentAsync(); return; }
        Advance(1);
    }

    /// <summary>Shows the current item. A newer call makes an older, still loading one give up.</summary>
    async Task ShowCurrentAsync()
    {
        var generation = ++_generation;
        var index = _sequence.Current;
        var item = _items[index];
        _busy = true;
        try
        {
            if (item.Kind == MediaKind.Image)
            {
                Picture loaded;
                try { loaded = await LoadAsync(index); }
                catch (Exception e)
                {
                    if (generation != _generation) return;
                    Log.Write($"image-failed {item.Name}: {e.Message}");
                    SkipCurrent();
                    return;
                }
                if (generation != _generation) return;
                await LeaveVideoAsync();
                if (generation != _generation) return;
                _music?.Ducked = false;
                StartImage(loaded);
            }
            else
            {
                await LeaveVideoAsync();
                if (generation != _generation) return;
                await FadeToBlackAsync(generation);
                if (generation != _generation) return;
                _music?.Ducked = true;
                _videoShown = true;
                _videoStarted = false;
                _lastVideoTime = TimeSpan.Zero;
                _progress.Restart();
                _host.Visibility = Visibility.Visible;
                await _video.PlayAsync(item.Path, _host.Handle);
                if (generation != _generation) return;
            }
            _busy = false;
            Log.Write($"slide {index} {item.Kind} {item.Name}");
            UpdateBar();
            Preload();
        }
        catch (Exception e) when (!_closing)
        {
            Log.Write($"slide-error {item.Name}: {e}");
            if (generation == _generation) SkipCurrent();
        }
    }

    async Task LeaveVideoAsync()
    {
        if (!_videoShown) return;
        _videoShown = false;
        await _video.StopAsync();
        Log.Write($"video-stopped frames={_video.DisplayedFrames}");
        if (!_videoShown) _host.Visibility = Visibility.Hidden;
    }

    Task<Picture> LoadAsync(int index)
    {
        if (_cache.TryGetValue(index, out var running) && !running.IsFaulted) return running;
        var path = _items[index].Path;
        // The zoom effect enlarges pictures slightly, so keep some extra detail.
        int w = _monitor.Width * 11 / 10, h = _monitor.Height * 11 / 10;
        return _cache[index] = Task.Run(() =>
        {
            var decoded = ImageDecoder.Decode(path, w, h);
            return new Picture(decoded, decoded.Frames.Select(Thumbnails.ToBitmap).ToList());
        });
    }

    /// <summary>Keeps only the current and next picture in memory.</summary>
    void Preload()
    {
        var next = _sequence.PeekNext();
        foreach (var key in _cache.Keys.Where(k => k != next && k != _sequence.Current).ToList()) _cache.Remove(key);
        if (next is { } n && _items[n].Kind == MediaKind.Image)
            _ = LoadAsync(n).ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }

    // ---- Pictures and transitions --------------------------------------------------

    void StartImage(Picture loaded)
    {
        FinishTransition();
        (_front, _back) = (_back, _front);
        Panel.SetZIndex(_front.View, 1);
        Panel.SetZIndex(_back.View, 0);
        _front.Source = loaded.Source;
        _front.Bitmaps = loaded.Bitmaps;
        _front.View.Source = loaded.Bitmaps[0];
        // Small pictures keep their size instead of being blown up into a blur beyond 2x.
        _front.View.MaxWidth = loaded.Bitmaps[0].PixelWidth * 2.0;
        _front.View.MaxHeight = loaded.Bitmaps[0].PixelHeight * 2.0;
        _front.Move.X = 0;
        _front.Scale.ScaleX = _front.Scale.ScaleY = 1;
        _slide.Restart();
        if (_paused) _slide.Pause();
        _transition.Restart();
        _inTransition = _settings.Transition != TransitionKind.None;
        if (!_inTransition) FinishTransition();
        Render();
        SetRendering(_inTransition || loaded.Source.IsAnimated || _settings.Transition == TransitionKind.Zoom);
    }

    void FinishTransition()
    {
        _inTransition = false;
        _front.View.Opacity = _front.Source is null ? 0 : 1;
        _front.Move.X = 0;
        _back.Clear();
    }

    async Task FadeToBlackAsync(int generation)
    {
        FinishTransition();
        if (_front.Source is not null && _settings.Transition != TransitionKind.None)
        {
            var clock = new SlideClock(TimeProvider.System);
            clock.Restart();
            while (clock.Elapsed < BlackTime && generation == _generation)
            {
                _front.View.Opacity = 1 - clock.Elapsed / BlackTime;
                await Task.Delay(15);
            }
            if (generation != _generation) return;
        }
        SetRendering(false);
        _front.Clear();
    }

    void SetRendering(bool on)
    {
        if (on == _rendering) return;
        _rendering = on;
        if (on) CompositionTarget.Rendering += OnRendering; else CompositionTarget.Rendering -= OnRendering;
    }

    void OnRendering(object? sender, EventArgs e) => Render();

    void Render()
    {
        if (_front.Source is not { } source) return;
        if (_inTransition)
        {
            var t = Math.Min(1, _transition.Elapsed / TransitionTime);
            var eased = 1 - Math.Pow(1 - t, 3);
            if (_settings.Transition == TransitionKind.Slide)
            {
                _front.View.Opacity = 1;
                _front.Move.X = _direction * ActualWidth * (1 - eased);
                _back.Move.X = -_direction * ActualWidth * eased;
            }
            else
            {
                _front.View.Opacity = t;
                if (_back.Source is not null) _back.View.Opacity = 1 - t;
            }
            if (t >= 1)
            {
                FinishTransition();
                if (!source.IsAnimated && _settings.Transition != TransitionKind.Zoom) SetRendering(false);
            }
        }
        if (_settings.Transition == TransitionKind.Zoom)
            _front.Scale.ScaleX = _front.Scale.ScaleY = 1 + 0.08 * _slide.Elapsed.TotalSeconds / (_settings.ImageSeconds + 1);
        if (source.IsAnimated)
        {
            var frame = source.FrameAt(_slide.Elapsed);
            for (int i = 0; i < source.Frames.Count; i++)
                if (ReferenceEquals(source.Frames[i], frame)) { _front.View.Source = _front.Bitmaps![i]; break; }
        }
    }

    // ---- Timer ---------------------------------------------------------------------

    void Tick()
    {
        if (_closing) return;
        TrackMouse();
        if (_busy || _paused) return;
        if (_videoShown)
        {
            var time = _video.Time;
            if (time != _lastVideoTime) { _lastVideoTime = time; _progress.Restart(); }
            else if (_progress.Elapsed > StallLimit)
            {
                Log.Write("video-stalled");
                if (_videoStarted && time > TimeSpan.Zero) Advance(1); else SkipCurrent();
            }
        }
        else if (_front.Source is not null && _slide.Elapsed.TotalSeconds >= _settings.ImageSeconds)
        {
            Advance(1);
        }
    }

    void TrackMouse()
    {
        // Polled, because the native video surface produces no WPF mouse events.
        Native.GetCursorPos(out var p);
        var moved = p.X != _cursor.X || p.Y != _cursor.Y;
        _cursor = p;
        if (moved && _monitor.Contains(p.X, p.Y)) ShowControls();
        else if (_bar.IsVisible && !_bar.IsMouseOver && _idle.Elapsed > ControlsVisible)
        {
            _bar.Hide();
            SetCursorVisible(false);
        }
    }

    void ShowControls()
    {
        _idle.Restart();
        if (_bar.IsVisible) return;
        SetCursorVisible(true);
        UpdateBar();
        _bar.Show();
        _bar.UpdateLayout();
        _bar.Place(_monitor);
    }

    void UpdateBar()
    {
        var i = _sequence.Current;
        _bar.Info.Text = $"{i + 1} / {_items.Count}   {_items[i].Name}";
        _bar.PauseButton.Content = _paused ? "\uE768" : "\uE769";
        _bar.MuteButton.Content = _settings.Muted ? "\uE74F" : "\uE767";
        _bar.VolumeSlider.Value = _settings.VideoVolume;
    }

    // ---- Input ---------------------------------------------------------------------

    void OnKey(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape: Close(); break;
            case Key.Space when !e.IsRepeat: TogglePause(); break;
            case Key.Left when ctrl: _video.Seek(TimeSpan.FromSeconds(-10)); break;
            case Key.Right when ctrl: _video.Seek(TimeSpan.FromSeconds(10)); break;
            case Key.Left or Key.PageUp: Navigate(-1); break;
            case Key.Right or Key.PageDown or Key.Enter: Navigate(1); break;
            case Key.Up: SetVolume(_settings.VideoVolume + 5); ShowControls(); break;
            case Key.Down: SetVolume(_settings.VideoVolume - 5); ShowControls(); break;
            case Key.M when !e.IsRepeat: ToggleMute(); break;
            default: e.Handled = false; break;
        }
    }

    void TogglePause()
    {
        _paused = !_paused;
        Log.Write(_paused ? "pause" : "resume");
        if (_paused) _slide.Pause(); else _slide.Resume();
        if (_videoShown) { _video.SetPaused(_paused); _progress.Restart(); }
        _music?.SetPaused(_paused);
        ShowControls();
        UpdateBar();
    }

    void ToggleMute()
    {
        _settings.Muted = !_settings.Muted;
        ApplyVolumes();
        ShowControls();
        UpdateBar();
    }

    void SetVolume(int volume)
    {
        volume = Math.Clamp(volume, 0, 100);
        if (volume == _settings.VideoVolume) return;
        if (volume > 0) _settings.Muted = false;
        _settings.VideoVolume = volume;
        ApplyVolumes();
        UpdateBar();
    }

    void ApplyVolumes()
    {
        _video.Volume = _settings.Muted ? 0 : _settings.VideoVolume;
        _music?.Volume = _settings.Muted ? 0 : _settings.MusicVolume;
    }

    // ---- Shutdown ------------------------------------------------------------------

    bool _stopped;

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_stopped) return;
        e.Cancel = true;            // the video surface must outlive the player
        if (_closing) return;
        _closing = true;
        _generation++;
        _timer.Stop();
        SetRendering(false);
        Native.KeepDisplayOn(false);
        _bar.Hide();
        try
        {
            await _video.StopAsync();
            if (_music is not null) await Task.WhenAny(_music.StopAsync(), Task.Delay(3000));
        }
        catch (Exception ex) { Log.Write("close-error " + ex); }
        _stopped = true;
        _bar.Close();
        Log.Write("show-closed");
        _ = Dispatcher.BeginInvoke(Close);
    }
}
