"""Render the original 32-bar SteveBench loop. Uses only synthesized instruments."""
import wave
from pathlib import Path

import numpy as np

RATE = 24000
BEAT = RATE * 3 // 4  # 80 BPM
FRAMES = 128 * BEAT
rng = np.random.default_rng(7723)
mix = np.zeros((FRAMES, 2))
keys = np.zeros_like(mix)


def add(bus, beat, sound, gain, pan=0):
    start = round(beat * BEAT) % FRAMES
    stereo = sound[:, None] * gain * np.sqrt([(1-pan)/2, (1+pan)/2])
    first = min(len(sound), FRAMES - start)
    bus[start:start+first] += stereo[:first]
    if first < len(sound):
        bus[:len(sound)-first] += stereo[first:]


def clock(seconds):
    return np.arange(round(RATE * seconds)) / RATE


def band(noise, low, high, order=3):
    freq = np.fft.rfftfreq(len(noise),1/RATE)
    gain = (freq/np.hypot(freq,low))**order / np.sqrt(1+(freq/high)**(2*order))
    return np.fft.irfft(np.fft.rfft(noise)*gain,n=len(noise))


def tone(midi, seconds, voice):
    t = clock(seconds + .48)
    f = 440 * 2 ** ((midi-69)/12)
    phase = 2*np.pi*f*t + .022*np.sin(2*np.pi*4.1*t)
    if voice == "keys":
        sound = np.sin(phase + 1.5*np.exp(-3.8*t)*np.sin(2*phase)) + .16*np.sin(2*phase+.4)
        env = (1-np.exp(-t*65)) * (.60*np.exp(-2.1*t)+.4*np.exp(-.43*t))
    elif voice == "bass":
        sound = np.sin(phase) + .30*np.sin(2*phase) + .10*np.sin(3*phase)
        env = (1-np.exp(-t*95))*np.exp(-1.6*t)
    else:
        sound = np.sin(phase+.55*np.sin(2*phase)) + .19*np.sin(2*phase)
        env = (1-np.exp(-t*48))*np.exp(-2.7*t)
    return sound*env*np.exp(-np.maximum(0,t-seconds)*9)


def percussion(kind, opening=0):
    t = clock({"kick":.37, "snare":.26, "hat":.10+.22*opening}[kind])
    noise = rng.normal(0,1,len(t))
    if kind == "kick":
        return np.sin(2*np.pi*(48*t+2.6*(1-np.exp(-32*t))))*np.exp(-13*t)*(1-np.exp(-650*t))
    if kind == "snare":
        fizz = band(noise,850,5500)
        return (.60*fizz*np.exp(-20*t)+.46*np.sin(2*np.pi*(168*t+.22*(1-np.exp(-28*t))))*np.exp(-26*t))*(1-np.exp(-450*t))
    fizz = band(noise,4300,9400,5)
    return fizz*np.exp(-t*(59-36*opening))*(1-np.exp(-900*t))


# Dmaj9, Bm9, Gmaj9, A13sus. Each eight-bar section changes the arrangement.
voicings = [(38,[54,57,61,64,66]),(35,[50,54,57,61,66]),
            (31,[50,54,57,59,62]),(33,[50,55,59,61,66])]
motifs = [[(0.55,69),(1.55,66),(2.78,64)],[(.8,61),(2.05,62),(3.26,66)],
          [(.52,71),(1.78,69),(2.55,66)],[(1.05,64),(2.53,62)]]
for bar in range(32):
    s, b = divmod(bar,8)
    root, chord = voicings[(b//2)%4]
    base = bar*4
    for pos, length, level in [(0.06,1.7,.118),(2.54 if b%2 else 2.05,.75,.082)]:
        for j,note in enumerate(chord):
            add(keys,base+pos+j*.017+rng.uniform(-.008,.008),tone(note,length,"keys"),
                level*rng.uniform(.82,1.06),(j-2)*.20)
    for pos,note,length in [(0,root,1.05),(1.77,root+7,.37),(2.53,root,.78)]:
        add(mix,base+pos,tone(note,length,"bass"),.31)
    if b%2: add(mix,base+3.54,tone(root+(12 if s!=3 else 7),.24,"bass"),.19)
    for pos in ([0,1.76,2.53] if b%2 else [0,2.06]):
        add(mix,base+pos,percussion("kick"),.58)
    for pos in [1.036,3.045]:
        add(mix,base+pos,percussion("snare"),.33,-.08)
    if b in (3,7): add(mix,base+2.80,percussion("snare"),.09,.15)
    for eighth in range(8):
        if s==3 and eighth in (3,7): continue
        off = .059 if eighth%2 else 0
        add(mix,base+eighth/2+off+rng.uniform(-.011,.011),percussion("hat",int(eighth==7 and b%2==1)),
            (.078 if eighth%2 else .11)*rng.uniform(.75,1.14),.38)
    if b%2 and (s!=0 or b>=3):
        for pos,note in motifs[(b//2+s)%4]:
            add(keys,base+pos,tone(note+(12 if s==2 and b==5 else 0),.53,"lead"),.092,.22)

# Circular stereo delays and room taps carry their tails through the final bar.
mix += keys
for delay, gain in [(BEAT*3//4,.18),(BEAT*3//2,.075),(1747,.065),(2903,.04)]:
    mix += np.roll(keys[:,::-1],delay,axis=0)*gain
for ch in (0,1):
    t = np.arange(FRAMES)/RATE
    surf = band(rng.normal(size=FRAMES),240,2400)
    edge = np.minimum(1,np.minimum(t,(FRAMES-1)/RATE-t)*3)
    mix[:,ch] += surf*(.004+.006*(1+np.sin(2*np.pi*t/12+ch*.16)))*edge
mix = np.tanh(mix*1.4)
mix *= .39/np.max(np.abs(mix))
dest = Path(__file__).resolve().parents[1]/"src"/"Assets"/"first-light.wav"
with wave.open(str(dest),"wb") as out:
    out.setparams((2,2,RATE,FRAMES,"NONE","not compressed"))
    out.writeframes(np.rint(mix*32767).astype("<i2").tobytes())
print(f"{FRAMES/RATE:.0f}s stereo loop, peak {20*np.log10(np.max(abs(mix))):.1f} dBFS, RMS {20*np.log10(np.sqrt(np.mean(mix**2))):.1f} dBFS")
