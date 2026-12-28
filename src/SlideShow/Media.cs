using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using SlideShow.Core;
using MediaPlayer = LibVLCSharp.Shared.MediaPlayer;

namespace SlideShow;

/// <summary>Native child window VLC draws into. Disabled, so mouse input goes to the WPF window behind it.</summary>
sealed class VideoHost : HwndHost
{
    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        const int childClipBlack = 0x40000000 | 0x02000000 | 0x04000000 | 0x4;
        var hwnd = Native.CreateWindowEx(0, "static", null, childClipBlack, 0, 0, 1, 1, parent.Handle, 0, 0, 0);
        Native.EnableWindow(hwnd, false);
        return new HandleRef(this, hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd) => Native.DestroyWindow(hwnd.Handle);
}

static class Vlc
{
    static readonly Lazy<LibVLC> Lazy = new(() =>
    {
        LibVLCSharp.Shared.Core.Initialize();
        // directsound: the default output shares one volume across the process,
        // which would tie music and video volume together.
        return new LibVLC("--aout=directsound", "--no-video-title-show", "--no-osd", "--no-snapshot-preview",
            "--no-metadata-network-access", "--no-interact", "--quiet");
    });

    public static LibVLC Instance => Lazy.Value;

    public static Task Warm() => Task.Run(() =>
    {
        try { _ = Instance; }
        catch (Exception e) { Log.Write("vlc-init-failed " + e.Message); }
    });
}

/// <summary>Plays one video at a time. All events arrive on the UI thread and only for the current video.</summary>
sealed class VideoPlayer(Dispatcher dispatcher)
{
    readonly SemaphoreSlim _gate = new(1, 1);
    MediaPlayer? _player;
    int _session;
    int _volume = 100;

    public event Action? Started, Ended, Failed;

    public int Volume
    {
        get => _volume;
        set { _volume = value; if (_player is { } p) p.Volume = value; }
    }

    public TimeSpan Time => TimeSpan.FromMilliseconds(Math.Max(0, _player?.Time ?? 0));
    public TimeSpan Length => TimeSpan.FromMilliseconds(Math.Max(0, _player?.Length ?? 0));
    public int DisplayedFrames { get; private set; }

    public async Task PlayAsync(string path, nint hwnd)
    {
        await StopAsync();
        await _gate.WaitAsync();
        try
        {
            var session = ++_session;
            var player = await Task.Run(() =>
            {
                var p = new MediaPlayer(Vlc.Instance) { EnableHardwareDecoding = true, EnableKeyInput = false, EnableMouseInput = false };
                p.Hwnd = hwnd;
                return p;
            });
            var hadPicture = false;
            void Raise(Action? handler) => dispatcher.BeginInvoke(() => { if (session == _session) handler?.Invoke(); });
            player.Playing += (_, _) => dispatcher.BeginInvoke(() =>
            {
                if (session != _session) return;
                player.Volume = _volume;
                Started?.Invoke();
            });
            player.Vout += (_, _) => hadPicture = true;
            player.EncounteredError += (_, _) => Raise(Failed);
            player.EndReached += (_, _) => dispatcher.BeginInvoke(() =>
            {
                if (session != _session) return;
                // Unreadable files "end" immediately without ever producing a picture or time.
                if (hadPicture || Time > TimeSpan.Zero) Ended?.Invoke(); else Failed?.Invoke();
            });
            _player = player;
            using var media = new Media(Vlc.Instance, path, FromType.FromPath);
            if (!player.Play(media)) Raise(Failed);
        }
        finally { _gate.Release(); }
    }

    public void SetPaused(bool paused) => _player?.SetPause(paused);

    public void Seek(TimeSpan delta)
    {
        if (_player is not { IsSeekable: true } p) return;
        p.Time = (long)Math.Clamp((Time + delta).TotalMilliseconds, 0, Math.Max(0, Length.TotalMilliseconds - 500));
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _session++;
            if (_player is not { } player) return;
            _player = null;
            // Stop waits for VLC threads that may need the UI thread, so it must not run on it.
            var stop = Task.Run(() =>
            {
                if (player.Media is { } m) DisplayedFrames = m.Statistics.DisplayedPictures;
                player.Stop();
                player.Dispose();
            });
            if (await Task.WhenAny(stop, Task.Delay(5000)) != stop) Log.Write("video-stop-timeout");
        }
        finally { _gate.Release(); }
    }
}

/// <summary>Loops background music and lowers it smoothly while a video plays.</summary>
sealed class MusicPlayer
{
    const double DuckLevel = 0.15;
    readonly IReadOnlyList<string> _tracks;
    readonly MediaPlayer _player = new(Vlc.Instance);
    readonly DispatcherTimer _timer;
    readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    int _track = -1, _failures;
    double _level = 1;
    int _applied = -1;

    public int Volume { get; set; }
    public bool Ducked { get; set; }

