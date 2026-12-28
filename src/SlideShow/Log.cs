using System.IO;

namespace SlideShow;

/// <summary>Small diagnostic log. The previous run is overwritten.</summary>
static class Log
{
    static readonly Lock Gate = new();
    static StreamWriter? _writer;

    public static void Open(string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            _writer = new StreamWriter(new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static void Write(string text)
    {
        lock (Gate)
        {
            try { _writer?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {text}"); }
            catch (IOException) { }
        }
    }
}
