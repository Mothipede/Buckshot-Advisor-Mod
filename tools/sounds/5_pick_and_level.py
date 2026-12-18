# Copies the chosen take for each of the overlay's sounds, at its own volume, into numbered files.
import wave, array, os, sys
# usage: 5_pick_and_level.py <folder with the rounds' prototypes>/ <output folder>/
P=sys.argv[1]
OUT=sys.argv[2]; os.makedirs(OUT, exist_ok=True)
# Start from an empty output folder.
for f in os.listdir(OUT): os.remove(OUT+f)
# Which prototype each sound uses, and how loud (a multiplier on the samples).
picks=[ # slot, source, level
 ('01_screw-turn-1','round-4/screw-turn_C_metal-scrape_take1',0.124),
 ('02_screw-turn-2','round-4/screw-turn_D_thread-grind_take1',0.113),
 ('03_screw-out','round-2/screw-out_D_thick-toof',0.45),
 ('04_screw-gone','round-2/screw-gone_C2_softer-distant-clink',0.20),
 ('05_plate-drop','switch_C_toggle-snap',0.48),
 ('06a_plate-gone-option-A','round-3/plate-gone_A_distant-steel-landing',0.375),
 ('06b_plate-gone-option-B','round-3/plate-gone_B_heavy-thud-rattle',0.60),
 ('07_switch','switch_B_arc-crackle',1.12),
 ('08_put-back','round-2/put-back_D_reverse-clang',0.124),
 ('09_button-1','button_A_dry-tick',0.28),
 ('10_button-2','round-2/button_F_single-tick-tight',0.35),
 ('11_lucky','round-3/lucky_G_higher-buzzer',0.1425),
 ('12_unlucky','round-2/unlucky_D_wrong-buzzer',0.1615),
 ('13_god','round-2/god_A_sub-drone',0.70),
]
# All the picks one after another, for a single listen.
SR=44100; track=array.array('h')
# A WAV's 16-bit samples.
def read(p):
    w=wave.open(P+p+'.wav'); return array.array('h', w.readframes(w.getnframes()))
# Writes 16-bit mono samples as a WAV.
def write(path, a):
    w=wave.open(path,'wb'); w.setnchannels(1); w.setsampwidth(2); w.setframerate(SR); w.writeframes(a.tobytes()); w.close()
for slot,src,lvl in picks:
    # Scale the take to its level.
    a=array.array('h',(int(x*lvl) for x in read(src)))
    write(OUT+slot+'.wav', a)
    # A short gap, then the sound, on the preview track.
    track.extend(array.array('h',[0])*int(0.6*SR)); track.extend(a)
track.extend(array.array('h',[0])*int(0.4*SR))
write(OUT+'preview-all-in-order.wav', track)
# The preview's length in seconds.
print(len(track)/SR)
