using SlideShow.Core;

public class ImageTests
{
    static string Samples()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "global.json"))) dir = Path.GetDirectoryName(dir)!;
        return Path.Combine(dir, "tests", "samples");
    }

    public static TheoryData<string> Images() =>
        new(Directory.GetFiles(Path.Combine(Samples(), "media"), "i*").Select(p => Path.GetFileName(p)));

    static (int b, int g, int r, int a) Pixel(Frame f, int x, int y)
    {
        var o = (y * f.Width + x) * 4;
        return (f.Pixels[o], f.Pixels[o + 1], f.Pixels[o + 2], f.Pixels[o + 3]);
    }

    [Theory, MemberData(nameof(Images))]
    public void Decodes_every_format(string name)
    {
        var frame = ImageDecoder.Decode(Path.Combine(Samples(), "media", name), 1920, 1080).Frames[0];
        Assert.True(frame.Width > 0 && frame.Height > 0);
        Assert.Equal(frame.Width * frame.Height * 4, frame.Pixels.Length);
        Assert.True(frame.Pixels.Distinct().Count() >= 2);
    }

    [Theory]
    [InlineData("i01.jpg")]
    [InlineData("i02.png")]
    [InlineData("i06.webp")]
    [InlineData("i08.heic")]
    [InlineData("i09.avif")]
    public void Same_picture_gives_same_colours(string name)
    {
        var reference = ImageDecoder.Decode(Path.Combine(Samples(), "media", "i02.png"), 1920, 1080).Frames[0];
        var frame = ImageDecoder.Decode(Path.Combine(Samples(), "media", name), 1920, 1080).Frames[0];
        Assert.Equal((reference.Width, reference.Height), (frame.Width, frame.Height));
        var error = reference.Pixels.Zip(frame.Pixels, (a, b) => Math.Abs(a - b)).Average();
        Assert.True(error < 8, $"mean error {error}");
    }

    [Fact]
    public void Applies_exif_rotation()
    {
        var f = ImageDecoder.Decode(Path.Combine(Samples(), "media", "i10_exif6.jpg"), 500, 500).Frames[0];
        Assert.Equal((100, 200), (f.Width, f.Height));
        Assert.True(Pixel(f, 50, 20).r > 200);
        Assert.True(Pixel(f, 50, 180).b > 200);
    }

    [Fact]
    public void Shrinks_but_never_enlarges()
    {
        var p = Path.Combine(Samples(), "media", "i02.png");
        var small = ImageDecoder.Decode(p, 100, 100).Frames[0];
        Assert.Equal((100, 75), (small.Width, small.Height));
        Assert.Equal(640, ImageDecoder.Decode(p, 4000, 4000).Frames[0].Width);
    }

    [Fact]
    public void Animates_gif()
    {
        var gif = ImageDecoder.Decode(Path.Combine(Samples(), "media", "i04.gif"), 100, 100);
        Assert.Equal(3, gif.Frames.Count);
        Assert.Equal(900, gif.LoopDuration.TotalMilliseconds);
        Assert.Same(gif.Frames[1], gif.FrameAt(TimeSpan.FromMilliseconds(350)));
        Assert.Same(gif.Frames[0], gif.FrameAt(TimeSpan.FromMilliseconds(950)));
        Assert.Equal((0, 0, 255, 255), Pixel(gif.Frames[0], 5, 5));
        Assert.True(ImageDecoder.Decode(Path.Combine(Samples(), "media", "i07_anim.webp"), 999, 999).Frames.Count > 1);
    }

    [Fact]
    public void Opens_korean_and_special_names()
    {
        var file = Directory.GetFiles(Path.Combine(Samples(), "한글 폴더"), "*.jpg").Single();
        Assert.Equal(640, ImageDecoder.Decode(file, 1920, 1080).Frames[0].Width);
    }

    [Theory]
    [InlineData("broken.jpg")]
    [InlineData("empty.png")]
    public void Broken_files_throw(string name) =>
        Assert.ThrowsAny<Exception>(() => ImageDecoder.Decode(Path.Combine(Samples(), "bad", name), 100, 100));
}
