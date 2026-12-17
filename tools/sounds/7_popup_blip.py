import numpy as np, wave, os, sys
# usage: 7_popup_blip.py <output folder>/ <the button-1.wav to compare with>
# Prototypes for the soft blip as a pop-up (mod update, game updated) comes up. Each is written at
# a trial level of 0.20 (as in 5_pick_and_level.py), plus a preview: each blip, then the button tick.
SR = 44100
OUT = sys.argv[1]; os.makedirs(OUT, exist_ok=True)
rng = np.random.default_rng(7)

def t(sec): return np.arange(int(sec*SR))/SR
def drive(x, k): return np.tanh(k*x)/np.tanh(k)
def crush(x, bits=6, hold=3):
    y = np.repeat(x[::hold], hold)[:len(x)]; q = 2**bits
    return np.round(y*q)/q
def lp(x, cutoff):  # one-pole lowpass
    a = np.exp(-2*np.pi*cutoff/SR); y = np.empty_like(x); s = 0.0
    for i,v in enumerate(x): s = (1-a)*v + a*s; y[i] = s
    return y
def shape(tt, dur, attack=0.004, release=0.03):
    return np.minimum(1, tt/attack)*np.clip((dur-tt)/release, 0, 1)
def tone(freqs, dur, decay, k=1.0, attack=0.004):
    tt = t(dur)
    x = sum(a*np.sin(2*np.pi*np.cumsum(np.full_like(tt, f) if np.isscalar(f) else f)/SR) for f,a in freqs)
    return drive(x, k)*np.exp(-tt/decay)*shape(tt, dur, attack)
def seq(*parts):  # (start, sound)
    n = max(int(s*SR)+len(x) for s,x in parts); y = np.zeros(n)
    for s,x in parts: i = int(s*SR); y[i:i+len(x)] += x
    return y
LEVEL = 0.20
def finish(x):
    x = x/(np.max(np.abs(x)) or 1)*0.89
    f = int(0.004*SR); x[-f:] *= np.linspace(1,0,f)
    return x*LEVEL
