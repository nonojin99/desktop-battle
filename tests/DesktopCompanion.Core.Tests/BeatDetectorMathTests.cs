using DesktopCompanion.Core.Vfx;
using Xunit;

namespace DesktopCompanion.Core.Tests;

public sealed class BeatDetectorMathTests
{
    [Fact]
    public void Silence_ProducesZeroBeats()
    {
        var detector = new BeatDetectorMath(sampleRateHz: 48000);
        float[] silence = new float[1024 * 2]; // stereo chunk

        int beatCount = 0;
        for (int chunk = 0; chunk < 240; chunk++) // ~5.1 seconds
        {
            BeatDetectorResult result = detector.ProcessFrame(silence, channels: 2);
            if (result.IsBeat)
            {
                beatCount++;
            }

            Assert.Equal(0.0, result.NormalizedIntensity, precision: 6);
        }

        Assert.Equal(0, beatCount);
    }

    [Fact]
    public void SteadyWhiteNoiseAndContinuousTone_ProduceZeroBeats()
    {
        // 1. Steady white noise at loud amplitude (deterministic PRNG).
        var noiseDetector = new BeatDetectorMath(sampleRateHz: 48000);
        var rng = new Random(42);
        float[] chunk = new float[1024];
        int noiseBeats = 0;

        for (int c = 0; c < 250; c++) // ~5.3 seconds
        {
            for (int i = 0; i < chunk.Length; i++)
            {
                chunk[i] = (float)((rng.NextDouble() * 2.0) - 1.0) * 0.6f;
            }

            if (noiseDetector.ProcessFrame(chunk, channels: 1).IsBeat)
            {
                noiseBeats++;
            }
        }

        Assert.Equal(0, noiseBeats);

        // 2. Steady continuous 80 Hz bass sine wave (no rhythmic transients).
        var toneDetector = new BeatDetectorMath(sampleRateHz: 48000);
        int toneBeats = 0;
        int sampleIndex = 0;

        for (int c = 0; c < 200; c++)
        {
            for (int i = 0; i < chunk.Length; i++, sampleIndex++)
            {
                chunk[i] = (float)(0.5 * Math.Sin(2.0 * Math.PI * 80.0 * sampleIndex / 48000.0));
            }

            if (toneDetector.ProcessFrame(chunk, channels: 1).IsBeat)
            {
                toneBeats++;
            }
        }

        Assert.Equal(0, toneBeats);

        // 3. Periodic pure 6 kHz hi-hat bursts (non-bass treble should not trigger bass beats).
        var hiHatDetector = new BeatDetectorMath(sampleRateHz: 48000);
        int hiHatBeats = 0;
        sampleIndex = 0;

        for (int c = 0; c < 240; c++)
        {
            for (int i = 0; i < chunk.Length; i++, sampleIndex++)
            {
                double t = (double)sampleIndex / 48000.0;
                double phaseInBeat = t % 0.5;
                double env = phaseInBeat < 0.04 ? 0.8 : 0.0;
                chunk[i] = (float)(env * Math.Sin(2.0 * Math.PI * 6000.0 * t));
            }

            if (hiHatDetector.ProcessFrame(chunk, channels: 1).IsBeat)
            {
                hiHatBeats++;
            }
        }

        Assert.Equal(0, hiHatBeats);
    }

