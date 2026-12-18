# The stats window's hover tick: a tiny, quiet tap each time the mouse moves onto another move
# (on the trace or in the table), or onto any button or shell of the panel.
# A short burst of band-passed noise with a whisper of low body,
# levelled well under the button ticks, since a sweep across the trace plays a run of them.
#   python3 8_hover_tick.py out/      -> out/hover-tick.wav (copied to BuckshotAdvisor/Sounds/)
import numpy as np, wave, os, sys
SR = 44100
OUT = sys.argv[1]
os.makedirs(OUT, exist_ok=True)
rng = np.random.default_rng(8)

# Sample times for a clip of sec seconds.
def t(sec): return np.arange(int(sec*SR))/SR
def bp(x, f, q):  # biquad bandpass
    w = 2*np.pi*f/SR; al = np.sin(w)/(2*q)
    b0, b2 = al, -al; a0, a1, a2 = 1+al, -2*np.cos(w), 1-al
    y = np.zeros_like(x); x1=x2=y1=y2=0.0
    for i,v in enumerate(x):
        o = (b0*v + b2*x2 - a1*y1 - a2*y2)/a0
        x2,x1,y2,y1 = x1,v,y1,o; y[i]=o
    return y

# 18 ms long.
dur = 0.018
tt = t(dur)
attack = np.minimum(1, tt/0.0003)
# The tap: band-passed noise with a very fast decay.
tap = bp(rng.uniform(-1, 1, len(tt)), 2300, 2.2) * attack * np.exp(-tt/0.0016)
# The body: a quiet 420 Hz sine, gone almost as fast.
body = np.sin(2*np.pi*420*tt) * attack * np.exp(-tt/0.0025) * 0.35
x = tap/np.max(np.abs(tap)) + body
x = x/np.max(np.abs(x)) * 0.0650         # about a quarter of the button ticks' peak
# Fade the last 3 ms out, then write a 16-bit mono WAV.
f = int(0.003*SR); x[-f:] *= np.linspace(1, 0, f)
with wave.open(os.path.join(OUT, 'hover-tick.wav'), 'wb') as w:
    w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes((x*32767).astype('<i2').tobytes())
