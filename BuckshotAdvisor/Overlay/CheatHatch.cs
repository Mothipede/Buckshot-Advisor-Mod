using System.Drawing; // for the tests, which compile this file without the overlay's global usings

namespace BuckshotAdvisor.Overlay;

/// <summary>Where the cheat hatch is: see <see cref="CheatHatch"/>.</summary>
internal enum HatchPhase
{
    /// <summary>At least two screws hold the panel: it shows the advice as always.</summary>
    Closed,
    /// <summary>One screw left: the panel swings on it and the board behind shows.</summary>
    Hanging,
    /// <summary>No screws left: the panel fell off the screen.</summary>
    Open,
    /// <summary>The switch was flipped, or the put-back button pressed: the board goes dark.</summary>
    Flipping,
    /// <summary>Back together: the panel fades in from black.</summary>
    FadingIn,
}

/// <summary>What a click on a screw did.</summary>
internal enum ScrewTurn { None, Turned, Out, PlateHangs, PlateFalls }

/// <summary>
/// The easter egg behind the four corner screws (the cheat switch). Each screw takes
/// <see cref="TurnsToRemove"/> clicks, turning <see cref="TurnDegrees"/> each time, then drops out.
/// With three out the panel hangs on the last one (<see cref="HatchPhase.Hanging"/>) and the circuit
/// board behind it shows, with the switch; take the last one out too and the panel falls away.
/// Flipping the switch puts everything back (<see cref="Reset"/>) after the fade; so does the board's
/// put-back button, for a player who only wanted a look, without changing the mode.
///
/// Only the state: no WinForms here, so the tests can use it. Screws are numbered like the frame's
/// corners: 0 top left, 1 top right, 2 bottom left, 3 bottom right.
///
/// Who does what: <c>OverlayForm</c> takes the clicks (<c>TurnScrew</c>, <c>TurnPivot</c>,
/// <c>Flip</c> for the switch and the put-back button) and draws the board (<see cref="HatchPainter"/>); the loose
/// parts fly on <see cref="HatchStage"/> (<see cref="SwingingPlate"/>, <see cref="FallingScrew"/>).
/// The switch writes a cheat line on the overlay's standard output; the advisor
/// (<c>OverlayProcessSink.CheatSwitched</c> → <c>LiveMode.SetCheat</c>) tells the game's bridge,
/// which only then sends the real shell order (<c>KnowledgeTracker</c> with cheat on lays it over
/// what the player knows).
/// </summary>
internal sealed class CheatHatch
{
    // Four screws, three clicks each, 60 degrees a click.
    public const int Screws = 4, TurnsToRemove = 3;
    public const float TurnDegrees = 60;

    // Per screw: its slot angle, how many times it was turned, and whether it's out.
    private readonly float[] _angles = new float[Screws];
    private readonly int[] _turns = new int[Screws];
    private readonly bool[] _out = new bool[Screws];

    public HatchPhase Phase { get; private set; } = HatchPhase.Closed;

    /// <summary>Goes up on every change, so a picture of the screws knows when to redraw.</summary>
    public int Version { get; private set; }

    /// <summary>The screw the panel hangs on (the last one in), once it hangs; null before.</summary>
    public int? Pivot { get; private set; }

    /// <summary>The side the board puts its switch on, away from the pivot: true for the right.</summary>
    public bool SwitchOnRight => Pivot is not (1 or 3);

    /// <summary>True while the board is on screen in place of the panel.</summary>
    public bool BoardShown => Phase is HatchPhase.Hanging or HatchPhase.Open or HatchPhase.Flipping;

    /// <summary>True once any screw has been touched: moving the panel then puts it back together.</summary>
    public bool Touched => Phase != HatchPhase.Closed || _turns.Any(n => n > 0);

    /// <param name="angles">Each screw's slot angle to start with (degrees); random when null.</param>
    public CheatHatch(float[]? angles = null) => Reset(angles);

    // Small read-only views of each screw.
    public float Angle(int screw) => _angles[screw];
    public bool IsOut(int screw) => _out[screw];
    public int ScrewsIn => _out.Count(o => !o);

