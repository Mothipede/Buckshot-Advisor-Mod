# Prototypes for the cheat board's switch and put-back button: mechanical clicks, nothing pitched.
# A click here is all noise: a near-instant broadband crack, a dense metal-leaf snap (noise through
# many narrow bands at scattered frequencies, so no one pitch rings out), and a couple of contact
# bounces a fraction of a millisecond later. The button's press sits lower than its release.
#   python3 9_mechanical_clicks.py out/ ../../BuckshotAdvisor/Sounds/
# 10_board_clicks.py builds on these; its snap is take A here.
import numpy as np, wave, os, sys
SR = 44100
OUT, SOUNDS = sys.argv[1], sys.argv[2]
os.makedirs(OUT, exist_ok=True)
rng = np.random.default_rng(11)
def t(sec): return np.arange(int(sec*SR))/SR
def biquad(x, b0, b1, b2, a0, a1, a2):
    y = np.zeros_like(x); x1=x2=y1=y2=0.0
    for i,v in enumerate(x):
        o = (b0*v + b1*x1 + b2*x2 - a1*y1 - a2*y2)/a0
        x2,x1,y2,y1 = x1,v,y1,o; y[i]=o
    return y
def bp(x, f, q):
    w = 2*np.pi*f/SR; al = np.sin(w)/(2*q)
    return biquad(x, al, 0, -al, 1+al, -2*np.cos(w), 1-al)
def hp(x, f, q=0.707):
    w = 2*np.pi*f/SR; al = np.sin(w)/(2*q); c = np.cos(w)
    return biquad(x, (1+c)/2, -(1+c), (1+c)/2, 1+al, -2*c, 1-al)
def lp(x, f, q=0.707):
    w = 2*np.pi*min(f, 18000)/SR; al = np.sin(w)/(2*q); c = np.cos(w)
    return biquad(x, (1-c)/2, 1-c, (1-c)/2, 1+al, -2*c, 1-al)
def norm(x): m = np.max(np.abs(x)); return x/m if m else x
def place(buf, x, at):
    i = int(at*SR); n = min(len(x), len(buf)-i); buf[i:i+n] += x[:n]

def click(lo, hi, crack=1.0, leaf=0.7, leaf_decay=0.0012, bounces=2, housing=0.0, housing_f=1000, sec=0.03):
    """lo..hi: the band the snap sits in (lower for a press, higher for a release)."""
    tt = t(sec); n = len(tt)
    # The crack: a burst of noise in the click's band, gone in half a millisecond.
    x = crack * norm(lp(hp(rng.uniform(-1, 1, n), lo), hi*1.3)) * np.exp(-tt/0.00035)
    # The leaf: noise through a dozen narrow bands spread from lo to hi, short enough not to ring.
    leafy = sum(bp(rng.uniform(-1, 1, n), f, 9) for f in np.exp(rng.uniform(np.log(lo), np.log(hi), 12)))
    x += leaf * norm(leafy) * np.exp(-tt/leaf_decay)
    # The plastic housing it sits in: a wide, fast thump of band-passed noise.
    if housing: x += housing * norm(bp(rng.uniform(-1, 1, n), housing_f, 1.5)) * np.exp(-tt/0.0018)
    x *= np.minimum(1, tt/0.00008)
    # Contact bounce: the same click, smaller, a fraction of a millisecond later.
    out = x.copy()
    for k in range(bounces):
        d = int((0.0005 + 0.0006*k + rng.uniform(0, 0.0003))*SR)
        out[d:] += x[:n-d] * (0.45 / (k+1))
    return out

def flick(sec, lo, hi, level):
    """The lever brushing over: a short, bright rush of noise rising into the click."""
    tt = t(sec); n = rng.uniform(-1, 1, len(tt))
    x = norm(hp(bp(n, (lo*hi)**0.5, 0.8), lo))
    return x * (tt/sec)**2 * level   # builds right up to the click

def save(name, x, peak):
    x = norm(x) * peak
    nz = np.nonzero(np.abs(x) > 2e-4)[0]; x = x[:nz[-1] + int(0.003*SR)]
    f = int(0.002*SR); x[-f:] *= np.linspace(1, 0, f)
    with wave.open(os.path.join(OUT, name + '.wav'), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes((x*32767).astype('<i2').tobytes())
    return x

buttons = {}
def button(name, press, release, peak_in=0.42, peak_out=0.36):
    buttons[name] = (save(f'button_{name}_press', press, peak_in), save(f'button_{name}_release', release, peak_out))
# A: the little square tactile button on a board: click in low, click out high.
button('A_tactile', click(1500, 6000, housing=0.35, housing_f=1100), click(3000, 11000, housing=0.15, housing_f=1500))
# B: clicky keyboard switch: a hard snap in, a lighter, higher snap out.
button('B_clicky-key', click(2000, 8000, crack=1.2, leaf=0.9, bounces=3), click(3500, 12000, crack=1.0, leaf=0.7, bounces=2))
# C: mouse button microswitch: the shortest and sharpest of the four.
button('C_microswitch', click(2500, 9000, leaf=0.5, leaf_decay=0.0007, bounces=1), click(4000, 13000, leaf=0.45, leaf_decay=0.0006, bounces=1))
# D: panel push button: more plastic housing under the click.
button('D_panel', click(1200, 5000, housing=0.6, housing_f=900, bounces=3), click(2500, 9000, housing=0.3, housing_f=1300, bounces=2))

switches = {}
def switch(name, parts, peak=0.55):
    buf = np.zeros(int(0.1*SR))
    for x, at in parts: place(buf, x, at)
    switches[name] = save('switch_' + name, buf, peak)
# A: snap: a quick rush and a hard click.
switch('A_snap', [(flick(0.010, 3000, 9000, .35), 0), (click(2000, 10000, crack=1.3, leaf=0.9, bounces=3, housing=0.3), 0.010)])
# B: toggle: a small click as the lever leaves its spring, the rush, then the hard click.
switch('B_toggle', [(click(2500, 8000, leaf=.5, bounces=1) * .35, 0), (flick(0.012, 3000, 9000, .3), 0.004), (click(1800, 10000, crack=1.3, leaf=1.0, bounces=3, housing=0.35), 0.016)])
# C: slide with a detent: two tiny ridges under the knob, then it drops into the notch with a click.
switch('C_slide-detent', [(flick(0.014, 2500, 7000, .22), 0)] + [(click(3000, 9000, leaf=.4, bounces=0) * .25, at) for at in (0.004, 0.009)] + [(click(1800, 9500, crack=1.2, leaf=.9, bounces=3, housing=.4, housing_f=900), 0.014)])
# D: clack-ack: the hard click and the lever's bounce off its stop 6 ms later.
switch('D_clack-ack', [(flick(0.009, 3000, 9000, .3), 0), (click(1800, 10000, crack=1.3, leaf=1.0, bounces=3, housing=.35), 0.009), (click(3000, 11000, leaf=.7, bounces=1) * .45, 0.015)])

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
    write(f'preview_button_{n}_with-reverse', [(p, 0), (r, 0.25), (reverse, 0.28)])
for n, s in switches.items():
    write(f'preview_switch_{n}', [(s, 0), (s, 0.5)])
