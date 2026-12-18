# Prototypes for the plate falling away out of sight (a muffled, distant landing).
import numpy as np, wave, os, sys
# Sample rate, and the folder the WAVs go to (the first argument).
SR = 44100
OUT = sys.argv[1]
os.makedirs(OUT, exist_ok=True)
rng = np.random.default_rng(3)

# Sample times for a clip of sec seconds.
def t(sec): return np.arange(int(sec*SR))/SR
# A silent clip of sec seconds.
def buf(sec): return np.zeros(int(sec*SR))
# Mixes x into b starting at `at` seconds (cut off at the end of b).
def add(b, x, at):
    i = int(at*SR); n = min(len(x), len(b)-i)
    if n > 0: b[i:i+n] += x[:n]
    return b
# White noise.
def noise(sec): return rng.uniform(-1,1,int(sec*SR))
def lp(x, cutoff):  # one-pole lowpass
    a = np.exp(-2*np.pi*cutoff/SR); y = np.empty_like(x); s = 0.0
    for i,v in enumerate(x): s = (1-a)*v + a*s; y[i] = s
    return y
# Highpass: the signal minus its lowpass.
def hp(x, cutoff): return x - lp(x, cutoff)
def bp(x, f, q=8):  # biquad bandpass
    w = 2*np.pi*f/SR; al = np.sin(w)/(2*q)
    b0, b1, b2 = al, 0, -al; a0, a1, a2 = 1+al, -2*np.cos(w), 1-al
    y = np.zeros_like(x); x1=x2=y1=y2=0.0
    for i,v in enumerate(x):
        o = (b0*v + b1*x1 + b2*x2 - a1*y1 - a2*y2)/a0
        x2,x1,y2,y1 = x1,v,y1,o; y[i]=o
    return y
# A fast attack, then an exponential decay.
def env(sec, decay, attack=0.0005):
    tt = t(sec); return np.minimum(1, tt/attack) * np.exp(-tt/decay)
# Ringing partials: sines at freqs, each fading at its own rate (metal, bells).
def modes(sec, freqs, decays, amps=None):
    tt = t(sec); x = np.zeros_like(tt)
    for k,(f,d) in enumerate(zip(freqs, decays)):
        a = 1 if amps is None else amps[k]
        x += a*np.sin(2*np.pi*f*tt + rng.uniform(0,6))*np.exp(-tt/d)
    return x
# Soft clipping (tanh), louder k = dirtier.
def drive(x, k): return np.tanh(k*x)/np.tanh(k)
# Bitcrusher: holds samples and rounds them to fewer levels.
def crush(x, bits=6, hold=3):
    y = np.repeat(x[::hold], hold)[:len(x)]; q = 2**bits
    return np.round(y*q)/q
# Scales to the peak and fades the last 4 ms to avoid a click.
def norm(x, peak=0.89):
    m = np.max(np.abs(x)) or 1; x = x/m*peak
    f = min(len(x), int(0.004*SR)); x[-f:] *= np.linspace(1,0,f); return x
# Writes a 16-bit mono WAV into OUT.
def save(name, x):
    x = norm(x); d = (x*32767).astype('<i2')
    with wave.open(os.path.join(OUT, name+'.wav'), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes(d.tobytes())

# Sums clips of different lengths.
def S(*xs):
    n=max(len(x) for x in xs); y=np.zeros(n)
    for x in xs: y[:len(x)]+=x
    return y
# A short click: band-passed noise with a fast decay.
def tick(dur=0.03, f=2500, q=4, decay=0.004, level=1.0):
    return level*bp(noise(dur), f, q)*env(dur, decay)*6




# plate gone: the plate landing far below, off-screen
b = buf(1.4)
hit = S(drive(lp(noise(0.08),2500)*env(0.08,0.02)*3,2), modes(1.2,[98,231,377,612,893,1340],[0.5,0.35,0.25,0.18,0.12,0.08],[1,0.8,0.6,0.5,0.4,0.3]))
add(b, hit, 0)
for at,l in [(0.18,0.5),(0.27,0.3),(0.33,0.2),(0.37,0.12),(0.4,0.08)]: add(b, l*S(modes(0.3,[231,612,1340],[0.1,0.06,0.04]), tick(0.03,1500,2,0.006)), at)
# Lowpassed so it sounds far away.
save('plate-gone_A_distant-steel-landing', lp(drive(b,1.5),1800))
tt=t(0.9); thud = np.sin(2*np.pi*(70+60*np.exp(-tt/0.03))*tt)*np.exp(-tt/0.12) + lp(noise(0.9),500)*np.exp(-tt/0.04)*3
b = buf(1.0); add(b, drive(S(thud, 0.4*modes(0.9,[231,612],[0.15,0.08])),2), 0); add(b, 0.25*S(modes(0.3,[231,612],[0.08,0.05]), tick(0.03,1200,2,0.006)), 0.16)
save('plate-gone_B_heavy-thud-rattle', lp(b,2500))
