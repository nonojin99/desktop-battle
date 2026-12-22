using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Media;

namespace WarcraftBattle.Engine
{
    public enum SfxKind
    {
        DragonRoar,
        FireBreath,
        Cataclysm,
        WingFlap,
        FelSlash,
        FelBeam,
        DarkArrow,
        BansheeWail,
        Impact,
    }

    /// <summary>
    /// 워크래프트 전투 BGM(루프) + 9종 전투 SFX(중첩 재생) 관리자.
    /// 설정은 %LocalAppData%\WarcraftBattle\settings.json 에 자동 저장됩니다.
    /// </summary>
    public sealed class AudioEngine : IDisposable
    {
        private sealed class AudioSettings
        {
            public bool BgmMuted { get; set; }
            public bool SfxMuted { get; set; }
            public double BgmVolume { get; set; } = 0.42;
            public double SfxVolume { get; set; } = 0.58;
            public string? CustomBgmPath { get; set; }
            public int Mode { get; set; } = 0; // BattleMode.AutoCycle
        }

        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
        private static readonly string[] BgmExtensions = { ".mp3", ".wav", ".m4a", ".wma" };

        private readonly string _cacheDir;
        private readonly string _settingsPath;
        private readonly AudioSettings _settings;
        private readonly MediaPlayer _bgm = new();
        private readonly MediaPlayer[] _sfxPool;
        private readonly Dictionary<SfxKind, Uri> _sfxUris = new();
        private int _sfxCursor;
        private bool _paused;
        private bool _disposed;
        private string? _activeBgmPath;

        public bool BgmMuted => _settings.BgmMuted;
        public bool SfxMuted => _settings.SfxMuted;
        public double BgmVolume => _settings.BgmVolume;
        public string? CustomBgmPath => _settings.CustomBgmPath;
        public BattleMode SavedMode => Enum.IsDefined(typeof(BattleMode), _settings.Mode) ? (BattleMode)_settings.Mode : BattleMode.AutoCycle;

        public AudioEngine()
        {
            _cacheDir = Path.Combine(Path.GetTempPath(), "WarcraftBattle_audio");
            Directory.CreateDirectory(_cacheDir);

            string appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WarcraftBattle");
            Directory.CreateDirectory(appData);
            _settingsPath = Path.Combine(appData, "settings.json");
            _settings = LoadSettings();

            _sfxPool = new MediaPlayer[8];
            for (int i = 0; i < _sfxPool.Length; i++)
                _sfxPool[i] = new MediaPlayer();

            PrepareSfxAssets();
            _bgm.MediaEnded += OnBgmEnded;
            _bgm.MediaFailed += OnBgmFailed;
        }

        public void SaveMode(BattleMode mode)
        {
            _settings.Mode = (int)mode;
            SaveSettings();
        }

        public void StartBgm()
        {
            string? path = ResolveBgmPath();
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                _activeBgmPath = path;
                _bgm.Open(new Uri(path, UriKind.Absolute));
                ApplyBgmVolume();
                if (!_paused && !_settings.BgmMuted) _bgm.Play();
            }
            catch { }
        }

        public void SetPaused(bool paused)
        {
            _paused = paused;
            if (_disposed) return;
            try
            {
                if (_paused) _bgm.Pause();
                else if (!_settings.BgmMuted) _bgm.Play();
            }
            catch { }
        }

        public void ToggleBgmMute()
        {
            _settings.BgmMuted = !_settings.BgmMuted;
            SaveSettings();
            ApplyBgmVolume();
            try
            {
                if (_settings.BgmMuted) _bgm.Pause();
                else if (!_paused) _bgm.Play();
            }
            catch { }
        }

        public void ToggleSfxMute()
        {
            _settings.SfxMuted = !_settings.SfxMuted;
            SaveSettings();
        }

        public void SetBgmVolume(double volume)
        {
            _settings.BgmVolume = Math.Clamp(volume, 0.0, 1.0);
            if (_settings.BgmMuted && _settings.BgmVolume > 0)
            {
                _settings.BgmMuted = false;
                if (!_paused) { try { _bgm.Play(); } catch { } }
            }
            SaveSettings();
            ApplyBgmVolume();
        }

        public void SetCustomBgm(string? filePath)
        {
            _settings.CustomBgmPath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
            _settings.BgmMuted = false;
            SaveSettings();
            StartBgm();
        }