    /// <summary>
    /// A click on a screw: turns it, and on its last turn takes it out. Only screws still in, and
    /// only while the panel is up or hanging, can be turned.
    /// </summary>
    public ScrewTurn Turn(int screw)
    {
        // Ignore clicks on a missing screw, a bad index, or while the board is showing.
        if (screw is < 0 or >= Screws || _out[screw] || Phase is not (HatchPhase.Closed or HatchPhase.Hanging)) return ScrewTurn.None;
        Version++;
        // Turn the slot one notch.
        _angles[screw] = (_angles[screw] + TurnDegrees) % 360;
        // Not the last turn yet: the screw stays in.
        if (++_turns[screw] < TurnsToRemove) return ScrewTurn.Turned;

        // The screw is out: what happens depends on how many are left.
        _out[screw] = true;
        switch (ScrewsIn)
        {
            case 1:
                // One left: the panel hangs on it.
                Phase = HatchPhase.Hanging;
                Pivot = Array.IndexOf(_out, false);
                return ScrewTurn.PlateHangs;
            case 0:
                // None left: the panel falls.
                Phase = HatchPhase.Open;
                return ScrewTurn.PlateFalls;
            default:
                return ScrewTurn.Out;
        }
    }

    /// <summary>The switch was flipped, or the put-back button pressed: only while the board shows.</summary>
    public bool Flip()
    {
        // Only while the board is showing.
        if (Phase is not (HatchPhase.Hanging or HatchPhase.Open)) return false;
        Phase = HatchPhase.Flipping;
        Version++;
        return true;
    }

    /// <summary>The board has gone dark: the panel is back on with all four screws, fading in.</summary>
    public void Reassemble(float[]? angles = null)
    {
        Reset(angles);
        Phase = HatchPhase.FadingIn;
    }

    /// <summary>The fade-in is over.</summary>
    public void Settle()
    {
        if (Phase == HatchPhase.FadingIn) Phase = HatchPhase.Closed;
    }

    /// <summary>All four screws in, untouched, the panel closed.</summary>
    public void Reset(float[]? angles = null)
    {
        // New random slot angles unless given.
        angles ??= SpreadAngles(Random.Shared.NextSingle() * 180f);
        for (int i = 0; i < Screws; i++)
        {
            _angles[i] = angles[i];
            _turns[i] = 0;
            _out[i] = false;
        }
        Pivot = null;
        Phase = HatchPhase.Closed;
        Version++;
    }

    /// <summary>Slot angles spread so no two corners ever line up, like real screws.</summary>
    public static float[] SpreadAngles(float start) => [start, (start + 52) % 180, (start + 101) % 180, (start + 147) % 180];
}

/// <summary>
/// The panel swinging on its last screw, then (with that one out too) falling away: a rigid plate
/// with simple damped pendulum motion, stepped once a frame. Cheap on purpose: one angle, one
/// angular speed and, once it falls, one position and speed. Pixels and seconds, y pointing down,
/// angles in radians clockwise (as on screen).
/// </summary>
internal sealed class SwingingPlate
{
    /// <summary>Gravity in pixels per second squared at 96 dpi (times the DPI scale).</summary>
    public const float Gravity96 = 2600;
    /// <summary>How quickly the swing dies down, per second.</summary>
    public const float Damping = 1.1f;

    private readonly float _gravity, _inertia; // _inertia: the moment of inertia about the pivot over the mass
    private readonly PointF _toCentre;          // from the pivot to the plate's centre, unturned

    public SizeF Size { get; }
    /// <summary>The pivot (the last screw) on screen while it hangs.</summary>
    public PointF Pivot { get; private set; }
    public float Angle { get; private set; }
    public float Spin { get; private set; }
    public bool Falling { get; private set; }

    // While falling: the centre's position and speed.
    private PointF _centre, _velocity;

    /// <param name="size">The plate (the panel) in pixels.</param>
    /// <param name="topLeft">Where the plate's top left is on screen.</param>
    /// <param name="pivotInPlate">The last screw, from the plate's top left.</param>
    /// <param name="scale">DPI scale, for gravity.</param>
    public SwingingPlate(SizeF size, PointF topLeft, PointF pivotInPlate, float scale)
    {
        Size = size;
        Pivot = new PointF(topLeft.X + pivotInPlate.X, topLeft.Y + pivotInPlate.Y);
        _toCentre = new PointF(size.Width / 2 - pivotInPlate.X, size.Height / 2 - pivotInPlate.Y);
        _gravity = Gravity96 * scale;
        // A rectangle about a point: its own (w² + h²) / 12 plus the distance to its centre squared.
        _inertia = (size.Width * size.Width + size.Height * size.Height) / 12f + Square(_toCentre.X) + Square(_toCentre.Y);
        _centre = Centre;
    }

