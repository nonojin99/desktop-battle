#!/usr/bin/env python3
"""
Synthesize original high-energy DBZ-inspired rock/brass battle BGM (160 BPM seamless loop)
and 8 classic DBZ combat SFX WAVs into DragonBallBattle/Assets/.
"""
import array
import math
import os
import random
import wave

OUT_DIR = "/home/antigravity/nonojin99/desktop-battle/DragonBallBattle/Assets"
SR = 22050


def midi_to_hz(m):
    return 440.0 * (2.0 ** ((m - 69) / 12.0))


def write_wav_mono(path, samples, sr=SR):
    pcm = array.array("h")
    for s in samples:
        pcm.append(max(-32767, min(32767, int(math.tanh(s) * 30000))))
    with wave.open(path, "wb") as wf:
        wf.setnchannels(1); wf.setsampwidth(2); wf.setframerate(sr)
        wf.writeframes(pcm.tobytes())


def write_wav_stereo(path, left, right, sr=SR):
    pcm = array.array("h")
    n = min(len(left), len(right))
    for i in range(n):
        pcm.append(max(-32767, min(32767, int(math.tanh(left[i]) * 29500))))
        pcm.append(max(-32767, min(32767, int(math.tanh(right[i]) * 29500))))
    with wave.open(path, "wb") as wf:
        wf.setnchannels(2); wf.setsampwidth(2); wf.setframerate(sr)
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


def add_stereo_reverb(left, right, wet=0.18):
    n = len(left)
    out_l = left[:]; out_r = right[:]
    for delay, gain in ((int(0.029 * SR), 0.40), (int(0.061 * SR), 0.28), (int(0.107 * SR), 0.18)):
        g = wet * gain
        for i in range(n):
            out_l[i] += right[(i - delay) % n] * g
            out_r[i] += left[(i - delay - 97) % n] * g
    return out_l, out_r


