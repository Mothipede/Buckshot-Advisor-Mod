# Second round of sound prototypes: variations on the takes picked from the first round.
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


# ===== round 2 =====
# screw turn: variants of A (steel ratchet)
# Each variant: (teeth, gap between them, top pitch, drive, how much low body).
for name,(teeth,gap,f0,dr,body) in {
 'A2_tighter-heavier':(4,0.03,2400,3.5,0.5),
 'A3_slow-deep-ratchet':(3,0.05,1700,4,0.8),
 'A4_long-wrench-pull':(6,0.028,2800,3,0.35),
}.items():
    b = buf(gap*teeth+0.08)
    for i in range(teeth):
        k = tick(0.04, f0-120*i, 2.5, 0.004)
        k = S(k, body*np.sin(2*np.pi*(f0/6)*t(0.04))*env(0.04,0.008))
        add(b, k*(1-0.08*i), i*gap)
    save('screw-turn_'+name, drive(b, dr))

# screw out: a thick "toof" pop, no boom
# Each variant: (pitch, decay, how much noise, noise cutoff).
for name,(f,dec,nz,cut) in {
 'D_thick-toof':(150,0.035,0.6,700),
 'E_dull-thunk':(115,0.05,0.45,500),
 'F_wooden-knock':(210,0.025,0.8,1100),
}.items():
    tt=t(0.18)
    body = np.sin(2*np.pi*(f+90*np.exp(-tt/0.008))*tt)*np.exp(-tt/dec)
    air = lp(noise(0.18),cut)*np.exp(-tt/0.012)*nz*4
    save('screw-out_'+name, drive(body+air, 2.2))

# screw gone: the tray clink, for when it falls off the bottom of the screen
save('screw-gone_C_tray-clink', S(modes(0.45,[1870,2730,4410,6120],[0.18,0.12,0.07,0.04],[1,0.7,0.5,0.3]), 0.5*tick(0.02,5000,2,0.002)))
save('screw-gone_C2_softer-distant-clink', lp(S(modes(0.5,[1870,2730,4410],[0.2,0.12,0.07],[1,0.6,0.3]), 0.3*tick(0.02,5000,2,0.002)),3500)*0.6)

# put it back: something happening in reverse
# Plays a clip backwards, with a little silence after it.
def rev(x, tail=0.02):
    y = x[::-1].copy(); return S(y, np.zeros(int(tail*SR)))
clang = S(modes(0.9,[143,319,527,788,1177],[0.4,0.3,0.22,0.16,0.12]), lp(noise(0.9),3000)*env(0.9,0.03)*2)
save('put-back_D_reverse-clang', rev(drive(clang,2)))
tt=t(0.7); suck = hp(noise(0.7),1500)*np.exp(-tt/0.25)
b = S(rev(suck*0.8), np.zeros(int(0.8*SR)))
add(b, drive(tick(0.05,900,1.5,0.01,1.3),2), 0.7)
save('put-back_E_reverse-whoosh-snap', b)
tt=t(0.6); arc = hp(noise(0.6),2000)*(rng.random(len(tt))<0.08)*np.exp(-tt/0.15)*1.5 + 0.35*drive(np.sin(2*np.pi*100*tt),4)*np.exp(-tt/0.2)
save('put-back_F_reverse-arc', rev(arc))

# buttons: one small tick
save('button_D_single-tick', tick(0.03,1600,3,0.004))
save('button_E_single-tick-lower', drive(tick(0.03,1150,2.5,0.005),1.5))
save('button_F_single-tick-tight', tick(0.02,2100,4,0.0025))

# unlucky: the flatline buzz family, more "wrong"
# A detuned, distorted, bitcrushed buzz; bend sags (or with a negative value raises) the pitch.
def buzz(freqs, dur, dk=5, bits=5, bend=0.0, gate=None):
    tt=t(dur); fm = 1 - bend*(tt/dur)
    x = sum(np.sin(2*np.pi*np.cumsum(f*fm)/SR) for f in freqs)
    x = drive(x, dk)
    if gate is not None: x *= gate(tt)
    x *= np.minimum(1, tt/0.008)*np.minimum(1, (dur-tt)/0.04)
    return crush(x, bits, 4)
save('unlucky_D_wrong-buzzer', buzz([92,138,97], 0.55, 6))
save('unlucky_E_two-wrong-buzzes', S(S(buzz([98,147],0.18,6), np.zeros(int(0.42*SR))), S(np.zeros(int(0.24*SR)), buzz([87,131],0.3,6))))
save('unlucky_F_sagging-buzz', buzz([110,165,104], 0.7, 5, 5, bend=0.35))
# lucky: the same family, but "right": rising, cleaner, two up
save('lucky_D_right-buzzer', buzz([147,220,294], 0.35, 3, 6))
save('lucky_E_two-up-buzzes', S(S(buzz([131,196],0.14,3,6), np.zeros(int(0.36*SR))), S(np.zeros(int(0.17*SR)), buzz([196,294],0.2,3,6))))
save('lucky_F_rising-buzz', buzz([123,185,247], 0.45, 3.5, 6, bend=-0.3))

# GOD: A as it was, plus A with an impact up front
tt=t(2.0); sw = np.sin(np.pi*tt/2.0)**1.5
dr = sum(np.sin(2*np.pi*f*tt*(1+0.004*np.sin(2*np.pi*0.3*tt+k))) for k,f in enumerate([36.7,55,73.4,110.1,146.8]))
godA = S(drive(dr*sw*0.6,2), 0.15*bp(noise(2.0),440,6)*sw)
save('god_A_sub-drone', godA)
# The same drone, but hitting at once and fading, with a falling boom under it.
tt=t(2.4); sw2 = np.minimum(1,tt/0.02)*np.exp(-tt/1.4)
dr2 = sum(np.sin(2*np.pi*f*tt*(1+0.004*np.sin(2*np.pi*0.3*tt+k))) for k,f in enumerate([36.7,55,73.4,110.1,146.8]))
boom = np.sin(2*np.pi*(32+70*np.exp(-tt/0.04))*tt)*np.exp(-tt/0.5)
save('god_A2_impact-then-drone', drive(dr2*sw2*0.5 + boom*1.2, 2.2))
