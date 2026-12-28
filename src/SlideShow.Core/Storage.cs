using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SlideShow.Core;

public enum TransitionKind { None, Fade, Slide, Zoom }

public sealed class AppSettings
{
    public const int MinSeconds = 1, MaxSeconds = 60;

    public int ImageSeconds { get; set; } = 5;
    public TransitionKind Transition { get; set; } = TransitionKind.Fade;
    public bool Repeat { get; set; } = true;
    public bool Shuffle { get; set; }
    public int VideoVolume { get; set; } = 100;
    public int MusicVolume { get; set; } = 60;
    public bool Muted { get; set; }
    public string? Monitor { get; set; }

    public AppSettings Sanitize()
    {
        ImageSeconds = Math.Clamp(ImageSeconds, MinSeconds, MaxSeconds);
        VideoVolume = Math.Clamp(VideoVolume, 0, 100);
        MusicVolume = Math.Clamp(MusicVolume, 0, 100);
        if (!Enum.IsDefined(Transition)) Transition = TransitionKind.Fade;
        return this;
    }
}

public sealed class Playlist
{
    public List<string> Items { get; set; } = [];
    public List<string> Music { get; set; } = [];
}

/// <summary>JSON persistence. Writes go through a temp file so a crash cannot truncate existing data.</summary>
public static class Storage
{
    public const string PlaylistExtension = ".slideshow";

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    sealed class Entry
    {
        public string Path { get; set; } = "";
        public string? Relative { get; set; }
    }

    sealed class PlaylistDocument
    {
        public int Version { get; set; } = 1;
        public List<Entry?>? Items { get; set; }
        public List<Entry?>? Music { get; set; }
    }

    public static AppSettings LoadSettings(string file)
    {
        try
        {
            return (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file), Json) ?? new()).Sanitize();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }

    public static void SaveSettings(string file, AppSettings settings) => Write(file, settings);

    public static void SavePlaylist(string file, Playlist playlist)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
        List<Entry?> Map(List<string> paths) => paths.Select(p =>
        {
            var relative = Path.GetRelativePath(folder, p);
            return (Entry?)new Entry { Path = p, Relative = Path.IsPathRooted(relative) ? null : relative };
        }).ToList();
        Write(file, new PlaylistDocument { Items = Map(playlist.Items), Music = Map(playlist.Music) });
    }

    /// <summary>
    /// Reads a playlist. A missing absolute path falls back to the path relative to the playlist,
    /// so a folder moved together with its playlist still opens. Throws InvalidDataException if unreadable.
    /// </summary>
    public static Playlist LoadPlaylist(string file)
    {
        PlaylistDocument doc;
        try
        {
            doc = JsonSerializer.Deserialize<PlaylistDocument>(File.ReadAllText(file), Json)
                  ?? throw new InvalidDataException("빈 목록 파일입니다.");
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("목록 파일 형식이 올바르지 않습니다.", e);
        }
        var folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
        List<string> Resolve(List<Entry?>? entries) => (entries ?? []).OfType<Entry>().Select(e =>
        {
            if (e.Relative is null || File.Exists(e.Path)) return e.Path;
            var moved = Path.GetFullPath(Path.Combine(folder, e.Relative));
            return File.Exists(moved) ? moved : e.Path;
        }).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        return new Playlist { Items = Resolve(doc.Items), Music = Resolve(doc.Music) };
    }

    static void Write<T>(string file, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
        File.Move(temp, file, overwrite: true);
    }
}