        public void PlaySfx(SfxKind kind, double volumeScale = 1.0)
        {
            if (_disposed || _paused || _settings.SfxMuted) return;
            if (!_sfxUris.TryGetValue(kind, out var uri)) return;
            try
            {
                var p = _sfxPool[_sfxCursor];
                _sfxCursor = (_sfxCursor + 1) % _sfxPool.Length;
                p.Stop();
                p.Open(uri);
                p.Volume = Math.Clamp(_settings.SfxVolume * volumeScale, 0.0, 1.0);
                p.Play();
            }
            catch { }
        }

        private void OnBgmEnded(object? sender, EventArgs e)
        {
            if (_disposed || _paused || _settings.BgmMuted) return;
            try { _bgm.Position = TimeSpan.Zero; _bgm.Play(); } catch { }
        }

        private void OnBgmFailed(object? sender, ExceptionEventArgs e)
        {
            string? fallback = EnsureEmbeddedExtracted("bgm_default.wav");
            if (!string.IsNullOrEmpty(fallback) && !string.Equals(_activeBgmPath, fallback, StringComparison.OrdinalIgnoreCase))
            {
                _settings.CustomBgmPath = null;
                SaveSettings();
                try
                {
                    _activeBgmPath = fallback;
                    _bgm.Open(new Uri(fallback, UriKind.Absolute));
                    ApplyBgmVolume();
                    if (!_paused && !_settings.BgmMuted) _bgm.Play();
                }
                catch { }
            }
        }

        private void ApplyBgmVolume() => _bgm.Volume = _settings.BgmMuted ? 0.0 : Math.Clamp(_settings.BgmVolume, 0.0, 1.0);

        private string? ResolveBgmPath()
        {
            if (!string.IsNullOrWhiteSpace(_settings.CustomBgmPath) && File.Exists(_settings.CustomBgmPath))
                return _settings.CustomBgmPath;

            string baseDir = AppContext.BaseDirectory;
            foreach (string dir in new[] { baseDir, Path.Combine(baseDir, "Assets") })
            {
                foreach (string ext in BgmExtensions)
                {
                    string candidate = Path.Combine(dir, "bgm" + ext);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return EnsureEmbeddedExtracted("bgm_default.wav");
        }

        private void PrepareSfxAssets()
        {
            RegisterSfx(SfxKind.DragonRoar, "sfx_dragon_roar.wav");
            RegisterSfx(SfxKind.FireBreath, "sfx_fire_breath.wav");
            RegisterSfx(SfxKind.Cataclysm, "sfx_cataclysm.wav");
            RegisterSfx(SfxKind.WingFlap, "sfx_wing_flap.wav");
            RegisterSfx(SfxKind.FelSlash, "sfx_fel_slash.wav");
            RegisterSfx(SfxKind.FelBeam, "sfx_fel_beam.wav");
            RegisterSfx(SfxKind.DarkArrow, "sfx_dark_arrow.wav");
            RegisterSfx(SfxKind.BansheeWail, "sfx_banshee_wail.wav");
            RegisterSfx(SfxKind.Impact, "sfx_impact.wav");
        }

        private void RegisterSfx(SfxKind kind, string fileName)
        {
            string external = Path.Combine(AppContext.BaseDirectory, "Assets", fileName);
            string? path = File.Exists(external) ? external : EnsureEmbeddedExtracted(fileName);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                _sfxUris[kind] = new Uri(path, UriKind.Absolute);
        }

        private string? EnsureEmbeddedExtracted(string fileName)
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                using var stream = asm.GetManifestResourceStream($"WarcraftBattle.Assets.{fileName}");
                if (stream == null) return null;
                string outPath = Path.Combine(_cacheDir, fileName);
                if (!File.Exists(outPath) || new FileInfo(outPath).Length != stream.Length)
                {
                    using var fs = File.Create(outPath);
                    stream.CopyTo(fs);
                }
                return outPath;
            }
            catch { return null; }
        }

        private AudioSettings LoadSettings()
        {
            try
            {
                if (File.Exists(_settingsPath))
                {
                    var loaded = JsonSerializer.Deserialize<AudioSettings>(File.ReadAllText(_settingsPath));
                    if (loaded != null) return loaded;
                }
            }
            catch { }
            return new AudioSettings();
        }

        private void SaveSettings()
        {
            try { File.WriteAllText(_settingsPath, JsonSerializer.Serialize(_settings, JsonOptions)); } catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _bgm.MediaEnded -= OnBgmEnded;
            _bgm.MediaFailed -= OnBgmFailed;
            try { _bgm.Stop(); _bgm.Close(); } catch { }
            foreach (var p in _sfxPool)
            {
                try { p.Stop(); p.Close(); } catch { }
            }
        }
    }
}
