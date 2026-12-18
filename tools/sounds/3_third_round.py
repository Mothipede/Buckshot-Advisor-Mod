# Third round of sound prototypes: the last tweaks to the screw turn and the lucky buzzer.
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



# screw turn: original A, lower and bassier
# The first round's steel ratchet, pitched by shift, with some low body under each tooth.
def ratchet(shift, body, dr):
    b = buf(0.18)
    for i,at in enumerate([0,0.035,0.07,0.105]):
        k = tick(0.035, (3200-200*i)*shift, 3, 0.0035)
        k = S(k, body*np.sin(2*np.pi*(3200*shift/7)*t(0.035))*env(0.035,0.01))
        add(b, k, at)
    return drive(b, dr)
save('screw-turn_A5_lower', ratchet(0.6, 0.4, 3))
save('screw-turn_A6_lowest-bassy', ratchet(0.42, 0.8, 3.5))
# lucky: unlucky D, pitched up and resolved
# The second round's buzzer, without the gate.
def buzz(freqs, dur, dk=5, bits=5, bend=0.0):
    tt=t(dur); fm = 1 - bend*(tt/dur)
    x = drive(sum(np.sin(2*np.pi*np.cumsum(f*fm)/SR) for f in freqs), dk)
    x *= np.minimum(1, tt/0.008)*np.minimum(1, (dur-tt)/0.04)
    return crush(x, bits, 4)
save('lucky_G_higher-buzzer', buzz([184,276,194], 0.45, 6))
save('lucky_H_higher-rising-buzzer', buzz([165,247,175], 0.45, 6, bend=-0.25))
