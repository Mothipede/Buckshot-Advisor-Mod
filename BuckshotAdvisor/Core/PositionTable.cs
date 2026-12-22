namespace BuckshotAdvisor.Core;

/// <summary>
/// The search's stored results by <see cref="GameState.Key"/>. Does what a dictionary would, but keeps
/// each result next to its key in one array, so a lookup nearly always reads a single piece of memory.
/// </summary>
internal sealed class PositionTable
{
    /// <summary>
    /// A stored result: its two values (see <see cref="Solver"/>), how deep it looked (up to 15), and whether it
    /// was exact. To fit 32 bytes the last two sit in the top three bits of High and of Low, which a key leaves free.
    /// </summary>
    public struct Entry
    {
        internal ulong High, Low;
        public double Value, Chance;
        // Depth, then a bit for exact and one that is 0 in an unused place.
        private readonly int Info => (int)(High >> KeyBits << 3 | Low >> KeyBits);
        public readonly int Depth => Info >> 2;
        public readonly bool Exact => (Low >> KeyBits & 2) != 0;
        public readonly bool Used => (Low >> KeyBits & 1) != 0;
        internal readonly bool Holds(ulong high, ulong low) => (Low & KeyPart) == low && (High & KeyPart) == high;
    }

    // How much of each half of a key is in use.
    private const int KeyBits = 61;
    private const ulong KeyPart = (1UL << KeyBits) - 1;

    private const int FirstSize = 1 << 10;
    // From here on (32 MB) making a table first clears away the ones of earlier searches.
    private const int Big = 1 << 20;

    // The size is a power of two; at most half of the places are used.
    private Entry[] _entries = Empty(FirstSize);

    public int Count { get; private set; }

    /// <summary>Whether it takes up 32 MB or more.</summary>
    public bool IsBig => _entries.Length >= Big;

    public void Clear()
    {
        if (Count == 0) return;
        Count = 0;
        // A big table is let go instead of wiped: the next search may be a small one.
        if (_entries.Length > FirstSize) _entries = Empty(FirstSize); else Array.Clear(_entries);
    }

    /// <summary>The place of this key: its stored result, or an unused place when there is none.</summary>
    private static ref Entry Find(Entry[] entries, ulong high, ulong low)
    {
        ulong mixed = low ^ high * 0x9E3779B97F4A7C15;
        mixed = (mixed ^ mixed >> 32) * 0xD6E8FEB86659FD93;
        // The top bits choose the place: a bigger table then keeps the order, so filling it reads and
        // writes straight through memory.
        int mask = entries.Length - 1;
        for (int at = (int)(mixed >> 32) >>> System.Numerics.BitOperations.LeadingZeroCount((uint)mask); ; at++)
        {
            ref var e = ref entries[at & mask];
            if (!e.Used || e.Holds(high, low)) return ref e;
        }
    }

    public bool TryGet(UInt128 key, out Entry found)
    {
        found = Find(_entries, (ulong)(key >> 64), (ulong)key);
        return found.Used;
    }

    /// <summary>Stores a result, over an older one for the same position.</summary>
    public void Store(UInt128 key, double value, double chance, int depth, bool exact)
    {
        ulong high = (ulong)(key >> 64), low = (ulong)key;
        ref var e = ref Find(_entries, high, low);
        if (!e.Used && ++Count * 2 > _entries.Length)
        {
            Grow();
            e = ref Find(_entries, high, low);
        }
        uint info = (uint)Math.Min(depth, 15) << 2 | (exact ? 2u : 0) | 1;
        e.High = high | (ulong)(info >> 3) << KeyBits;
        e.Low = low | (ulong)(info & 7) << KeyBits;
        (e.Value, e.Chance) = (value, chance);
    }

    /// <summary>
    /// A table with nothing in it. Wiped by hand, page after page: left to the system, every page costs an
    /// interruption when it is first read and another when it is first written.
    /// </summary>
    private static Entry[] Empty(int size)
    {
        // Tables this big are only reclaimed when the runtime gets round to it, and a few finished searches
        // would add up to a gigabyte next to the game. Holding no references, they cost it nothing to skip.
        if (size >= Big) GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        var entries = GC.AllocateUninitializedArray<Entry>(size);
        Array.Clear(entries);
        return entries;
    }

    private void Grow()
    {
        var bigger = Empty(_entries.Length * (_entries.Length < 1 << 18 ? 4 : 2));
        foreach (ref readonly var e in _entries.AsSpan())
            if (e.Used) Find(bigger, e.High & KeyPart, e.Low & KeyPart) = e;
        _entries = bigger;
    }
}