    [Theory]
    [InlineData(48000, 1)]
    [InlineData(44100, 2)]
    public void Periodic120BpmBassPulse_DetectsBeatsAccuratelyWithinIntervalAndIntensityBounds(int sampleRateHz, int channels)
    {
        var detector = new BeatDetectorMath(sampleRateHz: sampleRateHz, sensitivity: 1.45, minBeatIntervalSec: 0.22);
        const int chunkFrames = 1024;
        float[] buffer = new float[chunkFrames * channels];

        // 6.0 seconds of 120 BPM (beat every 0.5s: 0.5, 1.0, 1.5, ..., 5.5 -> 11 expected beats after initial quiet lead-in).
        int totalFrames = sampleRateHz * 6;
        int totalChunks = totalFrames / chunkFrames;

        var beatTimes = new List<double>();
        var intensities = new List<double>();
        int frameCursor = 0;

        for (int c = 0; c < totalChunks; c++)
        {
            for (int f = 0; f < chunkFrames; f++, frameCursor++)
            {
                double t = (double)frameCursor / sampleRateHz;
                // Kick drum pulse at t = 0.5, 1.0, 1.5, ..., 5.5 (skipping t=0.0 so baseline warms up on quiet bed).
                double sample = 0.015 * Math.Sin(2.0 * Math.PI * 100.0 * t); // quiet bass bed
                if (t >= 0.45)
                {
                    double phase = (t - 0.5) % 0.5;
                    if (phase < 0.0) phase += 0.5;
                    if (phase < 0.065)
                    {
                        double decay = Math.Exp(-phase / 0.025);
                        double freq = 95.0 - (35.0 * (phase / 0.065)); // punchy kick pitch sweep
                        sample += 0.85 * decay * Math.Sin(2.0 * Math.PI * freq * phase);
                    }
                }

                float s = (float)sample;
                for (int ch = 0; ch < channels; ch++)
                {
                    buffer[(f * channels) + ch] = s;
                }
            }

            BeatDetectorResult result = detector.ProcessFrame(buffer, channels: channels);
            if (result.IsBeat)
            {
                beatTimes.Add(result.TimestampSec);
                intensities.Add(result.NormalizedIntensity);
            }
        }

        // Expect 10-12 beats detected out of 11 true beats (>= 90% accuracy).
        Assert.InRange(beatTimes.Count, 10, 12);

        // Every beat has intensity strictly in (0, 1].
        Assert.All(intensities, v =>
        {
            Assert.True(v > 0.0 && v <= 1.0, $"Expected NormalizedIntensity in (0, 1], got {v}");
        });

        // Every beat pair respects minBeatIntervalSec (>= 0.22s) and aligns closely with 0.5s period.
        for (int i = 1; i < beatTimes.Count; i++)
        {
            double dt = beatTimes[i] - beatTimes[i - 1];
            Assert.True(dt >= 0.22, $"Beat interval {dt:F3}s violated min interval 0.22s");
            Assert.InRange(dt, 0.40, 0.60);
        }
    }

    [Fact]
    public void Rapid400BpmPulses_StrictlyRespectMinBeatInterval()
    {
        var detector = new BeatDetectorMath(sampleRateHz: 48000, sensitivity: 1.45, minBeatIntervalSec: 0.22);
        const int chunkFrames = 1024;
        float[] buffer = new float[chunkFrames];
        int frameCursor = 0;

        double prevBeat = double.NegativeInfinity;
        int beatCount = 0;

        for (int c = 0; c < 180; c++) // ~3.8 seconds
        {
            for (int f = 0; f < chunkFrames; f++, frameCursor++)
            {
                double t = (double)frameCursor / 48000.0;
                double phase = t % 0.15; // 400 BPM (every 150ms)
                double s = phase < 0.03 ? 0.85 * Math.Sin(2.0 * Math.PI * 85.0 * phase) : 0.0;
                buffer[f] = (float)s;
            }

            BeatDetectorResult result = detector.ProcessFrame(buffer, channels: 1);
            if (result.IsBeat)
            {
                if (!double.IsNegativeInfinity(prevBeat))
                {
                    Assert.True((result.TimestampSec - prevBeat) >= 0.22 - 1e-6);
                }

                prevBeat = result.TimestampSec;
                beatCount++;
            }
        }

        Assert.True(beatCount > 0);
    }

    [Fact]
    public void ProcessFrame_PerformsZeroHeapAllocations()
    {
        var detector = new BeatDetectorMath(sampleRateHz: 48000);
        float[] stereoChunk = new float[1024 * 2];
        for (int i = 0; i < 1024; i++)
        {
            float v = (float)(0.5 * Math.Sin(2.0 * Math.PI * 80.0 * i / 48000.0));
            stereoChunk[i * 2] = v;
            stereoChunk[(i * 2) + 1] = v;
        }

        // Warm up JIT
        detector.ProcessFrame(stereoChunk, channels: 2);
        detector.Reset();

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int c = 0; c < 200; c++)
        {
            detector.ProcessFrame(stereoChunk, channels: 2);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, after - before);
    }
}
