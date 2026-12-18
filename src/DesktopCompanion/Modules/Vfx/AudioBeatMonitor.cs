using System.Runtime.InteropServices;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Core.Vfx;
using DesktopCompanion.Shell;
using DesktopCompanion.Win32;

namespace DesktopCompanion.Modules.Vfx;

/// <summary>
/// Opt-in zero-NuGet WASAPI shared loopback audio beat detector.
/// Runs on a dedicated MTA background thread ONLY when explicitly enabled AND active,
/// completely releases all COM interfaces in <c>finally</c> on stop/Dormant/Dispose,
/// supports 32-bit IEEE float and 16-bit PCM with zero per-packet heap allocations,
/// and degrades silently with backoff if no audio device is present or the endpoint invalidates.
/// </summary>
internal sealed class AudioBeatMonitor : IDisposable
{
    private const long ReftimesPerSec = 10_000_000L;
    private const long BufferDurationHns = ReftimesPerSec / 10; // 100 ms shared loopback buffer
    private const int InitialFloatScratchLength = 16384;

    private readonly IUiDispatcher _ui;
    private readonly Func<double> _clockSec;
    private readonly object _lifecycleLock = new();

    private Thread? _captureThread;
    private ManualResetEventSlim? _stopEvent;
    private double _sensitivity = BeatDetectorMath.DefaultSensitivity;
    private volatile bool _active;
    private volatile bool _disposed;

    public event Action<double>? BeatDetected;

    public bool IsRunning => _active && !_disposed;

    public double Sensitivity
    {
        get => Volatile.Read(ref _sensitivity);
        set
        {
            double clamped = double.IsFinite(value) ? Math.Clamp(value, 1.05, 4.0) : BeatDetectorMath.DefaultSensitivity;
            Volatile.Write(ref _sensitivity, clamped);
        }
    }

    public AudioBeatMonitor(IUiDispatcher ui, Func<double> clockSec, double sensitivity = BeatDetectorMath.DefaultSensitivity)
    {
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _clockSec = clockSec ?? throw new ArgumentNullException(nameof(clockSec));
        Sensitivity = sensitivity;
    }

    /// <summary>
    /// Starts or completely stops WASAPI loopback capture. When disabled, the background thread
    /// exits and releases all COM audio objects immediately.
    /// </summary>
    public void SetActive(bool enabled)
    {
        Thread? threadToJoin = null;
        ManualResetEventSlim? oldStop = null;

        lock (_lifecycleLock)
        {
            if (_disposed)
            {
                return;
            }

            if (enabled == _active)
            {
                return;
            }

            _active = enabled;

            if (enabled)
            {
                var stopSignal = new ManualResetEventSlim(false);
                _stopEvent = stopSignal;

                var thread = new Thread(() => CaptureLoopMain(stopSignal))
                {
                    IsBackground = true,
                    Name = "DesktopCompanion.WasapiBeat"
                };

                try
                {
                    thread.SetApartmentState(ApartmentState.MTA);
                }
                catch
                {
                    // Ignore if apartment state cannot be configured on non-Windows hosts.
                }

                _captureThread = thread;
                thread.Start();
            }
            else
            {
                oldStop = _stopEvent;
                _stopEvent = null;
                threadToJoin = _captureThread;
                _captureThread = null;
                oldStop?.Set();
            }
        }

        if (threadToJoin is not null && threadToJoin.IsAlive && Thread.CurrentThread != threadToJoin)
        {
            threadToJoin.Join(TimeSpan.FromSeconds(1.5));
        }

        oldStop?.Dispose();
    }