    /// <summary>The plate's centre on screen.</summary>
    public PointF Centre => Falling ? _centre : Add(Pivot, Rotate(_toCentre, Angle));

    /// <summary>The plate's four corners on screen, for its bounding box.</summary>
    public PointF[] Corners()
    {
        var c = Centre;
        float hw = Size.Width / 2, hh = Size.Height / 2;
        return [Add(c, Rotate(new(-hw, -hh), Angle)), Add(c, Rotate(new(hw, -hh), Angle)),
                Add(c, Rotate(new(hw, hh), Angle)), Add(c, Rotate(new(-hw, hh), Angle))];
    }

    /// <summary>Settled on its screw: nothing left to draw until the next click.</summary>
    public bool AtRest => !Falling && Math.Abs(Spin) < 0.03f && Math.Abs(Rotate(_toCentre, Angle).X) < 0.6f;

    /// <summary>Gone below <paramref name="bottom"/> (the screen's bottom edge).</summary>
    public bool Gone(float bottom) => Falling && Corners().All(p => p.Y > bottom);

    /// <summary>Moves on by <paramref name="dt"/> seconds (a long frame is cut into small steps).</summary>
    public void Step(float dt)
    {
        // Simulate in small 4 ms steps (at most 0.1 s per frame).
        for (float left = Math.Min(dt, 0.1f); left > 0; left -= 0.004f)
        {
            float h = Math.Min(left, 0.004f);
            if (Falling)
            {
                // Falling: plain gravity, keep spinning.
                _velocity.Y += _gravity * h;
                _centre = new PointF(_centre.X + _velocity.X * h, _centre.Y + _velocity.Y * h);
                Angle += Spin * h;
                continue;
            }
            // Gravity pulls the centre down: the turning force is its sideways distance from the pivot.
            float arm = Rotate(_toCentre, Angle).X;
            Spin += (_gravity * arm / _inertia - Damping * Spin) * h;
            Angle += Spin * h;
        }
    }

    /// <summary>
    /// Shifts the plate by (<paramref name="dx"/>, <paramref name="dy"/>) pixels, swing and all: the
    /// panel moved to another corner while it hangs.
    /// </summary>
    public void MoveBy(float dx, float dy)
    {
        Pivot = new PointF(Pivot.X + dx, Pivot.Y + dy);
        _centre = new PointF(_centre.X + dx, _centre.Y + dy);
    }

    /// <summary>The last screw is out: the plate keeps its speed and spin and falls.</summary>
    public void Drop()
    {
        if (Falling) return;
        var arm = Rotate(_toCentre, Angle);
        _centre = Add(Pivot, arm);
        _velocity = new PointF(-Spin * arm.Y, Spin * arm.X); // the centre's speed as it swung
        Falling = true;
    }

    private static float Square(float v) => v * v;
    private static PointF Add(PointF a, PointF b) => new(a.X + b.X, a.Y + b.Y);

    private static PointF Rotate(PointF p, float a)
    {
        float c = MathF.Cos(a), s = MathF.Sin(a);
        return new PointF(p.X * c - p.Y * s, p.X * s + p.Y * c);
    }
}

/// <summary>A screw that came out, dropping to the bottom of the screen with a little spin.</summary>
internal sealed class FallingScrew(PointF at, float angle, float drift, float scale)
{
    // Falls with the same gravity as the plate.
    private readonly float _gravity = SwingingPlate.Gravity96 * scale;
    private float _vy = -120 * scale; // a little hop as it comes free

    public PointF Position { get; private set; } = at;
    /// <summary>The slot's angle, degrees.</summary>
    public float Angle { get; private set; } = angle;

    public void Step(float dt)
    {
        // One simple gravity step, drifting sideways and spinning as it goes.
        dt = Math.Min(dt, 0.1f);
        _vy += _gravity * dt;
        Position = new PointF(Position.X + drift * dt, Position.Y + _vy * dt);
        Angle += drift * 4 * dt;
    }

