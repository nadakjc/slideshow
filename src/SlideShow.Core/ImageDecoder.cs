using ImageMagick;
using ImageMagick.Formats;

namespace SlideShow.Core;

/// <summary>Straight-alpha BGRA pixels, top-down, no row padding.</summary>
public sealed record Frame(int Width, int Height, byte[] Pixels, TimeSpan Delay);

public sealed record DecodedImage(IReadOnlyList<Frame> Frames)
{
    public bool IsAnimated => Frames.Count > 1;
    public TimeSpan LoopDuration { get; } = TimeSpan.FromTicks(Frames.Sum(f => f.Delay.Ticks));

    public Frame FrameAt(TimeSpan elapsed)
    {
        if (!IsAnimated) return Frames[0];
        var t = elapsed.Ticks % LoopDuration.Ticks;
        foreach (var frame in Frames)
        {
            t -= frame.Delay.Ticks;
            if (t < 0) return frame;
        }
        return Frames[^1];
    }
}

public static class ImageDecoder
{
    const long MaxSourceBytes = 1024L << 20;  // decoded animation, before scaling
    const long MaxResultBytes = 256L << 20;   // animation kept in memory while shown

    /// <summary>Decodes an image upright, in sRGB, shrunk to fit the box. Throws when unreadable.</summary>
    public static DecodedImage Decode(string path, int maxWidth, int maxHeight)
    {
        // Streams are used because ImageMagick gives characters such as [ ] % in file names a meaning.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        if (Path.GetExtension(path).ToLowerInvariant() is ".gif" or ".webp")
        {
            using var probe = new MagickImageCollection();
            probe.Ping(stream);
            stream.Position = 0;
            if (probe.Count > 1) return DecodeAnimation(stream, probe, maxWidth, maxHeight);
        }

        var settings = new MagickReadSettings { FrameIndex = 0, FrameCount = 1 };
        // Lets the JPEG decoder skip detail that would be thrown away. Square, as the photo may be rotated.
        // Only for large photos: the decoder would enlarge small ones.
        var side = (uint)Math.Max(maxWidth, maxHeight);
        var info = new MagickImageInfo(stream);
        stream.Position = 0;
        if (info.Format is MagickFormat.Jpeg or MagickFormat.Jpg && Math.Max(info.Width, info.Height) > side)
            settings.SetDefines(new JpegReadDefines { Size = new MagickGeometry(side, side) });
        using var image = new MagickImage(stream, settings);
        image.AutoOrient();
        ToSrgb(image);
        Shrink(image, maxWidth, maxHeight);
        return new DecodedImage([ToFrame(image, TimeSpan.Zero)]);
    }

    static DecodedImage DecodeAnimation(Stream stream, MagickImageCollection probe, int maxWidth, int maxHeight)
    {
        long width = Math.Max(probe[0].Page.Width, probe[0].Width), height = Math.Max(probe[0].Page.Height, probe[0].Height);
        var count = (int)Math.Clamp(MaxSourceBytes / (width * height * 4), 1, probe.Count);
        using var frames = new MagickImageCollection(stream, new MagickReadSettings { FrameIndex = 0, FrameCount = (uint)count });
        frames.Coalesce();

        var scale = Math.Min(1.0, Math.Min((double)maxWidth / width, (double)maxHeight / height));
        scale = Math.Min(scale, Math.Sqrt((double)MaxResultBytes / (width * height * 4 * count)));
        int w = Math.Max(1, (int)(width * scale)), h = Math.Max(1, (int)(height * scale));
        return new DecodedImage(frames.Select(f =>
        {
            ToSrgb(f);
            Shrink(f, w, h);
            var ms = f.AnimationDelay * 1000.0 / Math.Max(1, f.AnimationTicksPerSecond);
            // Browsers treat near-zero delays as 100 ms; files rely on that.
            return ToFrame(f, TimeSpan.FromMilliseconds(ms <= 10 ? 100 : ms));
        }).ToList());
    }

    static void ToSrgb(IMagickImage<byte> image)
    {
        if (image.GetColorProfile() is not null) image.TransformColorSpace(ColorProfiles.SRGB);
        if (image.ColorSpace is not (ColorSpace.sRGB or ColorSpace.Gray)) image.ColorSpace = ColorSpace.sRGB;
    }

    static void Shrink(IMagickImage<byte> image, int maxWidth, int maxHeight)
    {
        if (image.Width > maxWidth || image.Height > maxHeight) image.Resize((uint)maxWidth, (uint)maxHeight);
    }

    static Frame ToFrame(IMagickImage<byte> image, TimeSpan delay)
    {
        using var pixels = image.GetPixelsUnsafe();
        var bytes = pixels.ToByteArray(PixelMapping.BGRA) ?? throw new InvalidDataException("no pixels");
        return new Frame((int)image.Width, (int)image.Height, bytes, delay);
    }
}
