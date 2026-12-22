using System.Runtime.InteropServices;
using DesktopCompanion.Win32;

namespace DesktopCompanion.Modules.Presenter;

/// <summary>
/// Zero-NuGet late-bound COM wrapper for Windows SAPI5 (<c>SAPI.SpVoice</c>).
/// Degrades silently when no SAPI5 voices are installed. All COM calls run via <see cref="StaComRunner"/>.
/// </summary>
internal sealed class SapiTtsService : IDisposable
{
    private readonly StaComRunner _sta;
    private object? _voice;
    private bool _initAttempted;
    private bool _disposed;

    public bool IsAvailable { get; private set; }

    public SapiTtsService(StaComRunner sta)
    {
        _sta = sta ?? throw new ArgumentNullException(nameof(sta));
    }

    public void Speak(string text, int rate, int volume)
    {
        if (_disposed || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        string safeText = text.Length > 1200 ? text[..1200] : text;
        int safeRate = Math.Clamp(rate, -5, 5);
        int safeVol = Math.Clamp(volume, 0, 100);

        _sta.Post(() =>
        {
            if (_disposed || !EnsureVoice())
            {
                return;
            }

            try
            {
                dynamic voice = _voice!;
                voice.Rate = safeRate;
                voice.Volume = safeVol;
                // SVSFlagsAsync | SVSFPurgeBeforeSpeak interrupts prior slide narration cleanly.
                voice.Speak(safeText, ComNative.SvsfAsync | ComNative.SvsfPurgeBeforeSpeak);
            }
            catch
            {
                IsAvailable = false;
            }
        });
    }

    public void Stop()
    {
        if (_disposed || !_initAttempted)
        {
            return;
        }

        _sta.Post(() =>
        {
            if (_voice is null)
            {
                return;
            }

            try
            {
                dynamic voice = _voice;
                voice.Speak(string.Empty, ComNative.SvsfPurgeBeforeSpeak);
            }
            catch
            {
            }
        });
    }

    private bool EnsureVoice()
    {
        if (_initAttempted)
        {
            return _voice is not null && IsAvailable;
        }

        _initAttempted = true;
        try
        {
            Type? voiceType = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (voiceType is null)
            {
                IsAvailable = false;
                return false;
            }

            _voice = Activator.CreateInstance(voiceType);
            IsAvailable = _voice is not null;
            return IsAvailable;
        }
        catch
        {
            IsAvailable = false;
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        IsAvailable = false;
        _sta.Post(() =>
        {
            object? voice = _voice;
            _voice = null;
            if (voice is not null && Marshal.IsComObject(voice))
            {
                try
                {
                    Marshal.FinalReleaseComObject(voice);
                }
                catch
                {
                }
            }
        });
    }
}
