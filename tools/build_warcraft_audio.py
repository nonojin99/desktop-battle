#!/usr/bin/env python3
"""
Synthesize original dark-fantasy epic Warcraft-inspired war-drum/brass/choir BGM
(120 BPM seamless 16-bar loop, ~1.4-2.0 MB) and 9 combat SFX WAVs into WarcraftBattle/Assets/.
"""
import array
import math
import os
import random
import wave

OUT_DIR = "/home/antigravity/nonojin99/desktop-battle/WarcraftBattle/Assets"
SR = 22050


def midi_to_hz(m):
    return 440.0 * (2.0 ** ((m - 69) / 12.0))


def write_wav_mono(path, samples, sr=SR):
    pcm = array.array("h")
    for s in samples:
        pcm.append(max(-32767, min(32767, int(math.tanh(s) * 30000))))
    with wave.open(path, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(pcm.tobytes())


def write_wav_stereo(path, left, right, sr=SR):
    pcm = array.array("h")
    n = min(len(left), len(right))
    for i in range(n):
        pcm.append(max(-32767, min(32767, int(math.tanh(left[i]) * 29200))))
        pcm.append(max(-32767, min(32767, int(math.tanh(right[i]) * 29200))))
    with wave.open(path, "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(pcm.tobytes())


def lowpass_1pole(buf, cutoff_hz, sr=SR):
    rc = 1.0 / (2.0 * math.pi * max(20.0, cutoff_hz))
    dt = 1.0 / sr
    alpha = dt / (rc + dt)
    out = [0.0] * len(buf)
    y = 0.0
    for i, x in enumerate(buf):
        y += alpha * (x - y)
        out[i] = y
    return out


def highpass_1pole(buf, cutoff_hz, sr=SR):
    rc = 1.0 / (2.0 * math.pi * max(20.0, cutoff_hz))
    dt = 1.0 / sr
    alpha = rc / (rc + dt)
    out = [0.0] * len(buf)
    y = px = 0.0
    for i, x in enumerate(buf):
        y = alpha * (y + x - px)
        px = x
        out[i] = y
    return out


def add_stereo_reverb(left, right, wet=0.22):
    n = len(left)
    out_l = left[:]
    out_r = right[:]
    for delay, gain in ((int(0.037 * SR), 0.42), (int(0.079 * SR), 0.30), (int(0.131 * SR), 0.20)):
        g = wet * gain
        for i in range(n):
            out_l[i] += right[(i - delay) % n] * g
            out_r[i] += left[(i - delay - 113) % n] * g
    return out_l, out_r


def synth_warcraft_bgm():
    """128 BPM, 12-bar (22.5s exact -> ~1.98 MB stereo 16-bit 22050Hz) epic D-minor raid BGM."""
    bpm = 128.0
    beat_sec = 60.0 / bpm
    bars = 12
    total_samples = int(round(bars * 4 * beat_sec * SR))
    rng = random.Random(2004)

    brass_l = [0.0] * total_samples
    brass_r = [0.0] * total_samples
    choir_l = [0.0] * total_samples
    choir_r = [0.0] * total_samples
    drums_l = [0.0] * total_samples
    drums_r = [0.0] * total_samples

    # Heroic dark-fantasy progression in D minor:
    # Dm | Bb | C | Dm | Dm | F | Gm | A7 | Bb | Gm | C | A7
    chords = [
        (38, [50, 53, 57, 62]),
        (34, [46, 50, 53, 58]),
        (36, [48, 52, 55, 60]),
        (38, [50, 53, 57, 62]),
        (38, [50, 53, 57, 62]),
        (41, [53, 57, 60, 65]),
        (43, [55, 58, 62, 67]),
        (45, [57, 61, 64, 69]),
        (34, [46, 50, 53, 58]),
        (43, [55, 58, 62, 67]),
        (36, [48, 52, 55, 60]),
        (45, [57, 61, 64, 69]),
    ]

    two_pi = 2.0 * math.pi

    def add_brass_note(buf, sb, dur, freq, amp):
        s0 = int(round(sb * beat_sec * SR))
        length = max(1, int(round(dur * beat_sec * SR)))
        att = max(1, int(min(length * 0.25, 0.045 * SR)))
        rel = max(1, int(min(length * 0.30, 0.08 * SR)))
        ph1 = ph2 = ph3 = 0.0
        for i in range(length):
            env = (i / att) if i < att else ((length - i) / rel if i > length - rel else 1.0)
            ph1 += freq / SR
            ph2 += (freq * 1.005) / SR
            ph3 += (freq * 0.5) / SR
            saw1 = (ph1 % 1.0) * 2.0 - 1.0
            saw2 = (ph2 % 1.0) * 2.0 - 1.0
            sub = math.sin(two_pi * ph3)
            sig = math.tanh((0.40 * saw1 + 0.35 * saw2 + 0.35 * sub) * 1.65)
            buf[(s0 + i) % total_samples] += sig * env * amp

    def add_choir_pad(buf_l, buf_r, sb, dur, notes, amp):
        s0 = int(round(sb * beat_sec * SR))
        length = max(1, int(round(dur * beat_sec * SR)))
        att = max(1, int(0.18 * SR))
        rel = max(1, int(0.24 * SR))
        freqs = [midi_to_hz(m) for m in notes]
        for i in range(length):
            t = i / SR
            env = (i / att) if i < att else ((length - i) / rel if i > length - rel else 1.0)
            sl = sr_v = 0.0
            for idx, f in enumerate(freqs):
                vib = 1.0 + 0.004 * math.sin(two_pi * (4.6 + idx * 0.3) * t)
                v = math.sin(two_pi * f * vib * t) * 0.65 + math.sin(two_pi * f * 2.0 * vib * t) * 0.22 + math.sin(two_pi * f * 3.0 * vib * t) * 0.13
                if idx % 2 == 0:
                    sl += v
                    sr_v += v * 0.72
                else:
                    sr_v += v
                    sl += v * 0.72
            norm = amp / max(1, len(freqs))
            buf_l[(s0 + i) % total_samples] += sl * env * norm
            buf_r[(s0 + i) % total_samples] += sr_v * env * norm

    def add_war_drum(sb, freq_hi=112.0, freq_lo=42.0, amp=0.58, pan=0.0):
        s0 = int(round(sb * beat_sec * SR))
        length = int(0.38 * SR)
        ph = 0.0
        gl = amp * (0.55 - 0.30 * pan)
        gr = amp * (0.55 + 0.30 * pan)
        for i in range(length):
            t = i / SR
            u = i / length
            f = freq_lo + (freq_hi - freq_lo) * math.exp(-t * 16.0)
            ph += f / SR
            body = math.sin(two_pi * ph) * math.exp(-t * 8.2)
            thump = (rng.random() * 2.0 - 1.0) * math.exp(-t * 52.0) * 0.28
            sig = (body + thump) * (1.0 - u * 0.15)
            idx = (s0 + i) % total_samples
            drums_l[idx] += sig * gl
            drums_r[idx] += sig * gr

    def add_cymbal(sb, amp=0.14):
        s0 = int(round(sb * beat_sec * SR))
        length = int(0.75 * SR)
        for i in range(length):
            t = i / SR
            n = (rng.random() * 2.0 - 1.0) * math.exp(-t * 4.5) * amp
            idx = (s0 + i) % total_samples
            drums_l[idx] += n * 0.9
            drums_r[idx] += n * 1.1

    # Chords + heavy marching brass ostinato + war drums
    for b_idx, (root, pad_notes) in enumerate(chords):
        bb = b_idx * 4.0
        f_root = midi_to_hz(root)
        add_choir_pad(choir_l, choir_r, bb, 4.0, pad_notes, 0.42)
        # Heavy rhythmic low brass
        for off, dur, acc in ((0.0, 0.9, 1.0), (1.0, 0.45, 0.65), (1.5, 0.9, 0.85), (2.5, 0.45, 0.65), (3.0, 0.85, 0.92)):
            add_brass_note(brass_l, bb + off, dur, f_root, 0.28 * acc)
            add_brass_note(brass_r, bb + off, dur, f_root * 1.003, 0.28 * acc)
        # Taiko / war drums
        add_war_drum(bb + 0.0, 118, 40, 0.72, -0.15)
        add_war_drum(bb + 1.5, 98, 48, 0.50, 0.30)
        add_war_drum(bb + 2.0, 108, 42, 0.60, 0.15)
        add_war_drum(bb + 3.0, 128, 46, 0.56, -0.35)
        add_war_drum(bb + 3.5, 92, 52, 0.38, 0.40)
        if b_idx % 4 == 0:
            add_cymbal(bb, 0.16)

    # Epic soaring horn theme
    melody = [
        (0.0, 1.5, 62), (1.5, 0.5, 65), (2.0, 2.0, 69),
        (4.0, 1.5, 67), (5.5, 0.5, 65), (6.0, 2.0, 62),
        (8.0, 1.0, 64), (9.0, 1.0, 67), (10.0, 2.0, 69),
        (12.0, 3.0, 62), (15.0, 1.0, 65),
        (16.0, 1.5, 69), (17.5, 0.5, 72), (18.0, 2.0, 74),
        (20.0, 1.5, 72), (21.5, 0.5, 69), (22.0, 2.0, 65),
        (24.0, 1.5, 67), (25.5, 0.5, 70), (26.0, 2.0, 74),
        (28.0, 3.5, 73), (31.5, 0.5, 69),
        (32.0, 1.5, 74), (33.5, 0.5, 77), (34.0, 2.0, 70),
        (36.0, 1.5, 72), (37.5, 0.5, 70), (38.0, 2.0, 67),
        (40.0, 1.5, 72), (41.5, 0.5, 74), (42.0, 2.0, 76),
        (44.0, 3.2, 73), (47.2, 0.8, 69),
    ]
    for sb, dur, m in melody:
        f = midi_to_hz(m)
        add_brass_note(brass_l, sb, dur, f, 0.25)
        add_brass_note(brass_r, sb, dur, f * 1.004, 0.25)

    brass_l = lowpass_1pole(brass_l, 2600.0)
    brass_r = lowpass_1pole(brass_r, 2600.0)
    choir_l = lowpass_1pole(choir_l, 1450.0)
    choir_r = lowpass_1pole(choir_r, 1450.0)

    mix_l = [brass_l[i] * 0.72 + choir_l[i] * 0.55 + drums_l[i] * 0.85 for i in range(total_samples)]
    mix_r = [brass_r[i] * 0.72 + choir_r[i] * 0.55 + drums_r[i] * 0.85 for i in range(total_samples)]
    mix_l, mix_r = add_stereo_reverb(mix_l, mix_r, wet=0.22)
    path = os.path.join(OUT_DIR, "bgm_default.wav")
    write_wav_stereo(path, mix_l, mix_r)
    print(f"Saved bgm_default.wav ({os.path.getsize(path) / (1024 * 1024):.2f} MB)")


def synth_dragon_roar():
    dur = 1.05
    n = int(dur * SR)
    rng = random.Random(101)
    raw = []
    ph = 0.0
    for i in range(n):
        t = i / SR
        u = i / n
        env = min(1.0, t / 0.06) * math.exp(-max(0.0, u - 0.18) * 3.1)
        f = 135.0 - 52.0 * u + 12.0 * math.sin(2.0 * math.pi * 17.0 * t)
        ph += f / SR
        growl = math.tanh(((ph % 1.0) * 2.0 - 1.0) * 2.4 + math.sin(2.0 * math.pi * ph * 0.5) * 0.9)
        rasp = (rng.random() * 2.0 - 1.0) * 0.85
        raw.append((growl * 0.65 + rasp * 0.45) * env * 1.15)
    out = lowpass_1pole(raw, 1250.0)
    write_wav_mono(os.path.join(OUT_DIR, "sfx_dragon_roar.wav"), out)


def synth_fire_breath():
    dur = 1.25
    n = int(dur * SR)
    rng = random.Random(202)
    raw = []
    for i in range(n):
        t = i / SR
        u = i / n
        env = min(1.0, t / 0.09) * (1.0 if u < 0.7 else max(0.0, 1.0 - (u - 0.7) / 0.3))
        whoosh = 0.75 + 0.25 * math.sin(2.0 * math.pi * 7.5 * t)
        n1 = rng.random() * 2.0 - 1.0
        rumble = math.sin(2.0 * math.pi * (58.0 + 14.0 * math.sin(2.0 * math.pi * 4.2 * t)) * t) * 0.36
        raw.append((n1 * 0.85 * whoosh + rumble) * env)
    out = lowpass_1pole(raw, 1950.0)
    write_wav_mono(os.path.join(OUT_DIR, "sfx_fire_breath.wav"), out)


def synth_cataclysm():
    dur = 1.35
    n = int(dur * SR)
    rng = random.Random(303)
    raw = []
    ph = 0.0
    for i in range(n):
        t = i / SR
        u = i / n
        env = min(1.0, t / 0.025) * math.exp(-u * 2.4)
        f = 92.0 * math.exp(-t * 3.8) + 32.0
        ph += f / SR
        sub = math.sin(2.0 * math.pi * ph) * 1.15
        crumble = (rng.random() * 2.0 - 1.0) * (0.9 + 0.3 * math.sin(2.0 * math.pi * 24.0 * t))
        raw.append((sub + crumble * 0.80) * env)
    out = lowpass_1pole(raw, 980.0)
    write_wav_mono(os.path.join(OUT_DIR, "sfx_cataclysm.wav"), out)


def synth_wing_flap():
    dur = 0.36
    n = int(dur * SR)
    rng = random.Random(404)
    raw = []
    for i in range(n):
        u = i / n
        env = math.sin(u * math.pi) ** 1.4
        n1 = rng.random() * 2.0 - 1.0
        low = math.sin(2.0 * math.pi * (62.0 - 22.0 * u) * (i / SR)) * 0.45
        raw.append((n1 * 0.65 + low) * env)
    out = lowpass_1pole(raw, 680.0)
    write_wav_mono(os.path.join(OUT_DIR, "sfx_wing_flap.wav"), out)


def synth_fel_slash():
    dur = 0.30
    n = int(dur * SR)
    rng = random.Random(505)
    raw = []
    ph = 0.0
    for i in range(n):
        t = i / SR
        u = i / n
        env = min(1.0, t / 0.015) * math.exp(-u * 5.2)
        f = 1350.0 - 980.0 * (u ** 0.7)
        ph += f / SR
        blade = ((ph % 1.0) * 2.0 - 1.0) * 0.50 + math.sin(2.0 * math.pi * ph * 1.5) * 0.35
        hiss = (rng.random() * 2.0 - 1.0) * 0.60
        raw.append((blade + hiss) * env * 1.05)
    out = highpass_1pole(raw, 420.0)
    write_wav_mono(os.path.join(OUT_DIR, "sfx_fel_slash.wav"), out)


def synth_fel_beam():
    dur = 1.0
    n = int(dur * SR)
    rng = random.Random(606)
    raw = []
    ph1 = ph2 = 0.0
    for i in range(n):
        t = i / SR
        u = i / n
        env = min(1.0, t / 0.06) * (1.0 if u < 0.72 else max(0.0, 1.0 - (u - 0.72) / 0.28))
        f = 240.0 + 35.0 * math.sin(2.0 * math.pi * 11.0 * t)
        ph1 += f / SR
        ph2 += (f * 2.01) / SR
        buzz = math.tanh(((ph1 % 1.0) * 2.0 - 1.0) * 1.8 + math.sin(2.0 * math.pi * ph2) * 0.65)
        crackle = (rng.random() * 2.0 - 1.0) * 0.34
        raw.append((buzz * 0.68 + crackle) * env)
    out = lowpass_1pole(raw, 2800.0)
    write_wav_mono(os.path.join(OUT_DIR, "sfx_fel_beam.wav"), out)


def synth_dark_arrow():
    dur = 0.28
    n = int(dur * SR)
    rng = random.Random(707)
    raw = []
    ph = 0.0
    for i in range(n):
        u = i / n
        env = math.sin(min(1.0, u * 1.2) * math.pi) * math.exp(-u * 3.0)
        f = 1650.0 - 1200.0 * u
        ph += f / SR
        whistle = math.sin(2.0 * math.pi * ph) * 0.62
        air = (rng.random() * 2.0 - 1.0) * 0.38
        raw.append((whistle + air) * env)
    out = highpass_1pole(raw, 520.0)
    write_wav_mono(os.path.join(OUT_DIR, "sfx_dark_arrow.wav"), out)


def synth_banshee_wail():
    dur = 0.92
    n = int(dur * SR)
    rng = random.Random(808)
    raw = []
    ph = 0.0
    for i in range(n):
        t = i / SR
        u = i / n
        env = min(1.0, t / 0.08) * math.exp(-max(0.0, u - 0.15) * 2.6)
        f = (820.0 - 290.0 * u) * (1.0 + 0.045 * math.sin(2.0 * math.pi * 7.8 * t))
        ph += f / SR
        wail = math.sin(2.0 * math.pi * ph) * 0.68 + math.sin(2.0 * math.pi * ph * 1.50) * 0.25 + math.sin(2.0 * math.pi * ph * 2.02) * 0.18
        whisper = (rng.random() * 2.0 - 1.0) * 0.28
        raw.append((wail + whisper) * env)
    out = highpass_1pole(lowpass_1pole(raw, 2800.0), 300.0)
    write_wav_mono(os.path.join(OUT_DIR, "sfx_banshee_wail.wav"), out)


def synth_impact():
    dur = 0.42
    n = int(dur * SR)
    rng = random.Random(909)
    raw = []
    ph = 0.0
    for i in range(n):
        t = i / SR
        u = i / n
        env = min(1.0, t / 0.008) * math.exp(-u * 6.5)
        f = 148.0 * math.exp(-t * 14.0) + 38.0
        ph += f / SR
        hit = math.sin(2.0 * math.pi * ph) * 0.95
        crunch = (rng.random() * 2.0 - 1.0) * math.exp(-t * 22.0) * 0.72
        raw.append((hit + crunch) * env)
    out = lowpass_1pole(raw, 1600.0)
    write_wav_mono(os.path.join(OUT_DIR, "sfx_impact.wav"), out)


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    synth_warcraft_bgm()
    synth_dragon_roar()
    synth_fire_breath()
    synth_cataclysm()
    synth_wing_flap()
    synth_fel_slash()
    synth_fel_beam()
    synth_dark_arrow()
    synth_banshee_wail()
    synth_impact()
    print("All Warcraft audio assets generated successfully!")


if __name__ == "__main__":
    main()
