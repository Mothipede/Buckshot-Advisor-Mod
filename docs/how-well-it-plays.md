# How well it plays

[Back to the README](../README.md)


In short: in simulated matches, if you follow the advice on every move, you win about **97 in 100**
normal matches and **4 in 5** double or nothing runs. Its pick is the best move **98 %** of the time.
Real games can go worse than this: see the note below.

**These numbers come from simulated games, not real ones.** The player follows the advice on every
move, and the dealer is the advisor's own copy of the game's dealer logic (`Core/DealerPolicy.cs`).
So the numbers hold only as long as that copy plays like the real dealer, and they assume you
follow every move as shown. They are not measured from real games. Shells and items are dealt at
random, the way the game deals them. To run the tests yourself, see
[Building from source](building.md).

## Success rate

The share of whole matches you win by always following the advice.

| Mode | Matches played | Won | 95 % range |
|---|---|---|---|
| Normal | 5,000 | **97.4 %** | 96.9-97.8 % |
| Double or nothing | 5,000 | **80.5 %** | 79.4-81.6 % |

- **Normal.** Losing round 1 or 2 only means playing it again (the defibrillator brings you back),
  so the match is decided in round 3. Rounds won at the first try: round 1 77.4 %, round 2 94.2 %,
  round 3 97.4 %. Round 1 has no items, so there's little to decide and it's mostly luck.
- **Double or nothing.** You have to win all three rounds in a row: 92.7 %, 93.5 % and 92.9 % each.
- **Without the advisor.** For comparison, a player who uses no items and shoots whoever the odds
  favour wins 20.1 % of normal matches and 0.8 % of double or nothing runs (4,000 of each).

## Accuracy

How often the move it shows, worked out in its usual 1.5 seconds, is the best move according to a
search that gets 20 seconds. A move counts as right when its chance of winning is within 0.3 points
of the best one, which is closer than the search can tell apart. The positions are taken from
simulated matches.

| Positions | Mode | Tested | Right | 95 % range | When it's wrong, you lose on average |
|---|---|---|---|---|---|
| Everyday | Normal | 2,000 | **98.4 %** | 97.8-98.9 % | 0.62 points (at most 0.98) |
| Everyday | Double or nothing | 2,000 | **98.7 %** | 98.0-99.1 % | 0.64 points (at most 1.05) |
| Hard | Normal | 100 | **96 %** | 90-98 % | 0.49 points (at most 0.64) |
| Hard | Double or nothing | 100 | **94 %** | 88-97 % | 0.55 points (at most 0.99) |

- **Everyday positions.** In 99.7 % of them or more, 1.5 seconds is enough to solve the load to
  the end, so the numbers are exact. The few "wrong" picks are on purpose: when using a magnifier or
  phone scores within 1 point of the best move, the advisor looks first. Seeing the shell is worth
  more in practice than a fraction of a point on paper.
- **Hard positions.** The rare ones, fewer than 3 in 1,000, where 1.5 seconds isn't enough to search
  to the end of the load: 5 to 8 shells with full trays. The pick is still right most of the time,
  and a wrong one costs about half a point of win chance. With only 100 positions each, these two
  rows are rough: the ranges are wide. These are a harder set than the ones 1 second
  can't solve, so compare the two budgets on the same positions (`--compare`): on 200 double or
  nothing positions that 1 second can't solve, 1.5 seconds is right 89.0 % of the time against
  86.5 %, and gives up 0.084 points on average against 0.112.
- **Overall,** the move it shows gives up less than 0.02 points of win chance on average.

## How the matches are set up

| | Normal | Double or nothing |
|---|---|---|
| **Rounds** | 3; a lost round 1 or 2 is replayed | 3; losing any round ends the run |
| **Health** | 2, then 4, then 5 | 2 to 4 each round, at random |
| **Items per load** | None, then 2, then 4 | 2 to 5, at random |
| **Final round** | Wire cut at 2 HP or less | No wire cutting |

- **Shells.** Each load has 2 to 8 shells. Half are live (rounded down), and there's always at least
  one live.
- **Items.** Each item is equally likely, up to the 8 slots. No handsaw in the first load of a round
  that starts on 2 HP.
- **Guesses.** The game's own scripts don't contain the campaign's shell counts for each load, or any
  limits on how many of one item can be dealt. So normal mode uses the double or nothing shell rule
  above for every load, and every item is allowed. The round 3 health of 5 comes from player guides.
- **Speed.** The tests ran on a machine slower than most gaming PCs. A faster PC searches deeper in
  its second, so hard positions can only get better.