    private void CaptureLoopMain(ManualResetEventSlim stopSignal)
    {
        int backoffMs = 1000;
        float[] pcmScratch = new float[InitialFloatScratchLength];

        while (!stopSignal.IsSet && !_disposed && _active)
        {
            bool ranCleanly = false;
            try
            {
                ranCleanly = RunSingleCaptureSession(stopSignal, ref pcmScratch);
                if (ranCleanly)
                {
                    backoffMs = 1000;
                }
            }
            catch (COMException ex)
            {
                Log.Warn($"AudioBeatMonitor COM error (0x{ex.HResult:X8}); backing off {backoffMs}ms.");
            }
            catch (Exception ex)
            {
                Log.Warn($"AudioBeatMonitor capture error: {ex.Message}; backing off {backoffMs}ms.");
            }

            if (stopSignal.IsSet || _disposed || !_active)
            {
                break;
            }

            stopSignal.Wait(backoffMs);
            backoffMs = Math.Min(backoffMs * 2, 15000);
        }
    }

    private unsafe bool RunSingleCaptureSession(ManualResetEventSlim stopSignal, ref float[] pcmScratch)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IAudioClient? audioClient = null;
        IAudioCaptureClient? captureClient = null;
        nint pMixFormat = 0;
        bool started = false;

