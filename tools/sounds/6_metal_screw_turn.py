import numpy as np, wave, os, sys
from scipy.signal import fftconvolve, butter, sosfilt
# usage: 6_metal_screw_turn.py <output folder>/
# Round 4 of the screw turn: the old one (regular ticks through a bandpass) read as a plastic
# whirly tube. These swap the even "zip" for what metal does: uneven stick-slip bites that ring a
# few inharmonic modes (a steel screw head in a steel plate), a short dry grind and no pitch sweep.
SR = 44100
OUT = sys.argv[1]
os.makedirs(OUT, exist_ok=True)

# Sample times for a clip of sec seconds.
def t(sec): return np.arange(int(sec*SR))/SR
# A silent clip of sec seconds.
def buf(sec): return np.zeros(int(sec*SR))
# Mixes x into b starting at `at` seconds (cut off at the end of b).
def add(b, x, at):
    i = int(at*SR); n = min(len(x), len(b)-i)
    if n > 0: b[i:i+n] += x[:n]
    return b
# Butterworth bandpass, lowpass and highpass filters.
def band(x, lo, hi, order=2): return sosfilt(butter(order, [lo, hi], 'band', fs=SR, output='sos'), x)
def low(x, f, order=2): return sosfilt(butter(order, f, 'low', fs=SR, output='sos'), x)
def high(x, f, order=2): return sosfilt(butter(order, f, 'high', fs=SR, output='sos'), x)
def ring(freqs, decays, amps, sec, rng):
    """Impulse response of a few metal modes (decaying sines, random phase)."""
    tt = t(sec); h = np.zeros_like(tt)
    for f, d, a in zip(freqs, decays, amps): h += a*np.sin(2*np.pi*f*tt + rng.uniform(0, 6))*np.exp(-tt/d)
    return h
# Soft clipping (tanh), louder k = dirtier.
def drive(x, k): return np.tanh(k*x)/np.tanh(k)
# Fades the last few milliseconds out, so the clip doesn't end on a click.
def fade(x, ms=4):
    f = int(ms/1000*SR); x[-f:] *= np.linspace(1, 0, f); return x