    public MusicPlayer(IReadOnlyList<string> tracks, int volume)
    {
        _tracks = tracks;
        Volume = volume;
        _player.EndReached += (_, _) => _dispatcher.BeginInvoke(() => { _failures = 0; Next(); });
        _player.EncounteredError += (_, _) => _dispatcher.BeginInvoke(() => { _failures++; Next(); });
        _player.Playing += (_, _) => _dispatcher.BeginInvoke(() => _applied = -1);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Normal, (_, _) => Tick(), _dispatcher);
        Next();
    }

    void Tick()
    {
        var target = Ducked ? DuckLevel : 1;
        _level += Math.Clamp(target - _level, -0.08, 0.08);
        var volume = (int)Math.Round(Volume * _level);
        if (volume == _applied || !_player.IsPlaying) return;
        _player.Volume = volume;
        _applied = volume;
    }

    void Next()
    {
        if (_stopped || _failures >= _tracks.Count) return;
        _track = (_track + 1) % _tracks.Count;
        if (!File.Exists(_tracks[_track])) { _failures++; Next(); return; }
        Log.Write($"music {Path.GetFileName(_tracks[_track])}");
        using var media = new Media(Vlc.Instance, _tracks[_track], FromType.FromPath);
        _player.Play(media);
    }

    public void SetPaused(bool paused) => _player.SetPause(paused);

    bool _stopped;

    public Task StopAsync()
    {
        _stopped = true;
        _timer.Stop();
        return Task.Run(() => { _player.Stop(); _player.Dispose(); });
    }
}

static class Thumbnails
{
    public const int Width = 144, Height = 96;
    static readonly SemaphoreSlim ImageSlots = new(2), VideoSlots = new(1);

    /// <summary>While a show runs, thumbnails must not compete with it.</summary>
    public static volatile bool Suspended;

    public static async Task<BitmapSource?> LoadAsync(MediaItem item)
    {
        var slots = item.Kind == MediaKind.Image ? ImageSlots : VideoSlots;
        await slots.WaitAsync();
        try
        {
            while (Suspended) await Task.Delay(300);
            return await Task.Run(() => item.Kind == MediaKind.Image
                ? ToBitmap(ImageDecoder.Decode(item.Path, Width, Height).Frames[0])
                : GrabVideoFrame(item.Path));
        }
        catch (Exception e)
        {
            Log.Write($"thumb-failed {item.Name}: {e.Message}");
            return null;
        }
        finally { slots.Release(); }
    }

    public static BitmapSource ToBitmap(Frame f)
    {
        var bitmap = BitmapSource.Create(f.Width, f.Height, 96, 96, PixelFormats.Bgra32, null, f.Pixels, f.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Decodes into memory until a frame is not black, for at most a few seconds.</summary>
    static BitmapSource? GrabVideoFrame(string path)
    {
        int w = 0, h = 0;
        nint buffer = 0;
        byte[]? best = null;
        using var done = new ManualResetEventSlim();
        using var media = new Media(Vlc.Instance, path, FromType.FromPath);
        media.AddOption(":no-audio");
        media.AddOption(":no-spu");
        var player = new MediaPlayer(media);

        MediaPlayer.LibVLCVideoFormatCb format = (ref nint opaque, nint chroma, ref uint width, ref uint height, ref uint pitches, ref uint lines) =>
        {
            Marshal.Copy("RV32"u8.ToArray(), 0, chroma, 4);
            var scale = Math.Min((double)Width / width, (double)Height / height);
            w = Math.Max(2, (int)(width * scale) & ~1);
            h = Math.Max(2, (int)(height * scale) & ~1);
            width = (uint)w; height = (uint)h;
            pitches = (uint)(w * 4); lines = (uint)h;
            if (buffer != 0) Marshal.FreeHGlobal(buffer);
            buffer = Marshal.AllocHGlobal(w * h * 4 + 64);
            return 1;
        };
        MediaPlayer.LibVLCVideoLockCb lockFrame = (opaque, planes) => { Marshal.WriteIntPtr(planes, buffer); return 0; };
        MediaPlayer.LibVLCVideoDisplayCb display = (opaque, picture) =>
        {
            if (done.IsSet) return;
            var pixels = new byte[w * h * 4];
            Marshal.Copy(buffer, pixels, 0, pixels.Length);
            long sum = 0;
            for (int i = 0; i < pixels.Length; i += 4) { sum += pixels[i] + pixels[i + 1] + pixels[i + 2]; pixels[i + 3] = 255; }
            best = pixels;
            if (sum / (w * h * 3) > 16) done.Set();
        };
        player.SetVideoFormatCallbacks(format, null);
        player.SetVideoCallbacks(lockFrame, null, display);
        player.EndReached += (_, _) => done.Set();
        player.EncounteredError += (_, _) => done.Set();
        player.Play();
        done.Wait(4000);
        player.Stop();
        player.Dispose();
        GC.KeepAlive(format); GC.KeepAlive(lockFrame); GC.KeepAlive(display);
        if (buffer != 0) Marshal.FreeHGlobal(buffer);
        return best is null ? null : ToBitmap(new Frame(w, h, best, TimeSpan.Zero));
    }
}