def synth_dbz_bgm():
    """160 BPM, 16-bar (24.0s exact) seamless DBZ heroic rock/brass battle BGM in E minor."""
    bpm = 160.0
    beat_sec = 60.0 / bpm
    total_samples = int(round(64 * beat_sec * SR))
    rng = random.Random(777)

    gtr_l = [0.0] * total_samples
    gtr_r = [0.0] * total_samples
    lead_l = [0.0] * total_samples
    lead_r = [0.0] * total_samples
    bass = [0.0] * total_samples
    drums_l = [0.0] * total_samples
    drums_r = [0.0] * total_samples

    # 16-bar heroic anime rock progression in E minor:
    # Em | Em | C | D | Em | G | C | B7 | Em | C | D | G | Am | Em | C | B7
    roots = [40, 40, 36, 38, 40, 43, 36, 35, 40, 36, 38, 43, 45, 40, 36, 35]

    def add_tone(buf, sb, dur, freq, amp, mode="lead"):
        s0 = int(round(sb * beat_sec * SR))
        length = max(1, int(round(dur * beat_sec * SR)))
        att = max(1, int(min(length * 0.2, 0.014 * SR)))
        rel = max(1, int(min(length * 0.3, 0.045 * SR)))
        ph1 = ph2 = 0.0
        two_pi = 2.0 * math.pi
        for i in range(length):
            t = i / SR
            env = (i / att) if i < att else ((length - i) / rel if i > length - rel else 1.0)
            vib = 1.0 + (0.006 * math.sin(two_pi * 6.0 * t) if mode == "lead" else 0.0)
            f = freq * vib
            ph1 += f / SR
            ph2 += (f * (1.498 if mode == "guitar" else 1.004)) / SR  # power chord fifth for guitar!
            if mode == "guitar":
                s1 = (ph1 % 1.0) * 2.0 - 1.0
                s2 = (ph2 % 1.0) * 2.0 - 1.0
                sig = math.tanh((s1 * 0.65 + s2 * 0.55) * 2.6)
            elif mode == "bass":
                s1 = (ph1 % 1.0) * 2.0 - 1.0
                sig = 0.55 * math.sin(two_pi * ph1) + 0.45 * s1
            else:  # blazing anime brass-synth lead
                s1 = (ph1 % 1.0) * 2.0 - 1.0
                s2 = (ph2 % 1.0) * 2.0 - 1.0
                sq = 1.0 if (ph1 % 1.0) < 0.35 else -1.0
                sig = 0.42 * s1 + 0.32 * s2 + 0.28 * sq
            buf[(s0 + i) % total_samples] += sig * env * amp

    # 1. Driving Power-Chord Guitar + Galloping Rock Bass
    for b_idx, r in enumerate(roots):
        bb = b_idx * 4.0
        f_bass = midi_to_hz(r)
        f_gtr = midi_to_hz(r + 12)
        for step in range(8):
            off = step * 0.5
            acc = 1.0 if step in (0, 3, 6) else 0.62
            add_tone(bass, bb + off, 0.42, f_bass * (2.0 if step == 7 else 1.0), 0.30 * acc, "bass")
            if step in (0, 1.5, 2, 3, 4, 6, 7):
                add_tone(gtr_l, bb + off, 0.40, f_gtr, 0.22 * acc, "guitar")
                add_tone(gtr_r, bb + off, 0.40, f_gtr * 1.003, 0.22 * acc, "guitar")

    # 2. Blazing Heroic DBZ Battle Lead Melody
    melody = [
        # Bars 0-3 (Em - Em - C - D)
        (0.0, 0.75, 64), (0.75, 0.75, 67), (1.5, 1.0, 71), (2.5, 0.5, 74), (3.0, 1.0, 76),
        (4.0, 1.5, 74), (5.5, 0.5, 71), (6.0, 1.0, 69), (7.0, 1.0, 67),
        (8.0, 1.0, 67), (9.0, 0.5, 69), (9.5, 1.0, 71), (10.5, 1.5, 72),
        (12.0, 1.0, 74), (13.0, 1.0, 72), (14.0, 2.0, 71),
        # Bars 4-7 (Em - G - C - B7)
        (16.0, 0.75, 71), (16.75, 0.75, 74), (17.5, 1.5, 76), (19.0, 1.0, 79),
        (20.0, 1.5, 78), (21.5, 0.5, 76), (22.0, 2.0, 74),
        (24.0, 1.0, 76), (25.0, 1.0, 74), (26.0, 1.0, 72), (27.0, 1.0, 71),
        (28.0, 2.5, 71), (30.5, 0.75, 69), (31.25, 0.75, 71),
        # Bars 8-11 (Em - C - D - G) — high power-up chorus!
        (32.0, 1.0, 76), (33.0, 0.5, 79), (33.5, 1.5, 83), (35.0, 1.0, 81),
        (36.0, 1.0, 79), (37.0, 1.0, 76), (38.0, 2.0, 79),
        (40.0, 1.0, 78), (41.0, 0.5, 79), (41.5, 1.0, 81), (42.5, 1.5, 78),
        (44.0, 2.0, 79), (46.0, 1.0, 76), (47.0, 1.0, 74),
        # Bars 12-15 (Am - Em - C - B7) — soaring finale into loop!
        (48.0, 1.5, 81), (49.5, 0.5, 79), (50.0, 1.0, 76), (51.0, 1.0, 72),
        (52.0, 1.5, 76), (53.5, 0.5, 74), (54.0, 2.0, 71),
        (56.0, 1.0, 72), (57.0, 1.0, 74), (58.0, 1.0, 76), (59.0, 1.0, 79),
        (60.0, 2.5, 78), (62.5, 0.75, 74), (63.25, 0.75, 76),
    ]
    for sb, dur, m in melody:
        f = midi_to_hz(m)
        add_tone(lead_l, sb, dur, f, 0.24, "lead")
        add_tone(lead_r, sb, dur, f, 0.28, "lead")

    # 3. High-Speed Anime Rock Drums
    def add_kick(sb, amp=0.68):
        s0 = int(round(sb * beat_sec * SR))
        length = int(0.18 * SR)
        ph = 0.0
        for i in range(length):
            t = i / SR
            f = 46 + 115 * math.exp(-t * 36.0)
            ph += f / SR
            v = math.sin(2 * math.pi * ph) * math.exp(-t * 14.0) * amp
            idx = (s0 + i) % total_samples
            drums_l[idx] += v; drums_r[idx] += v

    def add_snare(sb, amp=0.34):
        s0 = int(round(sb * beat_sec * SR))
        length = int(0.13 * SR)
        for i in range(length):
            t = i / SR
            v = (math.sin(2 * math.pi * 210 * t) * math.exp(-t * 42.0) * 0.4 + rng.uniform(-1, 1) * math.exp(-t * 26.0) * 0.85) * amp
            idx = (s0 + i) % total_samples
            drums_l[idx] += v * 0.92; drums_r[idx] += v * 1.04

    def add_hat(sb, amp=0.11, dur=0.045):
        s0 = int(round(sb * beat_sec * SR))
        length = int(dur * SR)
        prev = 0.0
        for i in range(length):
            t = i / SR
            n = rng.uniform(-1, 1)
            hp = n - prev * 0.9
            prev = n
            v = hp * math.exp(-t * (65.0 if dur < 0.1 else 4.5)) * amp
            idx = (s0 + i) % total_samples
            drums_l[idx] += v * 1.05; drums_r[idx] += v * 0.9

    for bar in range(16):
        bb = bar * 4.0
        add_kick(bb + 0.0, 0.72)
        add_kick(bb + 1.5, 0.52)
        add_kick(bb + 2.0, 0.66)
        add_kick(bb + 2.5, 0.45)
        add_snare(bb + 1.0, 0.34)
        add_snare(bb + 3.0, 0.36)
        for h in range(8):
            add_hat(bb + h * 0.5, 0.12 if h % 2 == 0 else 0.08)
        if bar in (0, 4, 8, 12):
            add_hat(bb, 0.22, dur=0.65)
        if bar in (7, 15):
            for k in range(4):
                add_snare(bb + 3.0 + k * 0.25, 0.24 + k * 0.04)

    bass_f = lowpass_1pole(bass, 360.0)
    gtr_lf = lowpass_1pole(highpass_1pole(gtr_l, 160.0), 2400.0)
    gtr_rf = lowpass_1pole(highpass_1pole(gtr_r, 160.0), 2400.0)
    lead_lf = lowpass_1pole(lead_l, 2900.0)
    lead_rf = lowpass_1pole(lead_r, 2900.0)

    mix_l = [bass_f[i] * 0.85 + gtr_lf[i] * 0.62 + lead_lf[i] * 0.74 + drums_l[i] * 0.82 for i in range(total_samples)]
    mix_r = [bass_f[i] * 0.85 + gtr_rf[i] * 0.62 + lead_rf[i] * 0.74 + drums_r[i] * 0.82 for i in range(total_samples)]
    mix_l, mix_r = add_stereo_reverb(mix_l, mix_r, wet=0.17)

    out_path = os.path.join(OUT_DIR, "bgm_default.wav")
    write_wav_stereo(out_path, mix_l, mix_r)
    print(f"Saved {out_path} ({os.path.getsize(out_path) // 1024} KB)")


