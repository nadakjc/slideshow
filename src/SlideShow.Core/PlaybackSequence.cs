namespace SlideShow.Core;

/// <summary>Decides which item plays next. Knows nothing about UI or decoding.</summary>
public sealed class PlaybackSequence
{
    readonly bool _shuffle, _repeat;
    readonly Random _random;
    readonly HashSet<int> _failed = [];
    int[] _order;
    int[] _nextOrder;
    int _pos;

    public PlaybackSequence(int count, int start, bool shuffle, bool repeat, Random? random = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(start, count);
        _shuffle = shuffle;
        _repeat = repeat;
        _random = random ?? Random.Shared;
        _order = Enumerable.Range(0, count).ToArray();
        if (shuffle)
        {
            // The item the user started from always comes first.
            _random.Shuffle(_order);
            var at = Array.IndexOf(_order, start);
            (_order[0], _order[at]) = (_order[at], _order[0]);
        }
        else
        {
            _pos = start;
        }
        _nextOrder = BuildNextOrder();
    }

    public int Current => _order[_pos];
    public int Count => _order.Length;
    public bool AllFailed => _failed.Count == _order.Length;
    public IReadOnlyCollection<int> Failed => _failed;

    public void MarkFailed(int index) => _failed.Add(index);

    public bool MoveNext()
    {
        if (FindNext() is not { } next) return false;
        if (next.wrapped)
        {
            _order = _nextOrder;
            _nextOrder = BuildNextOrder();
        }
        _pos = next.pos;
        return true;
    }

    public bool MovePrevious()
    {
        for (int step = 1; step <= Count; step++)
        {
            var p = _pos - step;
            if (p < 0)
            {
                if (!_repeat) return false;
                p += Count;
            }
            if (_failed.Contains(_order[p])) continue;
            _pos = p;
            return true;
        }
        return false;
    }

    /// <summary>Index MoveNext would select, or null at the end.</summary>
    public int? PeekNext() =>
        FindNext() is { } n ? (n.wrapped ? _nextOrder : _order)[n.pos] : null;

    (int pos, bool wrapped)? FindNext()
    {
        for (int p = _pos + 1; p < Count; p++)
            if (!_failed.Contains(_order[p])) return (p, false);
        if (_repeat)
            for (int p = 0; p < Count; p++)
                if (!_failed.Contains(_nextOrder[p])) return (p, true);
        return null;
    }

    int[] BuildNextOrder()
    {
        if (!_shuffle) return _order;
        var next = (int[])_order.Clone();
        _random.Shuffle(next);
        // Never show the same item twice in a row across a reshuffle.
        if (next.Length > 1 && next[0] == _order[^1]) (next[0], next[^1]) = (next[^1], next[0]);
        return next;
    }
}
