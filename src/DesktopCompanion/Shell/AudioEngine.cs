using System.IO;
using System.Windows.Media;
using System.Windows.Threading;
using DesktopCompanion.Core.Contracts;

namespace DesktopCompanion.Shell;

/// <summary>
/// Extracts embedded WAV assets lazily to %LOCALAPPDATA%\DesktopCompanion\audio_cache
/// and plays SFX via a small MediaPlayer pool plus looping BGM with mute and ducking.
/// </summary>
internal sealed class AudioEngine : IAudioService, IDisposable
{
    private const int SfxPoolSize = 6;

    private readonly ResourceResolver _resources;
    private readonly IUiDispatcher _ui;
    private readonly string _cacheDir;
    private readonly object _cacheLock = new();
    private readonly Dictionary<string, string> _extractedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly MediaPlayer[] _sfxPool = new MediaPlayer[SfxPoolSize];
    private readonly DispatcherTimer _duckRestoreTimer;

    private MediaPlayer? _bgmPlayer;
    private string? _customBgmPath;
    private int _sfxCursor;
    private double _masterVolume = 0.8;
    private double _duckFactor = 1.0;
    private bool _bgmMuted;
    private bool _bgmPlaying;
    private bool _disposed;

    public bool IsBgmMuted => _bgmMuted;

    public bool IsBgmPlaying => _bgmPlaying;

    public AudioEngine(ResourceResolver resources, IUiDispatcher ui, Dispatcher uiDispatcher, double masterVolume = 0.8, bool bgmMuted = false)
    {
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _cacheDir = Path.Combine(Log.LocalDataDir, "audio_cache");
        _masterVolume = Math.Clamp(masterVolume, 0.0, 1.0);
        _bgmMuted = bgmMuted;

        for (int i = 0; i < SfxPoolSize; i++)
        {
            _sfxPool[i] = new MediaPlayer();
        }

        _duckRestoreTimer = new DispatcherTimer(DispatcherPriority.Background, uiDispatcher);
        _duckRestoreTimer.Tick += (_, _) =>
        {
            _duckRestoreTimer.Stop();
            _duckFactor = 1.0;
            ApplyBgmVolume();
        };
    }

    public void SetMasterVolume(double volume)
    {
        _masterVolume = Math.Clamp(volume, 0.0, 1.0);
        _ui.Post(ApplyBgmVolume);
    }

    public void PlaySfx(string key, double volumeScale = 1.0)
    {
        if (_disposed || string.IsNullOrWhiteSpace(key) || _masterVolume <= 0.001)
        {
            return;
        }

        string fileName = NormalizeSfxFileName(key);
        string? filePath = EnsureExtracted(fileName);
        if (filePath is null)
        {
            return;
        }

        double vol = Math.Clamp(_masterVolume * volumeScale, 0.0, 1.0);
        _ui.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                MediaPlayer player = _sfxPool[_sfxCursor++ % SfxPoolSize];
                player.Stop();
                player.Open(new Uri(filePath, UriKind.Absolute));
                player.Volume = vol;
                player.Play();
            }
            catch (Exception ex)
            {
                Log.Warn($"PlaySfx('{key}') failed: {ex.Message}");
            }
        });
    }

    public void PlayBgm(string? customFilePath = null)
    {
        if (_disposed)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(customFilePath) && File.Exists(customFilePath))
        {
            _customBgmPath = customFilePath;
        }

        string? path = !string.IsNullOrWhiteSpace(_customBgmPath) && File.Exists(_customBgmPath)
            ? _customBgmPath
            : EnsureExtracted("sfx_dbz_bgm.wav");

        if (path is null)
        {
            return;
        }

        _ui.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                if (_bgmPlayer is null)
                {
                    _bgmPlayer = new MediaPlayer();
                    _bgmPlayer.MediaEnded += OnBgmEnded;
                }

                _bgmPlayer.Stop();
                _bgmPlayer.Open(new Uri(path, UriKind.Absolute));
                _bgmPlaying = true;
                ApplyBgmVolume();
                if (!_bgmMuted)
                {
                    _bgmPlayer.Play();
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"PlayBgm failed: {ex.Message}");
            }
        });
    }

    public void StopBgm()
    {
        _bgmPlaying = false;
        _ui.Post(() =>
        {
            _bgmPlayer?.Stop();
        });
    }

    public void SetBgmMuted(bool muted)
    {
        _bgmMuted = muted;
        _ui.Post(() =>
        {
            if (_disposed || _bgmPlayer is null)
            {
                return;
            }

            ApplyBgmVolume();
            if (muted)
            {
                _bgmPlayer.Pause();
            }
            else if (_bgmPlaying)
            {
                _bgmPlayer.Play();
            }
        });
    }

    public void DuckBgm(double factor, double durationSec)
    {
        if (_disposed)
        {
            return;
        }

        double clampedFactor = Math.Clamp(factor, 0.0, 1.0);
        double clampedDuration = Math.Clamp(durationSec, 0.1, 30.0);

        _ui.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _duckFactor = clampedFactor;
            ApplyBgmVolume();
            _duckRestoreTimer.Stop();
            _duckRestoreTimer.Interval = TimeSpan.FromSeconds(clampedDuration);
            _duckRestoreTimer.Start();
        });
    }

    private void OnBgmEnded(object? sender, EventArgs e)
    {
        if (_disposed || _bgmPlayer is null || !_bgmPlaying || _bgmMuted)
        {
            return;
        }

        _bgmPlayer.Position = TimeSpan.Zero;
        _bgmPlayer.Play();
    }

    private void ApplyBgmVolume()
    {
        if (_disposed || _bgmPlayer is null)
        {
            return;
        }

        _bgmPlayer.Volume = _bgmMuted ? 0.0 : Math.Clamp(_masterVolume * 0.45 * _duckFactor, 0.0, 1.0);
    }

    private string NormalizeSfxFileName(string key)
    {
        string trimmed = key.Trim();
        if (trimmed.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        if (trimmed.StartsWith("sfx_", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed + ".wav";
        }

        return $"sfx_{trimmed}.wav";
    }

    private string? EnsureExtracted(string fileName)
    {
        lock (_cacheLock)
        {
            if (_extractedPaths.TryGetValue(fileName, out string? existing) && File.Exists(existing))
            {
                return existing;
            }

            if (!_resources.Exists(fileName))
            {
                return null;
            }

            try
            {
                Directory.CreateDirectory(_cacheDir);
                string destPath = Path.Combine(_cacheDir, fileName);

                using Stream? src = _resources.OpenStream(fileName);
                if (src is null)
                {
                    return null;
                }

                bool needsWrite = !File.Exists(destPath) || new FileInfo(destPath).Length != src.Length;
                if (needsWrite)
                {
                    using FileStream fs = File.Create(destPath);
                    src.CopyTo(fs);
                }

                _extractedPaths[fileName] = destPath;
                return destPath;
            }
            catch (Exception ex)
            {
                Log.Warn($"Audio cache extract failed for '{fileName}': {ex.Message}");
                return null;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _duckRestoreTimer.Stop();

        if (_bgmPlayer is not null)
        {
            _bgmPlayer.MediaEnded -= OnBgmEnded;
            _bgmPlayer.Stop();
            _bgmPlayer.Close();
            _bgmPlayer = null;
        }

        for (int i = 0; i < _sfxPool.Length; i++)
        {
            _sfxPool[i].Stop();
            _sfxPool[i].Close();
        }
    }
}
