# First round of sound prototypes: three takes (A, B, C) of each of the overlay's sounds.
import numpy as np, wave, os, sys
# Sample rate, and the folder the WAVs go to (the first argument).
SR = 44100
OUT = sys.argv[1]
os.makedirs(OUT, exist_ok=True)
# Fixed seed, so every run makes the same sounds.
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
        # Four ratchet teeth, each a little lower.
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes(d.tobytes())

# Sums clips of different lengths.
def S(*xs):
    n=max(len(x) for x in xs); y=np.zeros(n)
    for x in xs: y[:len(x)]+=x
    return y
# A short click: band-passed noise with a fast decay.
def tick(dur=0.03, f=2500, q=4, decay=0.004, level=1.0):
    return level*bp(noise(dur), f, q)*env(dur, decay)*6

# ---------- screw turn ----------
# A: dry steel ratchet, gritty teeth
# The bounces: later ones quieter.
b = buf(0.16)
for i,at in enumerate([0,0.035,0.07,0.105]): add(b, tick(0.03, 3200-200*i, 3, 0.003), at)
save('screw-turn_A_steel-ratchet', drive(b,3))
# B: screwdriver bite: low grind + creak
tt=t(0.22); grind = bp(noise(0.22), 900, 2)*(0.5+0.5*np.sin(2*np.pi*38*tt))**2*np.minimum(1,tt/0.02)*np.exp(-tt/0.12)
save('screw-turn_B_grinding-bite', S(drive(grind*4,2.5), add(buf(0.22), tick(0.03,1800,3,0.005,0.8), 0.15)))
# C: rusty squeak + click
tt=t(0.2); sq = np.sin(2*np.pi*(1400+300*np.sin(2*np.pi*9*tt))*tt)*np.exp(-tt/0.05)*0.4
save('screw-turn_C_rusty-squeak', S(drive(bp(sq+0.2*noise(0.2),1500,3)*3,2), add(buf(0.2), tick(0.03,2600,4,0.004), 0.12)))

# ---------- screw out ----------
# A: screw drops on concrete: two bounces of a small steel part
# The impact: a burst of noise plus the plate's ringing partials.
b = buf(0.5)
for at,l in [(0,1),(0.13,0.5),(0.22,0.25),(0.27,0.12)]:
    # Then the rattle: smaller hits, fainter each time.
    add(b, l*S(modes(0.2,[3150,5230,7810],[0.05,0.03,0.02]), 0.6*tick(0.02,6000,2,0.002)), at)
save('screw-out_A_bounce-on-floor', b)
# B: dull pop as the thread lets go
tt=t(0.12); pop = np.sin(2*np.pi*(220*np.exp(-tt/0.03)+90)*tt)*np.exp(-tt/0.03) + 0.4*bp(noise(0.12),700,2)*np.exp(-tt/0.01)
save('screw-out_B_thread-pop', drive(pop*2,2))
# C: clink into a metal tray
save('screw-out_C_tray-clink', S(modes(0.45,[1870,2730,4410,6120],[0.18,0.12,0.07,0.04],[1,0.7,0.5,0.3]), 0.5*tick(0.02,5000,2,0.002)))

# ---------- plate drop ----------
# A: heavy steel plate onto concrete, rattling
b = buf(1.4)
hit = S(drive(lp(noise(0.08),2500)*env(0.08,0.02)*3,2), modes(1.2,[98,231,377,612,893,1340],[0.5,0.35,0.25,0.18,0.12,0.08],[1,0.8,0.6,0.5,0.4,0.3]))
add(b, hit, 0)
for at,l in [(0.18,0.5),(0.27,0.3),(0.33,0.2),(0.37,0.12),(0.4,0.08)]: add(b, l*S(modes(0.3,[231,612,1340],[0.1,0.06,0.04]), tick(0.03,1500,2,0.006)), at)
save('plate-drop_A_steel-on-concrete', drive(b,1.5))
# B: hollow box thud, muffled
tt=t(0.9); thud = np.sin(2*np.pi*(70+60*np.exp(-tt/0.03))*tt)*np.exp(-tt/0.15) + 0.5*lp(noise(0.9),600)*np.exp(-tt/0.05)*3
save('plate-drop_B_hollow-thud', drive(S(thud, 0.3*modes(0.9,[340,710],[0.2,0.12])),2))
# C: trashy clang, bitcrushed
c = S(modes(1.0,[143,319,527,788,1177,1690,2410],[0.4,0.3,0.22,0.16,0.12,0.08,0.05]), lp(noise(1.0),4000)*env(1.0,0.03)*2)
save('plate-drop_C_crushed-clang', crush(drive(c,3),5,4))

# ---------- switch ----------
# A: heavy breaker throw: clunk + spring
tt=t(0.35); clunk = np.sin(2*np.pi*(60+80*np.exp(-tt/0.01))*tt)*np.exp(-tt/0.06) + lp(noise(0.35),1800)*np.exp(-tt/0.01)*2
spring = 0.2*np.sin(2*np.pi*(480+40*np.sin(2*np.pi*30*tt))*tt)*np.exp(-tt/0.1)
save('switch_A_breaker-clunk', drive(clunk+spring,2.5))
# B: knife switch with arc crackle
b = buf(0.6); add(b, tick(0.04,1200,2,0.01,1.5), 0)
tt=t(0.4); arc = hp(noise(0.4),2000)*(rng.random(len(tt))<0.08)*np.exp(-tt/0.12)*1.5 + 0.3*np.sin(2*np.pi*50*tt)*drive(np.sin(2*np.pi*100*tt),4)*np.exp(-tt/0.15)
add(b, arc, 0.02)
save('switch_B_arc-crackle', b)
# C: old toggle: two-stage snap
b = buf(0.18); add(b, tick(0.03,2200,3,0.004,0.7), 0); add(b, drive(S(tick(0.04,900,1.5,0.008,1.4),0.5*np.sin(2*np.pi*130*t(0.04))*env(0.04,0.015)),2), 0.035)
save('switch_C_toggle-snap', b)