def save(name, x):
    with wave.open(os.path.join(OUT, name+'.wav'), 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes((x*32767).astype('<i2').tobytes())

opts = {}
# A: one CRT blip, a short square-ish bleep, bit-crushed like the luck buzzers.
opts['A_crt-blip'] = crush(tone([(988,1),(1976,0.25)], 0.11, 0.06, k=3), 6, 3)
# B: a terminal chirp, two quick rising blips.
opts['B_terminal-chirp'] = crush(seq((0, tone([(740,1),(1480,0.2)], 0.06, 0.04, k=2.5)),
                                     (0.075, tone([(1109,1),(2218,0.2)], 0.09, 0.05, k=2.5))), 6, 3)
# C: a soft radar ping, a pure tone with a long, quiet tail.
tt = t(0.45)
ping = np.sin(2*np.pi*1320*tt)*np.exp(-tt/0.12) + 0.3*np.sin(2*np.pi*2640*tt)*np.exp(-tt/0.05)
opts['C_radar-ping'] = ping*shape(tt, 0.45, 0.002, 0.1)
# D: an old pager, a mellow low bleep, rounded off.
opts['D_low-pager'] = lp(tone([(587,1),(1174,0.35)], 0.14, 0.12, k=4), 2200)
# E: a CRT warming up, a tiny upward sweep into the blip.
tt = t(0.13); f = 520 + 520*np.minimum(1, tt/0.05)
opts['E_rising-blip'] = crush(tone([(f,1),(2*f,0.2)], 0.13, 0.09, k=2.5), 6, 3)

# Round 2: D, much deeper. Same shape and level, the pitch down (the rounding-off follows it).
deeper = {}
for name, f in {'D2_pager-294hz':294, 'D3_pager-220hz':220, 'D4_pager-165hz':165, 'D5_pager-110hz':110}.items():
    deeper[name] = lp(tone([(f,1),(2*f,0.35)], 0.16, 0.13, k=4), 2200*f/587)

# Round 3: the deeper D played twice, "duh-dun": a shorter first hit, then the full one.
def pager(f, dur, decay): return lp(tone([(f,1),(2*f,0.35)], dur, decay, k=4), 2200*f/587)
double = {}
for name, f in {'D2x2_pager-294hz':294, 'D3x2_pager-220hz':220, 'D4x2_pager-165hz':165, 'D5x2_pager-110hz':110}.items():
    double[name] = seq((0, 0.8*pager(f, 0.10, 0.08)), (0.16, pager(f, 0.16, 0.13)))

# Round 4: D2x2 as "duh, din": a tighter gap, and the second hit higher, gliding up as it sounds.
def glide(f0, f1, dur, decay, rise=0.06):
    tt = t(dur); f = f0 + (f1-f0)*np.minimum(1, tt/rise)
    return lp(tone([(f,1),(2*f,0.35)], dur, decay, k=4), 2200*f1/587)
din = {
    'D2up_A_fourth':  seq((0, 0.8*pager(294, 0.08, 0.07)), (0.10, glide(330, 392, 0.16, 0.13))),
    'D2up_B_fifth':   seq((0, 0.8*pager(294, 0.08, 0.07)), (0.10, glide(370, 440, 0.16, 0.13))),
    'D2up_C_octave':  seq((0, 0.8*pager(294, 0.08, 0.07)), (0.10, glide(440, 588, 0.16, 0.13))),
    'D2up_D_fifth-tightest': seq((0, 0.8*pager(294, 0.07, 0.06)), (0.075, glide(370, 440, 0.16, 0.13))),
}

# Round 6: "duh, din" up a fourth (round 4's A), with a rolling-R growl: the tone is chopped
# into fast, rounded pulses (a flutter at 25 to 40 a second), like a trilled R, at the same pitch.
def roll(x, rate, depth):
    tt = t(len(x)/SR); g = 0.5 + 0.5*np.sin(2*np.pi*rate*tt + rng.uniform(0, 6))
    return x*(1 - depth + depth*g**2)
def growl(rate, depth):
    return seq((0, 0.8*roll(pager(294, 0.08, 0.07), rate, depth)), (0.10, roll(glide(330, 392, 0.16, 0.13), rate, depth)))
rolled = {
    'D2up_A_roll1_soft-30hz': growl(30, 0.6),
    'D2up_A_roll2_30hz': growl(30, 0.9),
    'D2up_A_roll3_slower-24hz': growl(24, 0.95),
    'D2up_A_roll4_faster-38hz': growl(38, 0.95),
}

tick = None
if len(sys.argv) > 2:
    with wave.open(sys.argv[2]) as w: tick = np.frombuffer(w.readframes(w.getnframes()), '<i2')/32767
track = [np.zeros(int(0.4*SR))]
for name, x in opts.items():
    x = finish(x); save('popup-blip_'+name, x)
    track += [x, np.zeros(int(0.9*SR))]
    if tick is not None: track += [tick, np.zeros(int(0.9*SR))]
save('preview_each-blip-then-close-click', np.concatenate(track))
OUT = os.path.join(OUT, 'round-2'); os.makedirs(OUT, exist_ok=True)
track = [np.zeros(int(0.4*SR))]
for name, x in deeper.items():
    x = finish(x); save('popup-blip_'+name, x)
    track += [x, np.zeros(int(0.9*SR))]
    if tick is not None: track += [tick, np.zeros(int(0.9*SR))]
save('preview_deeper-D-then-close-click', np.concatenate(track))
OUT = os.path.join(os.path.dirname(OUT), 'round-3'); os.makedirs(OUT, exist_ok=True)
track = [np.zeros(int(0.4*SR))]
for name, x in double.items():
    x = finish(x); save('popup-blip_'+name, x)
    track += [x, np.zeros(int(0.9*SR))]
    if tick is not None: track += [tick, np.zeros(int(0.9*SR))]
save('preview_double-D-then-close-click', np.concatenate(track))
OUT = os.path.join(os.path.dirname(OUT), 'round-4'); os.makedirs(OUT, exist_ok=True)
track = [np.zeros(int(0.4*SR))]
for name, x in din.items():
    x = finish(x); save('popup-blip_'+name, x)
    track += [x, np.zeros(int(0.9*SR))]
    if tick is not None: track += [tick, np.zeros(int(0.9*SR))]
save('preview_duh-din-then-close-click', np.concatenate(track))
OUT = os.path.join(os.path.dirname(OUT), 'round-6'); os.makedirs(OUT, exist_ok=True)
track = [np.zeros(int(0.4*SR))]
for name, x in rolled.items():
    x = finish(x); save('popup-blip_'+name, x)
    track += [x, np.zeros(int(0.9*SR))]
    if tick is not None: track += [tick, np.zeros(int(0.9*SR))]
save('preview_rolling-r-then-close-click', np.concatenate(track))