def synth_dbz_sfx():
    rng = random.Random(303)

    # 1. Instant Transmission Teleport (ZWOOP!)
    n = int(0.18 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        f = 2400 * math.exp(-t * 16.0) + 260
        ph += f / SR
        buf[i] = (math.sin(2 * math.pi * ph) * 0.65 + rng.uniform(-1, 1) * 0.35) * math.exp(-t * 18.0)
    write_wav_mono(os.path.join(OUT_DIR, "sfx_teleport.wav"), highpass_1pole(buf, 220))

    # 2. High-Speed Martial Arts Clash (BAM-CRACK!)
    n = int(0.22 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        f = 62 + 190 * math.exp(-t * 34.0)
        ph += f / SR
        buf[i] = math.sin(2 * math.pi * ph) * math.exp(-t * 14.0) * 0.85 + rng.uniform(-1, 1) * math.exp(-t * 28.0) * 0.65
    write_wav_mono(os.path.join(OUT_DIR, "sfx_clash.wav"), buf)

    # 3. Super Saiyan Ki Aura Flare (FWOOSH!)
    n = int(0.75 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        env = min(1.0, t / 0.08) * math.exp(-max(0.0, t - 0.18) * 3.4)
        f = 110 + 180 * (t / 0.75)
        ph += f / SR
        hum = math.sin(2 * math.pi * ph) * 0.35 + math.sin(2 * math.pi * ph * 2.02) * 0.22
        wind = rng.uniform(-1, 1) * 0.65
        buf[i] = (hum + wind) * env * 0.9
    write_wav_mono(os.path.join(OUT_DIR, "sfx_aura.wav"), lowpass_1pole(highpass_1pole(buf, 90), 2600))

    # 4. SSJ / SSJ2 Lightning Crackle (BZZZT!)
    n = int(0.22 * SR)
    buf = [0.0] * n
    for i in range(n):
        t = i / SR
        crack = (1.0 if ((i // 9) % 2 == 0) else -1.0) * rng.uniform(0.3, 1.0)
        buf[i] = crack * math.exp(-t * 16.0) * 0.72
    write_wav_mono(os.path.join(OUT_DIR, "sfx_lightning.wav"), highpass_1pole(buf, 1200))

    # 5. Kamehameha Energy Charge (rising resonant hum!)
    n = int(0.95 * SR)
    buf = [0.0] * n
    ph1 = ph2 = 0.0
    for i in range(n):
        t = i / SR
        u = t / 0.95
        f = 240 + 620 * (u * u)
        ph1 += f / SR
        ph2 += (f * 1.505) / SR
        env = min(1.0, t / 0.10) * (1.0 - max(0.0, (u - 0.85) / 0.15) * 0.5)
        buf[i] = (math.sin(2 * math.pi * ph1) * 0.45 + math.sin(2 * math.pi * ph2) * 0.32 + rng.uniform(-1, 1) * 0.18) * env * 0.75
    write_wav_mono(os.path.join(OUT_DIR, "sfx_charge.wav"), lowpass_1pole(buf, 3200))

    # 6. Giant Energy Beam Blast (colossal roaring wave!)
    n = int(1.15 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        env = min(1.0, t / 0.04) * math.exp(-max(0.0, t - 0.45) * 2.4)
        f = 88 + 140 * math.exp(-t * 6.0)
        ph += f / SR
        roar = math.sin(2 * math.pi * ph) * 0.55 + ((ph * 2.0 % 1.0) * 2 - 1) * 0.25 + rng.uniform(-1, 1) * 0.75
        buf[i] = roar * env * 0.92
    write_wav_mono(os.path.join(OUT_DIR, "sfx_beam.wav"), lowpass_1pole(buf, 2800))

    # 7. Massive Ki Explosion
    n = int(0.90 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        f = 30 + 95 * math.exp(-t * 14.0)
        ph += f / SR
        boom = math.sin(2 * math.pi * ph) * math.exp(-t * 4.5) * 0.92
        blast = rng.uniform(-1, 1) * math.exp(-t * 3.8) * 0.72
        buf[i] = boom + blast
    write_wav_mono(os.path.join(OUT_DIR, "sfx_explosion.wav"), lowpass_1pole(buf, 2100))

    # 8. Gotenks Kamikaze Ghost Spawn (playful spooky warble!)
    n = int(0.28 * SR)
    buf = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / SR
        f = 580 + 260 * math.sin(2 * math.pi * 16.0 * t) + 320 * (t / 0.28)
        ph += f / SR
        buf[i] = math.sin(2 * math.pi * ph) * min(1.0, t / 0.02) * math.exp(-t * 7.5) * 0.62
    write_wav_mono(os.path.join(OUT_DIR, "sfx_ghost.wav"), buf)

    print("Saved 8 DBZ SFX wav files to", OUT_DIR)


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    synth_dbz_bgm()
    synth_dbz_sfx()


if __name__ == "__main__":
    main()
