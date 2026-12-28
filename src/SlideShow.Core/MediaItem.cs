namespace SlideShow.Core;

public enum MediaKind { Image, Video }

public sealed record MediaItem(string Path, MediaKind Kind, DateTime Modified)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>Supported extensions and file/folder discovery.</summary>
public static class MediaFiles
{
    public static readonly string[] ImageExtensions =
        [".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif", ".avif"];

    public static readonly string[] VideoExtensions =
        [".mp4", ".mov", ".mkv", ".avi", ".wmv", ".webm", ".mpg", ".mpeg", ".m4v", ".flv", ".ts", ".mts", ".m2ts", ".3gp"];

    public static readonly string[] MusicExtensions = [".mp3", ".wav", ".flac", ".m4a"];

    static readonly Dictionary<string, MediaKind> Kinds =
        ImageExtensions.Select(e => (e, MediaKind.Image))
            .Concat(VideoExtensions.Select(e => (e, MediaKind.Video)))
            .ToDictionary(x => x.e, x => x.Item2, StringComparer.OrdinalIgnoreCase);

    public static MediaKind? KindOf(string path) =>
        Kinds.TryGetValue(Path.GetExtension(path), out var k) ? k : null;

    public static bool IsMusic(string path) =>
        MusicExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static MediaItem? TryCreate(string path)
    {
        if (KindOf(path) is not { } kind) return null;
        path = Path.GetFullPath(path);
        return new MediaItem(path, kind, File.GetLastWriteTime(path));
    }

    /// <summary>Expands files and folders (recursively). Files inside each folder are in natural name order.</summary>
    public static List<MediaItem> Collect(IEnumerable<string> paths, CancellationToken ct = default)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };
        var result = new List<MediaItem>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                var found = new List<MediaItem>();
                foreach (var file in Directory.EnumerateFiles(path, "*", options))
                {
                    ct.ThrowIfCancellationRequested();
                    if (TryCreate(file) is { } item) found.Add(item);
                }
                found.Sort((a, b) => NaturalComparer.Instance.Compare(a.Path, b.Path));
                result.AddRange(found);
            }
            else if (File.Exists(path) && TryCreate(path) is { } item)
            {
                result.Add(item);
            }
        }
        return result;
    }

    public static string DialogFilter(string label, IEnumerable<string> extensions) =>
        $"{label}|{string.Join(";", extensions.Select(e => "*" + e))}";
}

/// <summary>Orders "사진2" before "사진10".</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var a = Digits(x, ref i);
                var b = Digits(y, ref j);
                if (a.Length != b.Length) return a.Length.CompareTo(b.Length);
                var c = a.CompareTo(b, StringComparison.Ordinal);
                if (c != 0) return c;
            }
            else
            {
                var c = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                if (c != 0) return c;
                i++; j++;
            }
        }
        var rest = (x.Length - i).CompareTo(y.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(x, y);
    }

    static ReadOnlySpan<char> Digits(string s, ref int i)
    {
        while (i < s.Length && s[i] == '0') i++;
        var start = i;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        return s.AsSpan(start, i - start);
    }
}
