using SlideShow.Core;

public class SequenceTests
{
    static List<int> Run(PlaybackSequence s, int max)
    {
        var seen = new List<int> { s.Current };
        while (seen.Count < max && s.MoveNext()) seen.Add(s.Current);
        return seen;
    }

    [Fact] public void Plays_in_order_and_stops() => Assert.Equal([1, 2, 3], Run(new(4, 1, false, false), 99));

    [Fact] public void Repeat_wraps() => Assert.Equal([1, 2, 0, 1, 2], Run(new(3, 1, false, true), 5));

    [Fact]
    public void Shuffle_plays_everything_once_starting_from_selection()
    {
        for (int seed = 0; seed < 50; seed++)
        {
            var seen = Run(new(20, 7, true, false, new Random(seed)), 99);
            Assert.Equal(7, seen[0]);
            Assert.Equal(Enumerable.Range(0, 20), seen.Order());
        }
    }

    [Fact]
    public void Shuffle_repeat_never_shows_same_item_twice_in_a_row()
    {
        for (int seed = 0; seed < 50; seed++)
        {
            var seen = Run(new(3, 0, true, true, new Random(seed)), 300);
            Assert.All(seen.Zip(seen.Skip(1)), p => Assert.NotEqual(p.First, p.Second));
        }
    }

    [Fact]
    public void Peek_always_matches_next()
    {
        var s = new PlaybackSequence(5, 2, true, true, new Random(3));
        s.MarkFailed(4);
        for (int i = 0; i < 200; i++)
        {
            var peek = s.PeekNext();
            Assert.True(s.MoveNext());
            Assert.Equal(peek, s.Current);
            Assert.NotEqual(4, s.Current);
        }
    }

    [Fact]
    public void Previous_wraps_only_with_repeat()
    {
        var once = new PlaybackSequence(3, 0, false, false);
        Assert.False(once.MovePrevious());
        Assert.Equal(0, once.Current);
        var loop = new PlaybackSequence(3, 0, false, true);
        Assert.True(loop.MovePrevious());
        Assert.Equal(2, loop.Current);
    }

    [Fact]
    public void Failed_items_are_skipped_and_all_failed_ends()
    {
        var s = new PlaybackSequence(3, 0, false, true);
        s.MarkFailed(1);
        Assert.True(s.MoveNext());
        Assert.Equal(2, s.Current);
        Assert.True(s.MovePrevious());
        Assert.Equal(0, s.Current);
        s.MarkFailed(0);
        s.MarkFailed(2);
        Assert.True(s.AllFailed);
        Assert.False(s.MoveNext());
        Assert.False(s.MovePrevious());
    }

    [Fact]
    public void Single_item_repeats()
    {
        var s = new PlaybackSequence(1, 0, true, true);
        Assert.Equal(0, s.PeekNext());
        Assert.True(s.MoveNext());
    }

    sealed class ManualTime : TimeProvider
    {
        public long Now;
        public override long GetTimestamp() => Now;
        public override long TimestampFrequency => 1000;
    }

    [Fact]
    public void Clock_excludes_paused_time()
    {
        var t = new ManualTime();
        var c = new SlideClock(t);
        c.Restart();
        t.Now = 1000; c.Pause(); c.Pause();
        t.Now = 9000; c.Resume(); c.Resume();
        t.Now = 9500;
        Assert.Equal(1500, c.Elapsed.TotalMilliseconds);
    }
}