# ---------- put it back ----------
# Two racks, the second higher.
tt=t(0.12)
save('put-back_A_rubber-press', drive(lp(noise(0.12),900)*np.exp(-tt/0.015)*3 + 0.6*np.sin(2*np.pi*140*tt)*np.exp(-tt/0.03),2))
b = buf(0.25); add(b, tick(0.03,1600,3,0.004), 0); add(b, 0.7*tick(0.03,1300,3,0.004), 0.09)
save('put-back_B_click-and-release', b)
# A rising whine (pitch climbs with the square of time), then a square-wave beep.
save('put-back_C_relay-latch', drive(S(tick(0.05,700,1.5,0.012,1.5), 0.4*modes(0.15,[1900,2900],[0.03,0.02])),3))

# ---------- buttons (info / expand / minimise) ----------
save('button_A_dry-tick', drive(tick(0.03,1900,2.5,0.003),2))
tt=t(0.05); save('button_B_crt-blip', crush(np.sign(np.sin(2*np.pi*880*tt))*np.exp(-tt/0.012)*0.6 + 0.3*noise(0.05)*np.exp(-tt/0.004),4,6))
save('button_C_bakelite-click', S(tick(0.04,1100,2,0.006), 0.4*tick(0.04,3500,3,0.002)))

# ---------- lucky ----------
# A: shell racked: chk-chk
b = buf(0.45)
for at,f in [(0,900),(0.16,1300)]: add(b, drive(S(tick(0.06,f,1.5,0.012,1.4),0.4*modes(0.1,[2300,3700],[0.03,0.02])),2.5), at)
save('lucky_A_shotgun-rack', b)
# B: defib charge whine up + ready beep
tt=t(0.6); whine = np.sin(2*np.pi*np.cumsum(300+2500*(tt/0.6)**2)/SR)*np.minimum(1,tt/0.05)*0.5
b = buf(0.8); add(b, whine, 0); add(b, 0.5*np.sign(np.sin(2*np.pi*1500*t(0.12)))*env(0.12,0.2,0.002), 0.62)
save('lucky_B_defib-charge', lp(b,6000))
# C: low gritty "ding" bell through a cheap speaker
save('lucky_C_dirty-bell', crush(drive(modes(0.8,[523,1046,1569,2310],[0.4,0.25,0.15,0.08],[1,0.5,0.3,0.2]),2.5),6,3))

# ---------- unlucky ----------
# A: heartbeat thump-thump, low
# Five detuned drone notes, slowly wavering.
b = buf(0.8)
for at,l in [(0,1),(0.2,0.7)]:
    tt=t(0.2); add(b, l*np.sin(2*np.pi*(45+30*np.exp(-tt/0.02))*tt)*np.exp(-tt/0.06), at)
save('unlucky_A_heartbeat', drive(b*1.5,2))
# B: tape-stop drop
tt=t(0.6); f = 330*(1-tt/0.6)**2+30
save('unlucky_B_tape-stop', drive(lp(np.sign(np.sin(2*np.pi*np.cumsum(f)/SR))*np.exp(-tt/0.3),1500)*0.8,2))
# C: flatline buzz, short
tt=t(0.5); save('unlucky_C_flatline-buzz', crush(drive(np.sin(2*np.pi*110*tt)+0.5*np.sin(2*np.pi*165*tt),5)*np.minimum(1,tt/0.01)*np.minimum(1,(0.5-tt)/0.05),5,4)*0.6)
# List what was written.

# ---------- GOD ----------
# A: sub drone + distorted choir-ish swell
tt=t(2.0); sw = np.sin(np.pi*tt/2.0)**1.5
dr = sum(np.sin(2*np.pi*f*tt*(1+0.004*np.sin(2*np.pi*0.3*tt+k))) for k,f in enumerate([36.7,55,73.4,110.1,146.8]))
save('god_A_sub-drone', S(drive(dr*sw*0.6,2), 0.15*bp(noise(2.0),440,6)*sw))
# B: reversed cymbal swell into a low hit
tt=t(1.2); rev = (hp(noise(1.2),3000)*np.exp(-tt/0.4))[::-1]*0.7
b = buf(1.7); add(b, rev, 0); add(b, drive(np.sin(2*np.pi*(40+40*np.exp(-t(0.5)/0.03))*t(0.5))*np.exp(-t(0.5)/0.15)*2,3), 1.2)
save('god_B_reverse-swell-hit', b)
# C: detuned organ through a broken radio
tt=t(1.8); org = sum(np.sign(np.sin(2*np.pi*f*tt))*0.3 for f in [65.4,65.9,98.0,130.8])*np.sin(np.pi*tt/1.8)
save('god_C_broken-radio-organ', crush(lp(org,1200)*(0.7+0.3*(rng.random(len(tt))<0.97)),5,5) + 0.08*hp(noise(1.8),2500)*np.sin(np.pi*tt/1.8))
print(sorted(os.listdir(OUT)))