    // Gone once it's past the bottom edge.
    public bool Gone(float bottom) => Position.Y > bottom + 20;
}

/// <summary>
/// The scuffs on the frame around each turnable screw, where a screwdriver slipped: they mark the
/// panel's screws as the ones that come out (a pop-up's screws, for show, have none). Each corner has
/// its own set, so no two corners look alike. A scratch is a line in 96-dpi pixels from the screw's
/// centre, in the corner's own directions: <c>U</c> along the horizontal border away from the corner,
/// <c>V</c> along the vertical one away from the corner. The <see cref="CheatHatch"/> numbering.
/// </summary>
internal static class ScrewScratches
{
    /// <summary>One scratch: from (<c>U1</c>, <c>V1</c>) to (<c>U2</c>, <c>V2</c>).</summary>
    public readonly record struct Scratch(float U1, float V1, float U2, float V2);

    // Every point stays on the frame's border: across it no further than its half-width from the screw.
    public const float Reach = 3.6f;

    // Slips glance off the head at a slant, mostly along the border, rather than pointing straight out.
    private static readonly Scratch[][] Sets =
    [
        [new(2.6f, -2.0f, 8.5f, -0.6f), new(2.2f, 2.6f, 5.0f, 3.0f), new(-1.6f, 3.2f, -0.4f, 8.5f)],
        [new(3.0f, 1.8f, 9.5f, 2.6f), new(-2.0f, 2.9f, -1.6f, 6.8f)],
        [new(2.9f, -1.7f, 6.4f, -2.7f), new(2.6f, 2.2f, 11.0f, 1.4f), new(1.6f, 3.1f, 2.9f, 7.5f)],
        [new(1.0f, 3.3f, 2.2f, 9.0f), new(3.1f, -1.3f, 7.2f, 0.6f), new(-2.4f, 2.6f, -3.0f, 4.6f)],
    ];

    /// <summary>The scratches around screw <paramref name="corner"/>.</summary>
    public static IReadOnlyList<Scratch> For(int corner) => Sets[corner];

    /// <summary>
    /// The scratches around screw <paramref name="corner"/> centred on <paramref name="c"/>, as screen
    /// lines at <paramref name="scale"/>: each corner's directions point away from it.
    /// </summary>
    public static (PointF From, PointF To)[] Lines(int corner, PointF c, float scale)
    {
        float sx = corner is 1 or 3 ? -scale : scale, sy = corner is 2 or 3 ? -scale : scale;
        return Sets[corner].Select(s => (new PointF(c.X + s.U1 * sx, c.Y + s.V1 * sy), new PointF(c.X + s.U2 * sx, c.Y + s.V2 * sy))).ToArray();
    }
}

/// <summary>
/// A panel screw twitching when the mouse comes onto it, as if it were loose: a quick turn back and
/// forth that dies away. Only in the original mode (see <c>OverlayForm.Performance</c>). Times in ms.
/// </summary>
internal sealed class ScrewWiggle
{
    /// <summary>How far it turns at first (degrees), how long one back-and-forth takes, how fast it dies, and when it's over.</summary>
    public const float Degrees = 14, PeriodMs = 120, DecayMs = 110, LengthMs = 420;

    private long _start = long.MinValue / 2;

    /// <summary>The screw that twitches (only one at a time).</summary>
    public int Screw { get; private set; } = -1;

    /// <summary>The mouse came onto <paramref name="screw"/> at <paramref name="now"/>.</summary>
    public void Start(int screw, long now)
    {
        Screw = screw;
        _start = now;
    }

    /// <summary>Still twitching at <paramref name="now"/>.</summary>
    public bool Active(long now) => Screw >= 0 && now - _start < LengthMs;

    /// <summary>How far the twitching screw is turned off its angle at <paramref name="now"/>, degrees (0 once it's over).</summary>
    public float Offset(long now)
    {
        if (!Active(now) || now < _start) return 0;
        float t = now - _start;
        return Degrees * MathF.Exp(-t / DecayMs) * MathF.Sin(2 * MathF.PI * t / PeriodMs);
    }

    /// <summary>Stops it at once (the screw was clicked, or the panel moved).</summary>
    public void Stop() => Screw = -1;
}
