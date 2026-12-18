namespace DesktopCompanion.Core.Vfx;

/// <summary>
/// Zero-allocation result emitted for each PCM chunk analyzed by <see cref="BeatDetectorMath"/>.
/// </summary>
public readonly record struct BeatDetectorResult(
    bool IsBeat,
    double NormalizedIntensity,
    double BassEnergy,
    double RollingMean,
    double RollingVariance,
    double TimestampSec);

/// <summary>
/// Pure zero-allocation rolling-energy, bass-weighted beat detector over PCM <see cref="ReadOnlySpan{T}"/>
/// frames (mono or interleaved stereo/multi-channel at 44.1 kHz or 48 kHz).
/// Uses a 1-pole IIR low-pass filter (~200 Hz) to emphasize kick/bass energy, a ~1.0s circular
/// history buffer for rolling mean &amp; variance, a minimum noise floor, a bass spectral dominance guard,
/// and a minimum inter-beat refractory interval (&gt;= 0.22s, ~270 BPM cap).
/// </summary>
public sealed class BeatDetectorMath
{
    public const double DefaultSensitivity = 1.45;
    public const double DefaultMinBeatIntervalSec = 0.22;
    public const double DefaultCutoffHz = 200.0;
    public const double DefaultHistoryWindowSec = 1.0;
    public const double DefaultNoiseFloor = 1e-4;
    public const double DefaultMinBassRatio = 0.03;
    public const int DefaultWarmupChunks = 4;

    private readonly int _sampleRateHz;
    private readonly double _cutoffHz;
    private readonly double _lowPassAlpha;
    private readonly double _minBeatIntervalSec;
    private readonly double _noiseFloor;
    private readonly double _minBassRatio;
    private readonly double[] _energyHistory;

    private double _sensitivity;
    private double _lowPassState;
    private int _historyWriteIndex;
    private int _historyCount;
    private double _elapsedSec;
    private double _lastBeatTimestampSec = double.NegativeInfinity;
    private double _rollingMean;
    private double _rollingVariance;
    private double _lastBassEnergy;