        try
        {
            enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            int hr = enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out device);
            if (hr != WasapiConstants.S_OK || device is null)
            {
                // Fallback to console role if multimedia endpoint isn't assigned.
                hr = enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out device);
                if (hr != WasapiConstants.S_OK || device is null)
                {
                    return false;
                }
            }

            Guid iidAudioClient = WasapiConstants.IID_IAudioClient;
            hr = device.Activate(ref iidAudioClient, WasapiConstants.CLSCTX_ALL, 0, out object? audioClientObj);
            if (hr != WasapiConstants.S_OK || audioClientObj is not IAudioClient client)
            {
                return false;
            }

            audioClient = client;

            hr = audioClient.GetMixFormat(out pMixFormat);
            if (hr != WasapiConstants.S_OK || pMixFormat == 0)
            {
                return false;
            }

            if (!TryParseFormat(pMixFormat, out int sampleRate, out int channels, out bool isFloat32, out bool isPcm16))
            {
                Log.Warn("AudioBeatMonitor encountered unsupported WASAPI mix format; skipping session.");
                return false;
            }

            hr = audioClient.Initialize(
                AudioClientShareMode.Shared,
                WasapiConstants.AUDCLNT_STREAMFLAGS_LOOPBACK,
                BufferDurationHns,
                0,
                pMixFormat,
                0);
            if (hr != WasapiConstants.S_OK)
            {
                return false;
            }

            Guid iidCaptureClient = WasapiConstants.IID_IAudioCaptureClient;
            hr = audioClient.GetService(ref iidCaptureClient, out object? captureObj);
            if (hr != WasapiConstants.S_OK || captureObj is not IAudioCaptureClient cap)
            {
                return false;
            }

            captureClient = cap;

            hr = audioClient.Start();
            if (hr != WasapiConstants.S_OK)
            {
                return false;
            }

            started = true;
            var detector = new BeatDetectorMath(sampleRateHz: sampleRate, sensitivity: Sensitivity);

            while (!stopSignal.IsSet && !_disposed && _active)
            {
                detector.Sensitivity = Sensitivity;

                hr = captureClient.GetNextPacketSize(out uint packetFrames);
                if (hr == WasapiConstants.AUDCLNT_E_DEVICE_INVALIDATED ||
                    hr == WasapiConstants.AUDCLNT_E_SERVICE_NOT_RUNNING ||
                    hr < 0)
                {
                    return false;
                }

                if (packetFrames == 0)
                {
                    // Silent / idle desktop audio: sleep briefly so CPU stays near 0%.
                    stopSignal.Wait(15);
                    continue;
                }

                while (packetFrames > 0 && !stopSignal.IsSet && !_disposed && _active)
                {
                    hr = captureClient.GetBuffer(
                        out nint pData,
                        out uint framesToRead,
                        out uint flags,
                        out _,
                        out _);

                    if (hr == WasapiConstants.AUDCLNT_S_BUFFER_EMPTY)
                    {
                        break;
                    }

                    if (hr == WasapiConstants.AUDCLNT_E_DEVICE_INVALIDATED ||
                        hr == WasapiConstants.AUDCLNT_E_SERVICE_NOT_RUNNING ||
                        hr < 0)
                    {
                        return false;
                    }

                    try
                    {
                        bool silent = (flags & WasapiConstants.AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                        if (!silent && pData != 0 && framesToRead > 0)
                        {
                            int totalSamples = checked((int)framesToRead * channels);
                            BeatDetectorResult result;

                            if (isFloat32)
                            {
                                var span = new ReadOnlySpan<float>((void*)pData, totalSamples);
                                result = detector.ProcessFrame(span, channels, _clockSec());
                            }
                            else if (isPcm16)
                            {
                                if (pcmScratch.Length < totalSamples)
                                {
                                    pcmScratch = new float[Math.Max(totalSamples, pcmScratch.Length * 2)];
                                }

                                short* src = (short*)pData;
                                const float inv32768 = 1.0f / 32768.0f;
                                for (int i = 0; i < totalSamples; i++)
                                {
                                    pcmScratch[i] = src[i] * inv32768;
                                }

                                result = detector.ProcessFrame(pcmScratch.AsSpan(0, totalSamples), channels, _clockSec());
                            }
                            else
                            {
                                result = default;
                            }

                            if (result.IsBeat)
                            {
                                double intensity = result.NormalizedIntensity;
                                _ui.Post(() =>
                                {
                                    if (!_disposed && _active)
                                    {
                                        BeatDetected?.Invoke(intensity);
                                    }
                                });
                            }
                        }
                    }
                    finally
                    {
                        captureClient.ReleaseBuffer(framesToRead);
                    }

                    hr = captureClient.GetNextPacketSize(out packetFrames);
                    if (hr < 0)
                    {
                        return false;
                    }
                }
            }

            return true;
        }
        finally
        {
            if (started && audioClient is not null)
            {
                try
                {
                    audioClient.Stop();
                }
                catch
                {
                    // Ignore stop errors during teardown or device invalidation.
                }
            }

            if (pMixFormat != 0)
            {
                Marshal.FreeCoTaskMem(pMixFormat);
            }

            ReleaseComObjectSafe(captureClient);
            ReleaseComObjectSafe(audioClient);
            ReleaseComObjectSafe(device);
            ReleaseComObjectSafe(enumerator);
        }
    }

    private static unsafe bool TryParseFormat(
        nint pMixFormat,
        out int sampleRate,
        out int channels,
        out bool isFloat32,
        out bool isPcm16)
    {
        sampleRate = 48000;
        channels = 2;
        isFloat32 = false;
        isPcm16 = false;

        WAVEFORMATEX wf = *(WAVEFORMATEX*)pMixFormat;
        if (wf.nSamplesPerSec == 0 || wf.nChannels == 0)
        {
            return false;
        }

        sampleRate = (int)wf.nSamplesPerSec;
        channels = wf.nChannels;

        if (wf.wFormatTag == WasapiConstants.WAVE_FORMAT_IEEE_FLOAT && wf.wBitsPerSample == 32)
        {
            isFloat32 = true;
            return true;
        }

        if (wf.wFormatTag == WasapiConstants.WAVE_FORMAT_PCM && wf.wBitsPerSample == 16)
        {
            isPcm16 = true;
            return true;
        }

        if (wf.wFormatTag == WasapiConstants.WAVE_FORMAT_EXTENSIBLE && wf.cbSize >= 22)
        {
            WAVEFORMATEXTENSIBLE ext = *(WAVEFORMATEXTENSIBLE*)pMixFormat;
            if (ext.SubFormat == WasapiConstants.KSDATAFORMAT_SUBTYPE_IEEE_FLOAT && wf.wBitsPerSample == 32)
            {
                isFloat32 = true;
                return true;
            }

            if (ext.SubFormat == WasapiConstants.KSDATAFORMAT_SUBTYPE_PCM && wf.wBitsPerSample == 16)
            {
                isPcm16 = true;
                return true;
            }
        }

        return false;
    }

    private static void ReleaseComObjectSafe(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            try
            {
                Marshal.FinalReleaseComObject(comObject);
            }
            catch
            {
                // Ignore COM release exceptions during teardown.
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        SetActive(false);
        _disposed = true;
    }
}
