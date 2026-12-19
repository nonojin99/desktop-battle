using DesktopCompanion.Core.Config;
using DesktopCompanion.Core.Contracts;
using DesktopCompanion.Shell;

namespace DesktopCompanion.Overlay;

/// <summary>
/// Manages ICompanionModule lifecycle with fault isolation and reference-counted ModuleNeeds aggregation.
/// </summary>
internal sealed class ModuleRegistry : IDisposable
{
    private sealed class ModuleEntry
    {
        public required ICompanionModule Module { get; init; }
        public bool Initialized { get; set; }
        public bool Running { get; set; }
    }

    private readonly List<ModuleEntry> _entries = new();
    private readonly Action<string, string>? _notifyFault;
    private bool _disposed;

    public ModuleNeeds ActiveNeeds
    {
        get
        {
            ModuleNeeds needs = ModuleNeeds.None;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].Running)
                {
                    needs |= _entries[i].Module.Needs;
                }
            }

            return needs;
        }
    }

    public ModuleRegistry(Action<string, string>? notifyFault = null)
    {
        _notifyFault = notifyFault;
    }

    public void Register(ICompanionModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _entries.Add(new ModuleEntry { Module = module });
    }

    public void InitializeAll(ICompanionHost host)
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            ModuleEntry entry = _entries[i];
            if (entry.Initialized)
            {
                continue;
            }

            try
            {
                entry.Module.Initialize(host);
                entry.Initialized = true;
            }
            catch (Exception ex)
            {
                Log.Error($"Module '{entry.Module.ModuleId}' Initialize failed.", ex);
                _notifyFault?.Invoke("DesktopCompanion", $"Module '{entry.Module.DisplayName}' failed to initialize.");
            }
        }
    }

    public void StartEnabled(CompanionSettings settings)
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            ModuleEntry entry = _entries[i];
            if (!entry.Initialized || entry.Running)
            {
                continue;
            }

            bool enabled = !settings.General.EnabledModules.TryGetValue(entry.Module.ModuleId, out bool flag) || flag;
            if (!enabled)
            {
                continue;
            }

            try
            {
                entry.Module.Start();
                entry.Running = true;
            }
            catch (Exception ex)
            {
                Log.Error($"Module '{entry.Module.ModuleId}' Start failed.", ex);
                entry.Running = false;
                _notifyFault?.Invoke("DesktopCompanion", $"Module '{entry.Module.DisplayName}' stopped due to an error.");
            }
        }
    }

    public bool IsRunning(string moduleId) =>
        _entries.Any(e => e.Running && string.Equals(e.Module.ModuleId, moduleId, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Persists a module's enabled flag and starts or stops it immediately (used by opt-in modules such as Stage 4).
    /// </summary>
    public void SetEnabled(string moduleId, bool enabled, CompanionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.General.EnabledModules[moduleId] = enabled;

        ModuleEntry? entry = _entries.FirstOrDefault(e => string.Equals(e.Module.ModuleId, moduleId, StringComparison.OrdinalIgnoreCase));
        if (entry is null || !entry.Initialized)
        {
            return;
        }

        try
        {
            if (enabled && !entry.Running)
            {
                entry.Module.Start();
                entry.Running = true;
            }
            else if (!enabled && entry.Running)
            {
                entry.Module.Stop();
                entry.Running = false;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Module '{entry.Module.ModuleId}' {(enabled ? "Start" : "Stop")} failed.", ex);
            entry.Running = false;
            _notifyFault?.Invoke("DesktopCompanion", $"Module '{entry.Module.DisplayName}' stopped due to an error.");
        }
    }

    public void NotifySettingsChanged(CompanionSettings settings)
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            ModuleEntry entry = _entries[i];
            if (!entry.Initialized)
            {
                continue;
            }

            try
            {
                entry.Module.OnSettingsChanged(settings);
            }
            catch (Exception ex)
            {
                Log.Error($"Module '{entry.Module.ModuleId}' OnSettingsChanged failed.", ex);
            }
        }
    }

    public void StopAll()
    {
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            ModuleEntry entry = _entries[i];
            if (!entry.Running)
            {
                continue;
            }

            try
            {
                entry.Module.Stop();
            }
            catch (Exception ex)
            {
                Log.Error($"Module '{entry.Module.ModuleId}' Stop failed.", ex);
            }
            finally
            {
                entry.Running = false;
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
        StopAll();

        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            try
            {
                _entries[i].Module.Dispose();
            }
            catch (Exception ex)
            {
                Log.Error($"Module '{_entries[i].Module.ModuleId}' Dispose failed.", ex);
            }
        }

        _entries.Clear();
    }
}