# Writes a 16-bit mono WAV into OUT.
def save(name, x, peak=0.89):
    x = fade(x/np.max(np.abs(x))*peak); d = (x*32767).astype('<i2')
    with wave.open(os.path.join(OUT, name+'.wav'), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes(d.tobytes())

# Steel screw head / plate modes: stiff-bar-ish ratios, not harmonic, so it rings like metal.
HEAD = [1.0, 2.76, 5.40, 8.93]

def bites(rng, n, span, jitter):
    """n stick-slip bites over span seconds, unevenly spaced and of uneven strength."""
    at = np.sort(rng.uniform(0, span, n)) if jitter else np.linspace(0, span, n)
    return [(a, rng.uniform(0.45, 1.0)) for a in at]

def steel_bite(seed, f0=1150, n=3, span=0.07, grind=0.35, sec=0.22):
    """A: a few uneven metal bites that ring the screw head, over a short dry grind."""
    rng = np.random.default_rng(seed)
    # The excitation: a few sharp clicks at the bites, plus a soft band of grind noise.
    exc = buf(sec)
    for a, g in bites(rng, n, span, True):
        click = rng.uniform(-1, 1, int(0.0025*SR))*np.exp(-t(0.0025)/0.0006)
        add(exc, g*click, a)
    gr = band(rng.uniform(-1, 1, int((span+0.03)*SR)), 900, 5000)*np.hanning(int((span+0.03)*SR))
    add(exc, grind*gr*0.3, 0)
    # Ring the screw head's modes with it, and keep some of the raw click on top.
    h = ring([f0*r for r in HEAD], [0.05, 0.03, 0.018, 0.01], [1, 0.6, 0.35, 0.2], 0.12, rng)
    y = fftconvolve(exc, h)[:len(exc)] + 0.6*high(exc, 3000)
    return drive(y/np.max(np.abs(y)), 1.6)

def creak(seed, f0=780, rate=95, dur=0.12, sec=0.24):
    """B: a metal creak: a fast stick-slip pulse train (wobbling rate) through the plate's modes."""
    rng = np.random.default_rng(seed)
    # Pulses that speed up and slow down, loudest in the middle.
    exc = buf(sec); tt = 0.0
    while tt < dur:
        g = np.sin(np.pi*tt/dur)**0.7*rng.uniform(0.6, 1.0)
        add(exc, np.array([g, -0.6*g]), tt)
        tt += 1/(rate*(1 + 0.25*np.sin(2*np.pi*7*tt) + rng.uniform(-0.15, 0.15)))
    h = ring([f0*r for r in [1, 1.93, 2.71, 4.13, 5.6]], [0.03, 0.022, 0.015, 0.01, 0.007], [1, 0.8, 0.6, 0.4, 0.25], 0.1, rng)
    y = fftconvolve(exc, h)[:len(exc)]
    return drive(high(y, 300)/np.max(np.abs(y)), 2.0)

def scrape(seed, f0=950, dur=0.16, grain=180, sec=0.24):
    """C: metal scraping on metal: rough noise (grainy, stick-slip bumps) rubbing the head's modes."""
    rng = np.random.default_rng(seed)
    n = int(dur*SR); tt = t(dur)
    # A bumpy envelope of lowpassed noise, so the scrape is grainy rather than smooth.
    rough = np.abs(low(rng.uniform(-1, 1, n), grain))
    rough = rough/np.max(rough)
    shape = np.sin(np.pi*tt/dur)**0.6*(0.7 + 0.3*np.sin(2*np.pi*rng.uniform(9, 14)*tt))
    exc = buf(sec); add(exc, band(rng.uniform(-1, 1, n), 1500, 7000)*rough*shape, 0)
    h = ring([f0*r for r in [1, 2.41, 3.73, 5.12, 6.9]], [0.025, 0.018, 0.012, 0.008, 0.006],
             [1, 0.8, 0.6, 0.45, 0.3], 0.08, rng)
    y = fftconvolve(exc, h)[:len(exc)]
    y = y/np.max(np.abs(y)) + 0.5*exc/np.max(np.abs(exc))
    return drive(y/np.max(np.abs(y)), 1.8)

def thread_grind(seed, f0=520, dur=0.17, sec=0.25):
    """D: a heavier, lower thread grind: slow rough scrape with a few uneven bites and a dull steel ring."""
    rng = np.random.default_rng(seed)
    n = int(dur*SR); tt = t(dur)
    rough = np.abs(low(rng.uniform(-1, 1, n), 90)); rough = rough/np.max(rough)
    exc = buf(sec); add(exc, band(rng.uniform(-1, 1, n), 600, 4000)*rough*np.sin(np.pi*tt/dur)**0.5, 0)
    # A few sharp bites on top of the grind.
    for a, g in bites(rng, 3, dur*0.8, True):
        add(exc, 1.5*g*rng.uniform(-1, 1, int(0.002*SR))*np.exp(-t(0.002)/0.0005), a)
    h = ring([f0*r for r in [1, 1.71, 2.62, 3.9, 5.3]], [0.035, 0.025, 0.018, 0.012, 0.008],
             [1, 0.75, 0.55, 0.4, 0.25], 0.1, rng)
    y = fftconvolve(exc, h)[:len(exc)]
    y = y/np.max(np.abs(y)) + 0.3*exc/np.max(np.abs(exc))
    return drive(high(y, 150)/np.max(np.abs(y)), 2.0)

# Each sound and the two random seeds it's made with: two takes each.
takes = {
    'A_steel-bite':       (lambda s: steel_bite(s),          (11, 12)),
    'B_metal-creak':      (lambda s: creak(s),               (21, 22)),
    'C_metal-scrape':     (lambda s: scrape(s),              (31, 32)),
    'D_thread-grind':     (lambda s: thread_grind(s),        (41, 42)),
}
for name, (make, seeds) in takes.items():
    for k, s in enumerate(seeds, 1):
        save(f'screw-turn_{name}_take{k}', make(s))
