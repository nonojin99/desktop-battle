using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Media;

namespace TitanDesktopBattle.Engine
{
    public enum SfxKind
    {
        Wire,
        Gas,
        Slash,
        Impact,
        Stomp,
        Roar,
        Collapse,
        Transform,
        Spear,
        Explosion,
        Flare,
    }

    /// <summary>
    /// BGM(루프) 및 전투 효과음(중첩 재생) 관리자.
    /// - BGM 우선순위: 트레이에서 선택한 사용자 파일 → 실행 파일 옆 bgm.(mp3/wav/m4a/wma) → 내장 기본 전투 BGM
    /// - 설정(음소거·볼륨·사용자 BGM 경로·전투 장면 모드)은 %LocalAppData%\TitanDesktopBattle\settings.json 에 자동 저장됩니다.
    /// </summary>
    public sealed class AudioEngine : IDisposable
    {
        private sealed class AudioSettings
        {
            public bool BgmMuted { get; set; }
            public bool SfxMuted { get; set; }
            public double BgmVolume { get; set; } = 0.45;
            public double SfxVolume { get; set; } = 0.55;
            public string? CustomBgmPath { get; set; }
            public int Mode { get; set; } = 0; // TitanBattleMode.AutoCycle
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
        public TitanBattleMode SavedMode => Enum.IsDefined(typeof(TitanBattleMode), _settings.Mode)
            ? (TitanBattleMode)_settings.Mode
            : TitanBattleMode.AutoCycle;

        public AudioEngine()
        {
            _cacheDir = Path.Combine(Path.GetTempPath(), "TitanDesktopBattle_audio");
            Directory.CreateDirectory(_cacheDir);

            string appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TitanDesktopBattle");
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

        public void SaveMode(TitanBattleMode mode)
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
                if (!_paused && !_settings.BgmMuted)
                    _bgm.Play();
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
                if (!_paused)
                {
                    try { _bgm.Play(); } catch { }
                }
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
                var player = _sfxPool[_sfxCursor];
                _sfxCursor = (_sfxCursor + 1) % _sfxPool.Length;
                player.Stop();
                player.Open(uri);
                player.Volume = Math.Clamp(_settings.SfxVolume * volumeScale, 0.0, 1.0);
                player.Play();
            }
            catch { }
        }

        private void OnBgmEnded(object? sender, EventArgs e)
        {
            if (_disposed || _paused || _settings.BgmMuted) return;
            try
            {
                _bgm.Position = TimeSpan.Zero;
                _bgm.Play();
            }
            catch { }
        }

        private void OnBgmFailed(object? sender, ExceptionEventArgs e)
        {
            // 사용자 지정 BGM 파일 재생 실패 시 내장 기본 BGM으로 안전 폴백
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

        private void ApplyBgmVolume()
        {
            _bgm.Volume = _settings.BgmMuted ? 0.0 : Math.Clamp(_settings.BgmVolume, 0.0, 1.0);
        }

        private string? ResolveBgmPath()
        {
            // 1. 트레이 메뉴로 지정한 사용자 BGM
            if (!string.IsNullOrWhiteSpace(_settings.CustomBgmPath) && File.Exists(_settings.CustomBgmPath))
                return _settings.CustomBgmPath;

            // 2. 실행 파일 옆 또는 Assets 폴더 안의 bgm.(mp3/wav/m4a/wma)
            string baseDir = AppContext.BaseDirectory;
            string[] searchDirs = { baseDir, Path.Combine(baseDir, "Assets") };
            foreach (string dir in searchDirs)
            {
                foreach (string ext in BgmExtensions)
                {
                    string candidate = Path.Combine(dir, "bgm" + ext);
                    if (File.Exists(candidate)) return candidate;
                }
            }

            // 3. exe 내부에 내장된 오리지널 전투 BGM
            return EnsureEmbeddedExtracted("bgm_default.wav");
        }

        private void PrepareSfxAssets()
        {
            RegisterSfx(SfxKind.Wire, "sfx_wire.wav");
            RegisterSfx(SfxKind.Gas, "sfx_gas.wav");
            RegisterSfx(SfxKind.Slash, "sfx_slash.wav");
            RegisterSfx(SfxKind.Impact, "sfx_impact.wav");
            RegisterSfx(SfxKind.Stomp, "sfx_stomp.wav");
            RegisterSfx(SfxKind.Roar, "sfx_roar.wav");
            RegisterSfx(SfxKind.Collapse, "sfx_collapse.wav");
            RegisterSfx(SfxKind.Transform, "sfx_transform.wav");
            RegisterSfx(SfxKind.Spear, "sfx_spear.wav");
            RegisterSfx(SfxKind.Explosion, "sfx_explosion.wav");
            RegisterSfx(SfxKind.Flare, "sfx_flare.wav");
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
                using var stream = asm.GetManifestResourceStream($"TitanDesktopBattle.Assets.{fileName}");
                if (stream == null) return null;

                string outPath = Path.Combine(_cacheDir, fileName);
                if (!File.Exists(outPath) || new FileInfo(outPath).Length != stream.Length)
                {
                    using var fs = File.Create(outPath);
                    stream.CopyTo(fs);
                }
                return outPath;
            }
            catch
            {
                return null;
            }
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
            try
            {
                File.WriteAllText(_settingsPath, JsonSerializer.Serialize(_settings, JsonOptions));
            }
            catch { }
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
