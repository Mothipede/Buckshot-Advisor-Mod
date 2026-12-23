namespace BuckshotAdvisor.Core;

/// <summary>
/// The search's stored results by <see cref="GameState.Key"/>. Does what a dictionary would, but keeps
/// each result next to its key in one array, so a lookup nearly always reads a single piece of memory.
/// </summary>
internal sealed class PositionTable
{
    /// <summary>
    /// A stored result: its score, how deep it looked, whether it was exact, and for each of its two numbers whether
    /// the real one may be lower (the search stops once it can't matter). To fit 32 bytes all but the score sits in
    /// the top three bits of High and of Low, which a key leaves free.
    /// </summary>
    public struct Entry
    {
        internal ulong High, Low;
        internal Solver.Outlook Score;
        /// <summary>For a result that isn't exact: how many shots ahead it looked, up to 7.</summary>
        public readonly int Depth => (int)(High >> KeyBits);
        public readonly bool Exact => Depth == 0;
        public readonly bool Used => (Low >> KeyBits & 1) != 0;
        /// <summary>Whether it answers a search with this floor (see <see cref="Solver"/>).</summary>
        internal readonly bool Serves(Solver.Outlook floor) =>
            ((Low >> KeyBits & 2) == 0 || Score.Rank <= floor.Rank) && ((Low >> KeyBits & 4) == 0 || Score.Chance <= floor.Chance);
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

    /// <summary>Stores the result of a search with this floor, over an older one for the same position.</summary>
    internal void Store(UInt128 key, Solver.Outlook score, Solver.Outlook floor, int depth, bool exact)
    {
        ulong high = (ulong)(key >> 64), low = (ulong)key;
        ref var e = ref Find(_entries, high, low);
        if (!e.Used && ++Count * 2 > _entries.Length)
        {
            Grow();
            e = ref Find(_entries, high, low);
        }
        ulong info = 1 | (score.Rank <= floor.Rank ? 2ul : 0) | (score.Chance <= floor.Chance ? 4ul : 0);
        e.High = high | (exact ? 0 : (ulong)Math.Min(depth, 7)) << KeyBits;
        e.Low = low | info << KeyBits;
        e.Score = score;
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