    public BeatDetectorMath(
        int sampleRateHz = 48000,
        double sensitivity = DefaultSensitivity,
        double minBeatIntervalSec = DefaultMinBeatIntervalSec,
        double cutoffHz = DefaultCutoffHz,
        double historyWindowSec = DefaultHistoryWindowSec,
        int expectedChunkFrames = 1024,
        double noiseFloor = DefaultNoiseFloor,
        double minBassRatio = DefaultMinBassRatio)
    {
        if (sampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRateHz), "Sample rate must be positive.");
        }

        _sampleRateHz = sampleRateHz;
        _cutoffHz = Math.Clamp(cutoffHz, 60.0, 500.0);
        _sensitivity = double.IsFinite(sensitivity) ? Math.Clamp(sensitivity, 1.05, 4.0) : DefaultSensitivity;
        _minBeatIntervalSec = double.IsFinite(minBeatIntervalSec) ? Math.Max(0.10, minBeatIntervalSec) : DefaultMinBeatIntervalSec;
        _noiseFloor = double.IsFinite(noiseFloor) ? Math.Max(1e-7, noiseFloor) : DefaultNoiseFloor;
        _minBassRatio = double.IsFinite(minBassRatio) ? Math.Clamp(minBassRatio, 0.0, 0.5) : DefaultMinBassRatio;

        double dt = 1.0 / _sampleRateHz;
        double rc = 1.0 / (2.0 * Math.PI * _cutoffHz);
        _lowPassAlpha = dt / (rc + dt);

        int clampedChunkFrames = Math.Clamp(expectedChunkFrames, 64, 16384);
        double clampedWindowSec = double.IsFinite(historyWindowSec) ? Math.Clamp(historyWindowSec, 0.25, 4.0) : DefaultHistoryWindowSec;
        int capacity = Math.Clamp((int)Math.Round(clampedWindowSec * _sampleRateHz / clampedChunkFrames), 16, 128);
        _energyHistory = new double[capacity];
    }

    public int SampleRateHz => _sampleRateHz;

    public double CutoffHz => _cutoffHz;

    public double Sensitivity
    {
        get => _sensitivity;
        set => _sensitivity = double.IsFinite(value) ? Math.Clamp(value, 1.05, 4.0) : DefaultSensitivity;
    }

    public double MinBeatIntervalSec => _minBeatIntervalSec;

    public double NoiseFloor => _noiseFloor;

    public int HistoryCapacity => _energyHistory.Length;

    public double RollingMean => _rollingMean;

    public double RollingVariance => _rollingVariance;

    public double LastBassEnergy => _lastBassEnergy;

    public double LastBeatTimestampSec => _lastBeatTimestampSec;

    public double ElapsedSec => _elapsedSec;

    /// <summary>
    /// Resets filter state, rolling history buffer, and internal timeline without allocating.
    /// </summary>
    public void Reset()
    {
        Array.Clear(_energyHistory, 0, _energyHistory.Length);
        _lowPassState = 0.0;
        _historyWriteIndex = 0;
        _historyCount = 0;
        _elapsedSec = 0.0;
        _lastBeatTimestampSec = double.NegativeInfinity;
        _rollingMean = 0.0;
        _rollingVariance = 0.0;
        _lastBassEnergy = 0.0;
    }

    /// <summary>
    /// Processes a chunk of mono or interleaved multi-channel PCM float samples and advances the
    /// internal sample clock deterministically. Performs zero heap allocations.
    /// </summary>
    public BeatDetectorResult ProcessFrame(ReadOnlySpan<float> interleavedSamples, int channels = 1)
    {
        if (channels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channels), "Channel count must be positive.");
        }

        int frameCount = interleavedSamples.Length / channels;
        if (frameCount <= 0)
        {
            return new BeatDetectorResult(false, 0.0, 0.0, _rollingMean, _rollingVariance, _elapsedSec);
        }

        double chunkEndTimeSec = _elapsedSec + ((double)frameCount / _sampleRateHz);
        return ProcessFrameCore(interleavedSamples, channels, frameCount, chunkEndTimeSec);
    }

    /// <summary>
    /// Processes a chunk of mono or interleaved multi-channel PCM float samples using an explicit
    /// monotonic timestamp in seconds. Performs zero heap allocations.
    /// </summary>
    public BeatDetectorResult ProcessFrame(ReadOnlySpan<float> interleavedSamples, int channels, double timestampSec)
    {
        if (channels <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(channels), "Channel count must be positive.");
        }

        int frameCount = interleavedSamples.Length / channels;
        if (frameCount <= 0)
        {
            return new BeatDetectorResult(false, 0.0, 0.0, _rollingMean, _rollingVariance, timestampSec);
        }

        double ts = double.IsFinite(timestampSec) ? timestampSec : _elapsedSec;
        return ProcessFrameCore(interleavedSamples, channels, frameCount, ts);
    }

    private BeatDetectorResult ProcessFrameCore(
        ReadOnlySpan<float> samples,
        int channels,
        int frameCount,
        double timestampSec)
    {
        double lp = _lowPassState;
        double alpha = _lowPassAlpha;
        double bassSumSq = 0.0;
        double totalSumSq = 0.0;
        double invChannels = 1.0 / channels;

        if (channels == 1)
        {
            for (int i = 0; i < frameCount; i++)
            {
                float raw = samples[i];
                double x = float.IsFinite(raw) ? raw : 0.0;
                lp += alpha * (x - lp);
                bassSumSq += lp * lp;
                totalSumSq += x * x;
            }
        }
        else if (channels == 2)
        {
            for (int i = 0; i < frameCount; i++)
            {
                int idx = i << 1;
                float l = samples[idx];
                float r = samples[idx + 1];
                double x = 0.5 * ((float.IsFinite(l) ? l : 0.0) + (float.IsFinite(r) ? r : 0.0));
                lp += alpha * (x - lp);
                bassSumSq += lp * lp;
                totalSumSq += x * x;
            }
        }
        else
        {
            for (int i = 0; i < frameCount; i++)
            {
                int baseIdx = i * channels;
                double sum = 0.0;
                for (int c = 0; c < channels; c++)
                {
                    float s = samples[baseIdx + c];
                    if (float.IsFinite(s))
                    {
                        sum += s;
                    }
                }

                double x = sum * invChannels;
                lp += alpha * (x - lp);
                bassSumSq += lp * lp;
                totalSumSq += x * x;
            }
        }

        _lowPassState = lp;
        _elapsedSec = timestampSec;

        double bassEnergy = bassSumSq / frameCount;
        double totalEnergy = totalSumSq / frameCount;
        _lastBassEnergy = bassEnergy;

        // Compute rolling mean and variance over the prior history before inserting the current chunk.
        double mean = 0.0;
        double variance = 0.0;
        int count = _historyCount;

        if (count > 0)
        {
            double sum = 0.0;
            for (int i = 0; i < count; i++)
            {
                sum += _energyHistory[i];
            }

            mean = sum / count;

            double varSum = 0.0;
            for (int i = 0; i < count; i++)
            {
                double diff = _energyHistory[i] - mean;
                varSum += diff * diff;
            }

            variance = varSum / count;
        }

        _rollingMean = mean;
        _rollingVariance = variance;

        bool isBeat = false;
        double normalizedIntensity = 0.0;

        bool hasWarmedUp = count >= DefaultWarmupChunks;
        bool aboveNoiseFloor = bassEnergy >= _noiseFloor;
        bool bassDominantEnough = totalEnergy > 0.0 && bassEnergy >= (totalEnergy * _minBassRatio);
        bool intervalElapsed = (timestampSec - _lastBeatTimestampSec) >= _minBeatIntervalSec;

        if (hasWarmedUp && aboveNoiseFloor && bassDominantEnough && intervalElapsed)
        {
            double stdDev = Math.Sqrt(Math.Max(0.0, variance));
            double meanThreshold = _sensitivity * mean;
            double varianceThreshold = mean + (0.75 * stdDev);
            double effectiveThreshold = Math.Max(Math.Max(meanThreshold, varianceThreshold), _noiseFloor);

            if (bassEnergy > effectiveThreshold)
            {
                isBeat = true;
                _lastBeatTimestampSec = timestampSec;

                double ratio = bassEnergy / Math.Max(effectiveThreshold, 1e-9);
                double excess = Math.Clamp((ratio - 1.0) / 1.5, 0.0, 1.0);
                normalizedIntensity = Math.Clamp(0.35 + (0.65 * excess), 0.01, 1.0);
            }
        }

        // Push current bass energy into the circular history buffer.
        _energyHistory[_historyWriteIndex] = bassEnergy;
        _historyWriteIndex++;
        if (_historyWriteIndex >= _energyHistory.Length)
        {
            _historyWriteIndex = 0;
        }

        if (_historyCount < _energyHistory.Length)
        {
            _historyCount++;
        }

        return new BeatDetectorResult(
            IsBeat: isBeat,
            NormalizedIntensity: normalizedIntensity,
            BassEnergy: bassEnergy,
            RollingMean: mean,
            RollingVariance: variance,
            TimestampSec: timestampSec);
    }
}
