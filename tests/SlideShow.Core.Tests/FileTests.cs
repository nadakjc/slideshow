using SlideShow.Core;

public sealed class FileTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("slideshow-한글").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    string Touch(string relative)
    {
        var p = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "x");
        return p;
    }

    [Theory]
    [InlineData("a2.jpg", "a10.jpg")]
    [InlineData("사진 9", "사진 11")]
    [InlineData("a", "ab")]
    [InlineData("A1", "b1")]
    [InlineData("x002", "x3")]
    [InlineData("99999999999999999998", "99999999999999999999")]
    public void Natural_order(string small, string big)
    {
        Assert.True(NaturalComparer.Instance.Compare(small, big) < 0);
        Assert.True(NaturalComparer.Instance.Compare(big, small) > 0);
    }

    [Fact]
    public void Collect_recurses_filters_and_sorts()
    {
        Touch("p10.JPG"); Touch("p2.png"); Touch("sub/동영상.MKV"); Touch("note.txt"); Touch("song.mp3");
        var items = MediaFiles.Collect([_dir]);
        Assert.Equal(["p2.png", "p10.JPG", "동영상.MKV"], items.Select(i => i.Name));
        Assert.Equal(MediaKind.Video, items[2].Kind);
    }

    [Fact] public void Collect_ignores_missing_paths() => Assert.Empty(MediaFiles.Collect([Path.Combine(_dir, "none.jpg"), "?*"]));

    [Fact]
    public void Collect_handles_thousand_files()
    {
        for (int i = 0; i < 1000; i++) Touch($"n/{i}.jpg");
        var items = MediaFiles.Collect([_dir]);
        Assert.Equal(1000, items.Count);
        Assert.Equal("999.jpg", items[^1].Name);
    }

    [Fact]
    public void Playlist_survives_moving_the_folder()
    {
        var a = Touch("old/사진 [1].jpg");
        var m = Touch("old/음악.mp3");
        var file = Path.Combine(_dir, "old", "내 목록.slideshow");
        Storage.SavePlaylist(file, new Playlist { Items = [a], Music = [m] });
        Assert.Equal([a], Storage.LoadPlaylist(file).Items);
        Directory.Move(Path.Combine(_dir, "old"), Path.Combine(_dir, "new"));
        var moved = Storage.LoadPlaylist(Path.Combine(_dir, "new", "내 목록.slideshow"));
        Assert.Equal([Path.Combine(_dir, "new", "사진 [1].jpg")], moved.Items);
        Assert.Equal([Path.Combine(_dir, "new", "음악.mp3")], moved.Music);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    public void Bad_playlist_is_reported(string text)
    {
        var f = Path.Combine(_dir, "x.slideshow");
        File.WriteAllText(f, text);
        Assert.Throws<InvalidDataException>(() => Storage.LoadPlaylist(f));
    }

    [Fact]
    public void Settings_round_trip_and_recover()
    {
        var f = Path.Combine(_dir, "cfg", "settings.json");
        Assert.Equal(5, Storage.LoadSettings(f).ImageSeconds);
        Storage.SaveSettings(f, new AppSettings { ImageSeconds = 12, Transition = TransitionKind.Zoom, Shuffle = true });
        var s = Storage.LoadSettings(f);
        Assert.Equal((12, TransitionKind.Zoom, true), (s.ImageSeconds, s.Transition, s.Shuffle));
        File.WriteAllText(f, """{"ImageSeconds":-4,"MusicVolume":900,"Transition":77}""");
        s = Storage.LoadSettings(f);
        Assert.Equal((1, 100, TransitionKind.Fade), (s.ImageSeconds, s.MusicVolume, s.Transition));
        File.WriteAllText(f, "{oops");
        Assert.Equal(5, Storage.LoadSettings(f).ImageSeconds);
    }
}
