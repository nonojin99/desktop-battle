#!/usr/bin/env python3
"""
Generate original cinematic Attack-on-Titan-inspired orchestral battle BGM
(seamless loop) and crisp ODM / Titan SFX WAVs into TitanDesktopBattle/Assets/.
Zero external dependencies (uses Python stdlib only).
"""
import array
import math
import os
import random
import wave

OUT_DIR = "/home/antigravity/nonojin99/desktop-battle/TitanDesktopBattle/Assets"
SR = 22050


def midi_to_hz(m):
    return 440.0 * (2.0 ** ((m - 69) / 12.0))


def write_wav_mono(path, samples, sr=SR):
    pcm = array.array("h")
    for s in samples:
        v = math.tanh(s)
        iv = max(-32767, min(32767, int(v * 30000)))
        pcm.append(iv)
    with wave.open(path, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(pcm.tobytes())


def write_wav_stereo(path, left, right, sr=SR):
    pcm = array.array("h")
    n = min(len(left), len(right))
    for i in range(n):
        vl = math.tanh(left[i])
        vr = math.tanh(right[i])
        pcm.append(max(-32767, min(32767, int(vl * 29500))))
        pcm.append(max(-32767, min(32767, int(vr * 29500))))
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
    y = 0.0
    px = 0.0
    for i, x in enumerate(buf):
        y = alpha * (y + x - px)
        px = x
        out[i] = y
    return out


def add_stereo_reverb(left, right, wet=0.22):
    """Lightweight seamless circular multi-tap stereo reverb so loops stay 100% click-free."""
    n = len(left)
    out_l = left[:]
    out_r = right[:]
    taps_l = [(int(0.031 * SR), 0.42), (int(0.067 * SR), 0.30), (int(0.113 * SR), 0.20), (int(0.179 * SR), 0.13)]
    taps_r = [(int(0.037 * SR), 0.42), (int(0.073 * SR), 0.30), (int(0.127 * SR), 0.20), (int(0.193 * SR), 0.13)]
    for delay, gain in taps_l:
        g = wet * gain
        for i in range(n):
            out_l[i] += right[(i - delay) % n] * g
    for delay, gain in taps_r:
        g = wet * gain
        for i in range(n):
            out_r[i] += left[(i - delay) % n] * g
    return out_l, out_r


def synth_bgm():
    """
    148 BPM, 16-bar seamless cinematic dark-heroic orchestral battle loop in D minor.
    Progression (16 bars = 2 x 8-bar sections):
      Section A (bars 0..7):  Dm | Dm | Bb | C  | Dm | Gm | Bb | A7
      Section B (bars 8..15): Dm | Bb | F  | C  | Gm | Dm | Bb | A7 (climactic horn soar!)
    """
    bpm = 148.0
    beat_sec = 60.0 / bpm
    beats_total = 16 * 4  # 64 beats (~25.95s)
    total_samples = int(round(beats_total * beat_sec * SR))

    rng = random.Random(42)
    brass_l = [0.0] * total_samples
    brass_r = [0.0] * total_samples
    strings_l = [0.0] * total_samples
    strings_r = [0.0] * total_samples
    bass_buf = [0.0] * total_samples
    drums_l = [0.0] * total_samples
    drums_r = [0.0] * total_samples

    # Chords per bar: (root_bass_midi, chord_triad_midis)
    bars = [
        (38, [50, 53, 57]),  # 0: Dm
        (38, [50, 53, 57]),  # 1: Dm
        (34, [46, 50, 53]),  # 2: Bb
        (36, [48, 52, 55]),  # 3: C
        (38, [50, 53, 57]),  # 4: Dm
        (43, [46, 50, 55]),  # 5: Gm
        (34, [46, 50, 53]),  # 6: Bb
        (33, [45, 49, 52]),  # 7: A
        (38, [50, 53, 57]),  # 8: Dm (Section B climax)
        (34, [46, 50, 53]),  # 9: Bb
        (41, [48, 53, 57]),  # 10: F
        (36, [48, 52, 55]),  # 11: C
        (43, [46, 50, 55]),  # 12: Gm
        (38, [50, 53, 57]),  # 13: Dm
        (34, [46, 50, 53]),  # 14: Bb
        (33, [45, 49, 55]),  # 15: A7
    ]

    def add_note_wrap(buf, start_beat, dur_beats, freq, amp, timbre="brass", vibrato=0.0):
        s0 = int(round(start_beat * beat_sec * SR))
        length = max(1, int(round(dur_beats * beat_sec * SR)))
        att = max(1, int(min(length * 0.25, (0.045 if timbre == "brass" else 0.015) * SR)))
        rel = max(1, int(min(length * 0.35, (0.09 if timbre == "brass" else 0.04) * SR)))
        two_pi = 2.0 * math.pi
        ph1 = ph2 = ph3 = 0.0
        for i in range(length):
            t = i / SR
            if i < att:
                env = i / att
            elif i > length - rel:
                env = (length - i) / rel
            else:
                env = 1.0
            vib = 1.0 + vibrato * math.sin(two_pi * 5.4 * t) if vibrato else 1.0
            f = freq * vib
            ph1 += f / SR
            ph2 += (f * 1.004) / SR
            ph3 += (f * 0.996) / SR
            if timbre == "brass":
                # Rich warm orchestral horn/brass (band-limited-ish harmonic blend)
                w1 = (ph1 % 1.0) * 2.0 - 1.0
                w2 = (ph2 % 1.0) * 2.0 - 1.0
                w3 = math.sin(two_pi * ph3)
                sig = 0.42 * w1 + 0.35 * w2 + 0.38 * w3
            elif timbre == "string":
                w1 = (ph1 % 1.0) * 2.0 - 1.0
                w2 = (ph2 % 1.0) * 2.0 - 1.0
                sig = 0.55 * w1 + 0.45 * w2
            else:  # bass
                w1 = (ph1 % 1.0) * 2.0 - 1.0
                w2 = math.sin(two_pi * ph1)
                sig = 0.52 * w1 + 0.60 * w2
            buf[(s0 + i) % total_samples] += sig * env * amp

    # 1. Driving Low Brass / Cello Ostinato Bass (8th-note gallop)
    for b_idx, (root, triad) in enumerate(bars):
        base_beat = b_idx * 4.0
        f_root = midi_to_hz(root)
        f_oct = midi_to_hz(root + 12)
        pattern = [0.0, 0.5, 1.0, 1.5, 2.0, 2.5, 3.0, 3.5]
        accents = [1.0, 0.55, 0.85, 0.6, 0.95, 0.55, 0.88, 0.72]
        for off, acc in zip(pattern, accents):
            use_oct = (off in (1.5, 3.5))
            add_note_wrap(bass_buf, base_beat + off, 0.42, f_oct if use_oct else f_root, 0.28 * acc, "bass")

    # 2. Urgent Spiccato String 16th-note Ostinato (left & right stereo weave)
    for b_idx, (root, triad) in enumerate(bars):
        base_beat = b_idx * 4.0
        arp = [triad[0] + 12, triad[1] + 12, triad[2] + 12, triad[1] + 12]
        for step in range(16):
            m = arp[step % 4]
            if b_idx >= 8 and step % 4 == 2:
                m += 12 if step % 8 == 6 else 0
            amp = 0.13 if step % 4 == 0 else (0.09 if step % 2 == 0 else 0.065)
            target_l = strings_l if step % 2 == 0 else strings_r
            target_r = strings_r if step % 2 == 0 else strings_l
            add_note_wrap(target_l, base_beat + step * 0.25, 0.20, midi_to_hz(m), amp, "string")
            add_note_wrap(target_r, base_beat + step * 0.25, 0.20, midi_to_hz(m), amp * 0.45, "string")

    # 3. Heroic Epic Brass / Horn Melody (bars 0..15)
    # Format: (start_beat, dur_beats, midi_note, amp)
    melody = [
        # Bars 0-3 (Dm - Dm - Bb - C): resolute rising call
        (0.0, 1.5, 62, 0.28), (1.5, 0.5, 65, 0.26), (2.0, 1.5, 69, 0.30), (3.5, 0.5, 67, 0.26),
        (4.0, 2.0, 65, 0.28), (6.0, 1.0, 64, 0.25), (7.0, 1.0, 62, 0.26),
        (8.0, 1.5, 65, 0.29), (9.5, 0.5, 67, 0.27), (10.0, 2.0, 70, 0.31),
        (12.0, 1.5, 69, 0.30), (13.5, 0.5, 67, 0.27), (14.0, 2.0, 67, 0.28),
        # Bars 4-7 (Dm - Gm - Bb - A): heroic surge into turnaround
        (16.0, 1.5, 69, 0.31), (17.5, 0.5, 70, 0.28), (18.0, 2.0, 74, 0.33),
        (20.0, 1.5, 72, 0.30), (21.5, 0.5, 70, 0.28), (22.0, 2.0, 67, 0.29),
        (24.0, 1.5, 70, 0.31), (25.5, 0.5, 69, 0.28), (26.0, 2.0, 65, 0.29),
        (28.0, 3.0, 64, 0.30), (31.0, 1.0, 69, 0.30),
        # Bars 8-11 (Dm - Bb - F - C): Climax high octave horn soar!
        (32.0, 1.5, 74, 0.34), (33.5, 0.5, 76, 0.32), (34.0, 1.5, 77, 0.36), (35.5, 0.5, 76, 0.32),
        (36.0, 2.0, 74, 0.34), (38.0, 1.0, 70, 0.30), (39.0, 1.0, 74, 0.32),
        (40.0, 1.5, 77, 0.35), (41.5, 0.5, 76, 0.32), (42.0, 2.0, 72, 0.33),
        (44.0, 1.5, 74, 0.33), (45.5, 0.5, 72, 0.30), (46.0, 2.0, 72, 0.31),
        # Bars 12-15 (Gm - Dm - Bb - A7): dramatic heroic cadence back to bar 0
        (48.0, 1.5, 70, 0.33), (49.5, 0.5, 72, 0.31), (50.0, 2.0, 74, 0.35),
        (52.0, 1.5, 72, 0.32), (53.5, 0.5, 69, 0.30), (54.0, 2.0, 69, 0.31),
        (56.0, 1.5, 70, 0.33), (57.5, 0.5, 69, 0.30), (58.0, 2.0, 65, 0.31),
        (60.0, 2.5, 64, 0.33), (62.5, 0.5, 67, 0.30), (63.0, 1.0, 69, 0.34),
    ]
    for sb, dur, m, amp in melody:
        f = midi_to_hz(m)
        # Main horn slightly right, warm octave-below trombone harmony slightly left
        add_note_wrap(brass_l, sb, dur, f, amp * 0.72, "brass", vibrato=0.005)
        add_note_wrap(brass_r, sb, dur, f, amp * 0.92, "brass", vibrato=0.005)
        add_note_wrap(brass_l, sb, dur, f * 0.5, amp * 0.48, "brass", vibrato=0.003)
        add_note_wrap(brass_r, sb, dur, f * 0.5, amp * 0.34, "brass", vibrato=0.003)

    # 4. Epic Taiko War Drums, Driving Snare, & Cymbal Crashes
    def add_taiko(start_beat, amp=0.65, pitch_start=118.0, pitch_end=42.0):
        s0 = int(round(start_beat * beat_sec * SR))
        length = int(0.32 * SR)
        ph = 0.0
        for i in range(length):
            t = i / SR
            f = pitch_end + (pitch_start - pitch_end) * math.exp(-t * 24.0)
            ph += f / SR
            body = math.sin(2.0 * math.pi * ph) * math.exp(-t * 8.5)
            punch = (rng.uniform(-1, 1)) * math.exp(-t * 55.0) * 0.45
            v = (body + punch) * amp
            idx = (s0 + i) % total_samples
            drums_l[idx] += v
            drums_r[idx] += v

    def add_snare(start_beat, amp=0.28):
        s0 = int(round(start_beat * beat_sec * SR))
        length = int(0.14 * SR)
        for i in range(length):
            t = i / SR
            env = math.exp(-t * 28.0)
            tone = math.sin(2.0 * math.pi * 195.0 * t) * math.exp(-t * 45.0) * 0.35
            noise = rng.uniform(-1, 1) * env * 0.85
            idx = (s0 + i) % total_samples
            drums_l[idx] += (tone + noise) * amp * 0.9
            drums_r[idx] += (tone + noise) * amp * 1.05

    def add_crash(start_beat, amp=0.18):
        s0 = int(round(start_beat * beat_sec * SR))
        length = int(0.85 * SR)
        prev = 0.0
        for i in range(length):
            t = i / SR
            n = rng.uniform(-1, 1)
            hp = n - prev * 0.85
            prev = n
            env = math.exp(-t * 3.8)
            idx = (s0 + i) % total_samples
            drums_l[idx] += hp * env * amp * 1.05
            drums_r[idx] += hp * env * amp * 0.9

    for bar in range(16):
        bb = bar * 4.0
        # Heavy taiko beat pattern
        add_taiko(bb + 0.0, 0.72)
        add_taiko(bb + 1.5, 0.46, 130.0, 52.0)
        add_taiko(bb + 2.0, 0.62)
        add_taiko(bb + 3.0, 0.55, 125.0, 48.0)
        if bar % 2 == 1:
            add_taiko(bb + 3.5, 0.50, 145.0, 58.0)
        # Military war snare
        add_snare(bb + 1.0, 0.25)
        add_snare(bb + 3.0, 0.28)
        if bar >= 8:
            add_snare(bb + 2.5, 0.16)
            add_snare(bb + 3.75, 0.20)
        if bar in (0, 4, 8, 12):
            add_crash(bb, 0.19 if bar in (0, 8) else 0.13)
        if bar == 15:
            # Fill roll leading seamlessly back into bar 0
            for k in range(6):
                add_snare(bb + 2.5 + k * 0.25, 0.15 + k * 0.03)

    # Filter each section cleanly so nothing sounds harsh or buzzy
    bass_f = lowpass_1pole(bass_buf, 340.0)
    brass_lf = lowpass_1pole(brass_l, 1550.0)
    brass_rf = lowpass_1pole(brass_r, 1550.0)
    str_lf = lowpass_1pole(highpass_1pole(strings_l, 220.0), 2800.0)
    str_rf = lowpass_1pole(highpass_1pole(strings_r, 220.0), 2800.0)

    # Mix to stereo
    mix_l = [0.0] * total_samples
    mix_r = [0.0] * total_samples
    for i in range(total_samples):
        mix_l[i] = bass_f[i] * 0.92 + brass_lf[i] * 0.78 + str_lf[i] * 0.58 + drums_l[i] * 0.85
        mix_r[i] = bass_f[i] * 0.92 + brass_rf[i] * 0.78 + str_rf[i] * 0.58 + drums_r[i] * 0.85

    mix_l, mix_r = add_stereo_reverb(mix_l, mix_r, wet=0.22)

    out_path = os.path.join(OUT_DIR, "bgm_default.wav")
    write_wav_stereo(out_path, mix_l, mix_r)
    print(f"Saved {out_path} ({os.path.getsize(out_path) // 1024} KB, {total_samples / SR:.2f}s seamless loop)")


def synth_sfx():
    rng = random.Random(101)

    # 1. ODM Wire launch & grapple latch (metallic clink + fast high zip)
    n = int(0.24 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        # Mechanical latch ping
        clink = (math.sin(2 * math.pi * 2450 * t) + 0.6 * math.sin(2 * math.pi * 3880 * t)) * math.exp(-t * 36.0) * 0.45
        # High-speed steel cable zip sweep
        f = 750 + 2600 * (t / 0.24)
        ph += f / SR
        zip_s = math.sin(2 * math.pi * ph) * math.exp(-t * 11.0) * 0.35
        air = rng.uniform(-1, 1) * math.exp(-t * 18.0) * 0.22
        buf[i] = clink + zip_s + air
    write_wav_mono(os.path.join(OUT_DIR, "sfx_wire.wav"), highpass_1pole(buf, 350))

    # 2. ODM Pressurized Gas Burst (PSSHHT!)
    n = int(0.32 * SR)
    raw = [rng.uniform(-1, 1) * (min(1.0, i / (0.015 * SR)) * math.exp(-(i / SR) * 9.5)) * 0.85 for i in range(n)]
    gas = lowpass_1pole(highpass_1pole(raw, 1100), 5800)
    write_wav_mono(os.path.join(OUT_DIR, "sfx_gas.wav"), gas)

    # 3. Twin-Blade Anime Sword Slash (SHING-WHOOSH!)
    n = int(0.26 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        env = min(1.0, t / 0.012) * math.exp(-t * 14.0)
        f = 2800 * math.exp(-t * 9.0) + 520
        ph += f / SR
        blade = (math.sin(2 * math.pi * ph) * 0.45 + math.sin(2 * math.pi * 4150 * t) * math.exp(-t * 28.0) * 0.38)
        whoosh = rng.uniform(-1, 1) * env * 0.7
        buf[i] = blade * env + whoosh
    write_wav_mono(os.path.join(OUT_DIR, "sfx_slash.wav"), highpass_1pole(buf, 420))

    # 4. Nape Strike Impact (heavy punch + bright metallic flash + steam hiss)
    n = int(0.30 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        f = 48 + 160 * math.exp(-t * 32.0)
        ph += f / SR
        thump = math.sin(2 * math.pi * ph) * math.exp(-t * 12.0) * 0.85
        crack = rng.uniform(-1, 1) * math.exp(-t * 26.0) * 0.65
        ring = math.sin(2 * math.pi * 3100 * t) * math.exp(-t * 32.0) * 0.25
        buf[i] = thump + crack + ring
    write_wav_mono(os.path.join(OUT_DIR, "sfx_impact.wav"), buf)

    # 5. Titan Heavy Footstep Stomp
    n = int(0.32 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        f = 34 + 66 * math.exp(-t * 22.0)
        ph += f / SR
        sub = math.sin(2 * math.pi * ph) * math.exp(-t * 9.0) * 0.85
        grit = rng.uniform(-1, 1) * math.exp(-t * 18.0) * 0.35
        buf[i] = sub + grit
    write_wav_mono(os.path.join(OUT_DIR, "sfx_stomp.wav"), lowpass_1pole(buf, 240))

    # 6. Titan Roar (guttural descending monstrous growl)
    n = int(0.85 * SR)
    buf = [0.0] * n
    ph1 = ph2 = 0.0
    for i in range(n):
        t = i / SR
        env = min(1.0, t / 0.08) * math.exp(-max(0.0, t - 0.25) * 3.8)
        f = 135 - 52 * (t / 0.85) + 12 * math.sin(2 * math.pi * 19 * t)
        ph1 += f / SR
        ph2 += (f * 1.49) / SR
        saw1 = (ph1 % 1.0) * 2.0 - 1.0
        saw2 = (ph2 % 1.0) * 2.0 - 1.0
        noise = rng.uniform(-1, 1) * 0.45
        buf[i] = (saw1 * 0.55 + saw2 * 0.35 + noise) * env * 0.72
    write_wav_mono(os.path.join(OUT_DIR, "sfx_roar.wav"), lowpass_1pole(highpass_1pole(buf, 65), 950))

    # 7. Titan Collapse + Steam Evaporation Hiss
    n = int(1.05 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        f = 28 + 85 * math.exp(-t * 16.0)
        ph += f / SR
        boom = math.sin(2 * math.pi * ph) * math.exp(-t * 5.2) * 0.85
        steam_env = min(1.0, max(0.0, (t - 0.12) / 0.18)) * math.exp(-max(0.0, t - 0.30) * 2.6)
        steam = rng.uniform(-1, 1) * steam_env * 0.42
        buf[i] = boom + steam
    write_wav_mono(os.path.join(OUT_DIR, "sfx_collapse.wav"), lowpass_1pole(buf, 3400))

    # 8. Titan Transformation Golden Lightning Strike (sky crack + massive thunder boom!)
    n = int(1.25 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        # Sharp electric sky crackle at impact
        crack = (1.0 if ((i // 7) % 2 == 0) else -1.0) * rng.uniform(0.4, 1.0) * math.exp(-t * 14.0) * 0.65
        # Colossal descending thunder rumble
        f = 30 + 140 * math.exp(-t * 11.0)
        ph += f / SR
        boom = math.sin(2 * math.pi * ph) * math.exp(-t * 3.2) * 0.92
        roar = rng.uniform(-1, 1) * math.exp(-t * 2.8) * 0.62
        buf[i] = crack + boom + roar
    write_wav_mono(os.path.join(OUT_DIR, "sfx_transform.wav"), lowpass_1pole(buf, 3600))

    # 9. Thunder Spear (뇌창) Rocket Launch Whoosh + Metallic Latch
    n = int(0.48 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        f = 420 + 1850 * (t / 0.48)
        ph += f / SR
        whistle = math.sin(2 * math.pi * ph) * math.exp(-t * 6.5) * 0.32
        rocket = rng.uniform(-1, 1) * min(1.0, t / 0.03) * math.exp(-t * 5.0) * 0.78
        buf[i] = whistle + rocket
    write_wav_mono(os.path.join(OUT_DIR, "sfx_spear.wav"), lowpass_1pole(highpass_1pole(buf, 300), 4600))

    # 10. Thunder Spear Fiery Explosion
    n = int(0.92 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        f = 28 + 105 * math.exp(-t * 15.0)
        ph += f / SR
        boom = math.sin(2 * math.pi * ph) * math.exp(-t * 4.2) * 0.95
        fire = rng.uniform(-1, 1) * math.exp(-t * 3.6) * 0.76
        buf[i] = boom + fire
    write_wav_mono(os.path.join(OUT_DIR, "sfx_explosion.wav"), lowpass_1pole(buf, 2200))

    # 11. Signal Flare (신호탄) Pop + Rising Whistle
    n = int(0.46 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        pop = rng.uniform(-1, 1) * math.exp(-t * 42.0) * 0.85
        f = 680 + 1150 * (t / 0.46)
        ph += f / SR
        whistle = math.sin(2 * math.pi * ph) * min(1.0, max(0.0, (t - 0.02) / 0.04)) * math.exp(-t * 5.2) * 0.42
        buf[i] = pop + whistle
    write_wav_mono(os.path.join(OUT_DIR, "sfx_flare.wav"), highpass_1pole(buf, 280))

    print("Saved 11 AoT SFX wav files to", OUT_DIR)


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    synth_bgm()
    synth_sfx()


if __name__ == "__main__":
    main()
