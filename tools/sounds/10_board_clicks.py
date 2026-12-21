# The cheat board's switch and put-back button sounds, built on 9_mechanical_clicks.py's clicks.
#   The switch: two takes of 9_mechanical_clicks.py's snap (A), one per file: each flick plays one, picked at random.
#   The button: those noise clicks with weight under them. Pressing, the click is followed a few ms
#   later by the plunger bottoming out (a dull, wide thock of low band-passed noise) inside a small
#   plastic housing (a short, damped comb: hollow, not pitched). Letting go, the spring throws the
#   cap back up: the higher click, then the cap hitting its top stop, lighter than the bottom-out.
#   python3 10_board_clicks.py out/ ../../BuckshotAdvisor/Sounds/
# Picked: switch_snap-1 and -2 (switch-snap-1.wav, switch-snap-2.wav) and button C, the cheap dome
# (put-back-press.wav, put-back-release.wav).
import numpy as np, wave, os, sys, importlib.util
SR = 44100
OUT, SOUNDS = sys.argv[1], sys.argv[2]
os.makedirs(OUT, exist_ok=True)
# The clicks, flick and filters from 9_mechanical_clicks.py (run into a scratch folder, then removed).
spec = importlib.util.spec_from_file_location('r3', os.path.join(os.path.dirname(os.path.abspath(__file__)), '9_mechanical_clicks.py'))
sys_argv = sys.argv; sys.argv = [sys.argv[0], os.path.join(OUT, '_round3'), SOUNDS]
r3 = importlib.util.module_from_spec(spec); spec.loader.exec_module(r3); sys.argv = sys_argv
import shutil; shutil.rmtree(os.path.join(OUT, '_round3'))
click, flick, bp, lp, hp, norm, place, t = r3.click, r3.flick, r3.bp, r3.lp, r3.hp, r3.norm, r3.place, r3.t
rng = np.random.default_rng(12); r3.rng = rng

def thock(f_lo, f_hi, decay, sec=0.05):
    """A dull, wide knock of noise: the plunger or cap hitting a stop."""
    tt = t(sec); n = rng.uniform(-1, 1, len(tt))
    x = norm(bp(n, f_lo, 1.1)) + 0.6*norm(bp(n, f_hi, 1.4))
    return norm(x) * np.minimum(1, tt/0.0003) * np.exp(-tt/decay)

def housing(x, ms, g):
    """A small hollow plastic shell around it: a few quick, fading echoes ms apart."""
    d = int(ms/1000*SR); y = x.copy()
    for i in range(d, len(y)): y[i] += g * y[i-d]
    return lp(y, 6000)

def save(name, x, peak):
    x = norm(x) * peak
    nz = np.nonzero(np.abs(x) > 2e-4)[0]; x = x[:nz[-1] + int(0.003*SR)]
    f = int(0.002*SR); x[-f:] *= np.linspace(1, 0, f)
    with wave.open(os.path.join(OUT, name + '.wav'), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes((x*32767).astype('<i2').tobytes())
    return x

# ---- the switch: two takes of the snap ----
for k in (1, 2):
    buf = np.zeros(int(0.1*SR))
    place(buf, flick(0.010, 3000, 9000, .35), 0)
    place(buf, click(2000, 10000, crack=1.3, leaf=0.9, bounces=3, housing=0.3), 0.010)
    save(f'switch_snap-{k}', buf, 0.55)

# ---- the button ----
buttons = {}
def button(name, press_click, press_thock, gap_in, release_click, release_thock, gap_out, shell):
    def build(c, th, gap):
        buf = np.zeros(int(0.09*SR)); place(buf, c, 0); place(buf, th, gap)  # th can be empty: no stop
        return housing(buf, *shell)
    buttons[name] = (save(f'button_{name}_press', build(press_click, press_thock, gap_in), 0.5),
                     save(f'button_{name}_release', build(release_click, release_thock, gap_out), 0.42))
# A: board tactile button with a solid bottom-out.
button('A_tactile-thock',
       click(1500, 6000, housing=.35, housing_f=1100), thock(380, 1100, 0.006) * .9, 0.006,
       click(3000, 11000, housing=.15, housing_f=1500), thock(650, 1800, 0.004) * .5, 0.005, (1.1, .35))
# B: heavier: a deeper, longer bottom-out, the cap clacking up hard.
button('B_heavy',
       click(1300, 5500, crack=1.1, housing=.45, housing_f=900, bounces=3), thock(260, 800, 0.009) * 1.1, 0.008,
       click(2600, 10000, housing=.25, housing_f=1300), thock(500, 1500, 0.005) * .7, 0.006, (1.4, .4))
# The cheap 6 mm board button with a rubber cap: the loud part is the thin steel dome inside
# snapping flat onto the board, a bright, very short metal snap (a brief, high ring, 6 to 9 kHz,
# over noise), with the rubber cap dulling the finger's push to a soft, low bump under it. Letting go,
# the dome pops back up: the same snap, higher and lighter, with no bump.
def dome(lo, hi, ring_f, ring, decay=0.0009):
    x = click(lo, hi, crack=1.3, leaf=1.0, leaf_decay=decay, bounces=2)
    tt = t(len(x)/SR); fs = ring_f * np.array([1, 1.47, 1.93])     # a dome's few close, high modes
    for f, a in zip(fs, (1, .6, .4)): x[:len(tt)] += ring * a * np.sin(2*np.pi*f*tt) * np.exp(-tt/0.0011)
    return x
def rubber(level):  # the finger pushing the rubber cap down: a soft, low, wide bump
    tt = t(0.03); n = rng.uniform(-1, 1, len(tt))
    return level * norm(lp(n, 500)) * np.sin(np.pi*np.minimum(tt/0.012, 1))**2 * (tt < 0.012)
# C: cheap dome: the rubber bump, the dome snapping, and the release a few hundred Hz higher.
cp = np.zeros(int(0.06*SR)); place(cp, rubber(.35), 0); place(cp, dome(2500, 9000, 6200, .35), 0.006)
button('C_cheap-dome', cp, np.zeros(1), 0, dome(3500, 11000, 7400, .3, decay=0.0007), np.zeros(1), 0, (0.8, .2))
# D: cheap dome, louder and snappier, a little more of the board ringing under it.
dp = np.zeros(int(0.06*SR)); place(dp, rubber(.3), 0); place(dp, dome(2200, 8500, 5600, .45, decay=0.0012), 0.005)
button('D_cheap-dome-loud', dp, thock(700, 1800, 0.003) * .35, 0.008, dome(3200, 10500, 6900, .4), np.zeros(1), 0, (1.0, .3))

def read(path):
    with wave.open(path) as w: return np.frombuffer(w.readframes(w.getnframes()), '<i2') / 32767
reverse = read(os.path.join(SOUNDS, 'put-back.wav'))
def write(name, parts):
    buf = np.zeros(int((max(at + len(x)/SR for x, at in parts) + 0.05)*SR))
    for x, at in parts: place(buf, x, at)
    with wave.open(os.path.join(OUT, name + '.wav'), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes((np.clip(buf, -1, 1)*32767).astype('<i2').tobytes())
for n, (p, r) in buttons.items():
    write(f'preview_button_{n}', [(p, 0), (r, 0.25)])
    write(f'preview_button_{n}_with-reverse', [(p, 0), (r, 0.25), (reverse, 0.29)])
